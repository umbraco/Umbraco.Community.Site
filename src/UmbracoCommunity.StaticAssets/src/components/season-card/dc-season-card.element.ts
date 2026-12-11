import { render } from "lit";
import { customElement } from "lit/decorators.js";
import { SeasonCardLimitError, SeasonCardService, type SeasonCard, type SeasonCardCreated } from "../../services/season-card.service.js";
import { copyToClipboard } from "../../util/clipboard.js";
import { iconCheck } from "../../svg/lucide-icons.js";

const elementName = "dc-season-card";

// The server keeps drawing when the member leaves or reloads the page, and the card is on the page when they come back.
const CREATING_MESSAGE = "Drawing your card. This takes about a minute. You can leave this page; your card will be here when you come back.";
const FAILED_MESSAGE = "We couldn't draw your card just now. Please try again later.";
const COPIED_TITLE = "Link copied";
const COPIED_HINT = "Paste it wherever you'd like to share your card.";
const COPY_FAILED_MESSAGE = "Couldn't copy the link. Please try again.";

/** How long a card shows its back after its link was copied (like the persona picker's "Copied" state). */
export const COPIED_RESET_MS = 2800;

/** The announcement once a card is made, saying how many the member can still make. */
export function readyMessage(cardsLeft: number): string {
  if (cardsLeft <= 0) return "Your card is ready. That was your last card for this year.";
  return `Your card is ready. You can make ${cardsLeft} more this year.`;
}

/** The text of the make button while the member can make more cards. */
export function makeAnotherLabel(cardsLeft: number): string {
  return `Make another card — ${cardsLeft} left`;
}

/** What the section says once the member has made all their cards; matches `SeasonCardCreateResult.AllMadeError`. */
export function allMadeMessage(maxCards: number): string {
  return maxCards === 1 ? "You've made your Umbraco Wrapped card for this year." : `You've made all ${maxCards} of your Umbraco Wrapped cards for this year.`;
}

/**
 * The season card section, shown to members as Umbraco Wrapped (`Views/Partials/Components/SeasonCardPanel.cshtml`, on
 * the account page; only the member sees it). Server rendered: the invitation before the first card
 * (`data-season-card-invite`), the make button (`data-season-card-create`, "Create my card", then "Make another card —
 * 2 left") or, once all `max-cards` are made, a plain note (`data-season-card-done`), a status line
 * (`data-season-card-status`, `role="status"`) and the member's cards, newest first (`data-season-card-list`), each an
 * item (`data-season-card-item`) with its own share link (`data-share-url`) and Share button (`data-season-card-share`).
 * This element:
 * - makes the next card on a click and puts it at the top of the list, then moves focus to its Share button (the make
 *   button may be gone by then) and announces it; the button's count goes down, and after the last card the button
 *   gives way to the note;
 * - shares a card's own link with the Web Share API when the browser has it (the share sheet is the feedback),
 *   otherwise copies it: the card then turns over to a back saying the link was copied (a crossfade with reduced
 *   motion) and turns back after `COPIED_RESET_MS` or when the back is clicked; a failed copy shows a message under
 *   the Share button. Both are announced through the status line, which then stays visually hidden.
 * One request at a time; while one runs the element is `aria-busy` and the make button `aria-disabled`. When a card
 * can't be made the cards stay as they were and the server's message is announced.
 *
 * The card's markup matches `Views/Partials/Components/SeasonCard.cshtml`. Its SVG has already been rebuilt through the
 * server's allowlist sanitiser.
 */
@customElement(elementName)
export class SeasonCardElement extends HTMLElement {
  #busy = false;

  readonly #onClick = (event: MouseEvent) => {
    const target = event.target as Element | null;
    if (target?.closest("[data-season-card-create]")) {
      event.preventDefault();
      void this.create();
      return;
    }

    const back = target?.closest<HTMLElement>("[data-season-card-back]");
    if (back) {
      this.#flipBack(back.closest<HTMLElement>("[data-season-card-flip]"));
      return;
    }

    const share = target?.closest("[data-season-card-share]");
    const item = share?.closest<HTMLElement>("[data-season-card-item]");
    if (share && item) {
      event.preventDefault();
      void this.share(item);
    }
  };

  readonly #flipTimers = new Map<HTMLElement, number>();

  connectedCallback() {
    this.addEventListener("click", this.#onClick);
  }

  disconnectedCallback() {
    this.removeEventListener("click", this.#onClick);
    for (const timer of this.#flipTimers.values()) window.clearTimeout(timer);
    this.#flipTimers.clear();
  }

  /** How many cards a member can make per season. */
  get maxCards(): number {
    const value = Number.parseInt(this.getAttribute("max-cards") ?? "", 10);
    return Number.isFinite(value) && value > 0 ? value : 1;
  }

  /** Asks the server for the member's next card and shows it. Ignored while a request is already running. */
  async create(): Promise<void> {
    if (this.#busy) return;
    const button = this.querySelector<HTMLButtonElement>("[data-season-card-create]");
    this.#busy = true;
    button?.setAttribute("aria-disabled", "true");
    this.setAttribute("aria-busy", "true");
    this.#setStatus(CREATING_MESSAGE);

    try {
      const created = await SeasonCardService.create();
      this.#showCard(created);
      this.#setStatus(readyMessage(created.cardsLeft));
    } catch (error) {
      if (error instanceof SeasonCardLimitError) this.#showAllMade();
      this.#setStatus(error instanceof Error && error.message ? error.message : FAILED_MESSAGE);
    } finally {
      button?.removeAttribute("aria-disabled");
      this.#busy = false;
      this.removeAttribute("aria-busy");
    }
  }

  /** Shares one card's link: the browser's share sheet when there is one, otherwise the clipboard. */
  async share(item: HTMLElement): Promise<void> {
    const url = item.dataset.shareUrl;
    if (!url) return;

    const animal = item.querySelector(".dc-season-card__animal")?.textContent?.trim();
    const data: ShareData = { title: animal ? `My Umbraco Wrapped: ${animal}` : "My Umbraco Wrapped", url };

    if (typeof navigator.share === "function" && (typeof navigator.canShare !== "function" || navigator.canShare(data))) {
      try {
        await navigator.share(data);
        return;
      } catch (error) {
        // The member closed the share sheet: nothing to do.
        if (error instanceof DOMException && error.name === "AbortError") return;
        // Anything else (e.g. not allowed here): fall back to copying.
      }
    }

    item.querySelector("[data-season-card-share-error]")?.remove();
    if (await copyToClipboard(url)) {
      // The card turns round to say so; screen readers hear it once, from the status line.
      this.#flip(item);
      this.#setStatus(`${COPIED_TITLE}. ${COPIED_HINT}`, { visible: false });
    } else {
      const error = document.createElement("p");
      error.className = "dc-season-card__share-error";
      error.dataset.seasonCardShareError = "";
      error.textContent = COPY_FAILED_MESSAGE;
      item.querySelector(".dc-season-card__actions")?.append(error);
      this.#setStatus(COPY_FAILED_MESSAGE, { visible: false });
    }
  }

  #showCard({ card, cardsLeft }: SeasonCardCreated) {
    this.querySelector("[data-season-card-invite]")?.remove();

    let list = this.querySelector<HTMLElement>("[data-season-card-list]");
    if (!list) {
      list = document.createElement("ul");
      list.className = "dc-season-card__list";
      list.setAttribute("aria-label", "Your Umbraco Wrapped cards");
      list.dataset.seasonCardList = "";
      this.append(list);
    }
    list.hidden = false;

    const item = renderSeasonCardItem(card);
    list.prepend(item);

    if (cardsLeft > 0) {
      const button = this.querySelector<HTMLButtonElement>("[data-season-card-create]");
      if (button) button.textContent = makeAnotherLabel(cardsLeft);
    } else {
      this.#showAllMade();
    }

    // Focus the new card's Share button, or the card itself when it has no link: the make button may be gone.
    const focusTarget = item.querySelector<HTMLButtonElement>("[data-season-card-share]") ?? item;
    if (focusTarget === item) item.tabIndex = -1;
    focusTarget.focus();
  }

  // Once all cards are made the make button gives way to a plain note.
  #showAllMade() {
    const button = this.querySelector("[data-season-card-create]");
    if (!button) return;
    const done = document.createElement("p");
    done.className = "dc-season-card__done";
    done.dataset.seasonCardDone = "";
    done.textContent = allMadeMessage(this.maxCards);
    button.replaceWith(done);
  }

  // Turns the card in the item over to its back (built on first use) and back again after COPIED_RESET_MS. The Share
  // button sits outside the turning part, so focus stays on it; the front is hidden from screen readers while turned
  // away and the back always is (the status line announces the copy).
  #flip(item: HTMLElement) {
    const figure = item.querySelector<HTMLElement>(".dc-season-card");
    if (!figure) return;

    let flip = figure.closest<HTMLElement>("[data-season-card-flip]");
    if (!flip) {
      flip = document.createElement("div");
      flip.className = "dc-season-card__flip";
      flip.dataset.seasonCardFlip = "";
      figure.replaceWith(flip);
      flip.append(figure, renderCopiedBack());
      // Let the browser lay out the new wrapper face up first; otherwise it starts out turned over, with nothing to
      // animate, and the back simply replaces the front on the first Share.
      flip.getBoundingClientRect();
    }

    flip.classList.add("is-flipped");
    figure.setAttribute("aria-hidden", "true");
    window.clearTimeout(this.#flipTimers.get(flip));
    const turned = flip;
    this.#flipTimers.set(flip, window.setTimeout(() => this.#flipBack(turned), COPIED_RESET_MS));
  }

  #flipBack(flip: HTMLElement | null) {
    if (!flip) return;
    window.clearTimeout(this.#flipTimers.get(flip));
    this.#flipTimers.delete(flip);
    flip.classList.remove("is-flipped");
    flip.querySelector(".dc-season-card")?.removeAttribute("aria-hidden");
  }

  // The status line, or (visible: false) only its announcement, when the message shows elsewhere on the page.
  #setStatus(message: string, { visible = true }: { visible?: boolean } = {}) {
    const status = this.querySelector("[data-season-card-status]");
    if (!status) return;
    status.textContent = message;
    status.classList.toggle("sr-only", !visible);
  }
}

/** The back of a card, shown when its link was copied. Hidden from screen readers: the status line announces it. */
export function renderCopiedBack(): HTMLElement {
  const back = document.createElement("div");
  back.className = "dc-season-card__back";
  back.dataset.seasonCardBack = "";
  back.setAttribute("aria-hidden", "true");

  const icon = document.createElement("span");
  icon.className = "dc-season-card__back-icon";
  render(iconCheck, icon);
  const title = document.createElement("p");
  title.className = "dc-season-card__back-title";
  title.textContent = COPIED_TITLE;
  const hint = document.createElement("p");
  hint.className = "dc-season-card__back-hint";
  hint.textContent = COPIED_HINT;

  back.append(icon, title, hint);
  return back;
}

/** One card in the list, as `SeasonCardPanel.cshtml` renders it: the card and, when it has a link, its Share button. */
export function renderSeasonCardItem(card: SeasonCard): HTMLLIElement {
  const item = document.createElement("li");
  item.className = "dc-season-card__item";
  item.dataset.seasonCardItem = "";
  item.append(renderSeasonCard(card));

  if (card.shareUrl) {
    item.dataset.shareUrl = card.shareUrl;
    const actions = document.createElement("div");
    actions.className = "dc-season-card__actions";
    const share = document.createElement("button");
    share.type = "button";
    share.className = "btn is-blue";
    share.dataset.seasonCardShare = "";
    const hidden = document.createElement("span");
    hidden.className = "sr-only";
    hidden.textContent = ` your ${card.animalName} card`;
    share.append("Share", hidden);
    actions.append(share);
    item.append(actions);
  }

  return item;
}

/** The card's markup, as `SeasonCard.cshtml` renders it. Text goes in as text; the SVG is parsed as SVG, never as HTML. */
export function renderSeasonCard(card: SeasonCard): HTMLElement {
  const figure = document.createElement("figure");
  figure.className = "dc-season-card";

  const art = document.createElement("div");
  art.className = "dc-season-card__art";
  const svg = parseSvg(card.svg);
  if (svg) art.append(svg);

  const caption = document.createElement("figcaption");
  caption.className = "dc-season-card__caption";
  const animal = document.createElement("p");
  animal.className = "dc-season-card__animal";
  animal.textContent = card.animalName;
  const reason = document.createElement("p");
  reason.className = "dc-season-card__reason";
  reason.textContent = card.reason;
  caption.append(animal, reason);
  if (card.story?.trim()) {
    const story = document.createElement("p");
    story.className = "dc-season-card__story";
    story.textContent = card.story;
    caption.append(story);
  }

  figure.append(art, caption);
  return figure;
}

/** Parses the server's SVG as an SVG document; anything that isn't a well-formed `<svg>` gives nothing. */
export function parseSvg(markup: string): SVGSVGElement | null {
  if (!markup) return null;
  const parsed = new DOMParser().parseFromString(markup, "image/svg+xml");
  const root = parsed.documentElement;
  if (parsed.getElementsByTagName("parsererror").length > 0 || root.localName !== "svg" || root.namespaceURI !== "http://www.w3.org/2000/svg") {
    return null;
  }
  return document.importNode(root, true) as unknown as SVGSVGElement;
}

declare global {
  interface HTMLElementTagNameMap {
    [elementName]: SeasonCardElement;
  }
}
