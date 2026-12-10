/**
 * The hover card for profile links in rich text (`a.dc-profile-link`, rendered by RichTextProfileLinks on the server).
 *
 * The link carries the card's details as `data-card-*` attributes. One card element is shared by the page: it shows
 * under the link (above when there's no room) after a short pause on hover, or when the link gets keyboard focus, and
 * matches the profile directory's card: photo, name, MVP years and headline.
 *
 * WCAG 1.4.13: the card stays while the pointer moves onto it, and Escape closes it. It's `aria-hidden`: it only
 * repeats what the link's profile page says, and the link itself is announced as normal. Clicking the card follows the
 * link. Touch devices don't get it (no hover; a tap opens the profile).
 */

export const PROFILE_LINK_SELECTOR = "a.dc-profile-link[data-card-name]";

const SHOW_DELAY_MS = 400;
const HIDE_DELAY_MS = 200;
const GAP_PX = 8;
const EDGE_PX = 8;

export interface ProfileLinkCardData {
  name: string;
  avatarUrl: string;
  headline?: string;
  mvpYears: number[];
  isCurrentMvp: boolean;
}

/** The card's details from a profile link, or null when it has none. */
export function readCardData(link: HTMLElement): ProfileLinkCardData | null {
  const name = link.dataset.cardName?.trim();
  if (!name) return null;

  const mvpYears = (link.dataset.cardMvpYears ?? "")
    .split(",")
    .map((year) => Number.parseInt(year, 10))
    .filter((year) => Number.isFinite(year));

  return {
    name,
    avatarUrl: link.dataset.cardAvatar ?? "",
    headline: link.dataset.cardHeadline?.trim() || undefined,
    mvpYears,
    isCurrentMvp: mvpYears.length > 0 && link.dataset.cardMvpCurrent !== undefined,
  };
}

/** Builds the card's content. Text goes in with textContent, never as HTML. */
export function renderCard(card: HTMLElement, data: ProfileLinkCardData): void {
  card.replaceChildren();

  if (data.avatarUrl) {
    const img = document.createElement("img");
    img.className = "dc-profile-link-card__avatar" + (data.isCurrentMvp ? " dc-profile-link-card__avatar--mvp" : "");
    img.src = data.avatarUrl;
    img.alt = "";
    img.width = 72;
    img.height = 72;
    card.append(img);
  }

  const body = document.createElement("div");
  body.className = "dc-profile-link-card__body";

  const name = document.createElement("p");
  name.className = "dc-profile-link-card__name";
  name.textContent = data.name;
  body.append(name);

  if (data.mvpYears.length > 0) {
    const mvp = document.createElement("p");
    mvp.className = "dc-profile-link-card__mvp";
    mvp.title = `Umbraco MVP ${data.mvpYears.join(", ")}`;
    mvp.textContent = `MVP × ${data.mvpYears.length}`;
    body.append(mvp);
  }

  if (data.headline) {
    const headline = document.createElement("p");
    headline.className = "dc-profile-link-card__headline";
    headline.textContent = data.headline;
    body.append(headline);
  }

  card.append(body);
}

/**
 * Where the card goes, in page coordinates: under `anchor` (one line box of the link), or above it when it doesn't fit
 * below but does above; its left edge at the anchor's, kept inside the viewport.
 */
export function placeCard(
  anchor: { top: number; bottom: number; left: number },
  card: { width: number; height: number },
  viewport: { width: number; height: number; scrollX: number; scrollY: number },
): { top: number; left: number } {
  const fitsBelow = anchor.bottom + GAP_PX + card.height <= viewport.height - EDGE_PX;
  const fitsAbove = anchor.top - GAP_PX - card.height >= EDGE_PX;
  const top = !fitsBelow && fitsAbove ? anchor.top - GAP_PX - card.height : anchor.bottom + GAP_PX;

  const maxLeft = Math.max(EDGE_PX, viewport.width - EDGE_PX - card.width);
  const left = Math.min(Math.max(anchor.left, EDGE_PX), maxLeft);

  return { top: top + viewport.scrollY, left: left + viewport.scrollX };
}

/** Which line box of `link` to put the card against: the one under the pointer, else the first. */
function anchorIndex(link: HTMLElement, pointer?: { x: number; y: number }): number {
  if (!pointer) return 0;
  const index = Array.from(link.getClientRects()).findIndex(
    (r) => pointer.x >= r.left && pointer.x <= r.right && pointer.y >= r.top && pointer.y <= r.bottom,
  );
  return Math.max(index, 0);
}

/** Whether `element` has keyboard focus (not focus from a click). Without `:focus-visible` support, any focus counts. */
function isFocusVisible(element: Element): boolean {
  try {
    return element.matches(":focus-visible");
  } catch {
    return true;
  }
}

/** Starts the hover cards for every profile link on the page, present or added later. Returns a function that stops them. */
export function initProfileLinkCards(root: Document = document): () => void {
  let card: HTMLElement | null = null;
  let current: HTMLElement | null = null;
  let currentLine = 0;
  let frame = 0;
  let showTimer: number | undefined;
  let hideTimer: number | undefined;

  const ensureCard = (): HTMLElement => {
    if (!card) {
      card = root.createElement("div");
      card.className = "dc-profile-link-card";
      card.setAttribute("aria-hidden", "true");
      card.hidden = true;
      card.addEventListener("pointerenter", () => window.clearTimeout(hideTimer));
      card.addEventListener("pointerleave", () => scheduleHide());
      card.addEventListener("click", () => current?.click());
      root.body.append(card);
    }
    return card;
  };

  const show = (link: HTMLElement, pointer?: { x: number; y: number }) => {
    const data = readCardData(link);
    if (!data || !link.isConnected) return;

    const element = ensureCard();
    if (current !== link) {
      renderCard(element, data);
    }
    current = link;
    currentLine = anchorIndex(link, pointer);
    element.hidden = false;
    place();
  };

  /** Puts the card against the current link, as it is now: it moves when the page scrolls, e.g. smoothly to a focused link. */
  const place = () => {
    if (!card || card.hidden || !current) return;
    const rects = current.getClientRects();
    const rect = rects[currentLine] ?? rects[0] ?? current.getBoundingClientRect();
    const position = placeCard(
      rect,
      { width: card.offsetWidth, height: card.offsetHeight },
      { width: root.documentElement.clientWidth, height: window.innerHeight, scrollX: window.scrollX, scrollY: window.scrollY },
    );
    card.style.top = `${position.top}px`;
    card.style.left = `${position.left}px`;
  };

  const onScrollOrResize = () => {
    if (!card || card.hidden || frame) return;
    frame = window.requestAnimationFrame(() => {
      frame = 0;
      place();
    });
  };

  const hide = () => {
    window.clearTimeout(showTimer);
    window.clearTimeout(hideTimer);
    if (card) card.hidden = true;
    current = null;
  };

  const scheduleShow = (link: HTMLElement, pointer?: { x: number; y: number }) => {
    window.clearTimeout(hideTimer);
    window.clearTimeout(showTimer);
    if (current === link && card && !card.hidden) return;
    showTimer = window.setTimeout(() => show(link, pointer), current ? 0 : SHOW_DELAY_MS);
  };

  const scheduleHide = () => {
    window.clearTimeout(showTimer);
    window.clearTimeout(hideTimer);
    hideTimer = window.setTimeout(hide, HIDE_DELAY_MS);
  };

  const linkFrom = (target: EventTarget | null): HTMLElement | null =>
    target instanceof Element ? target.closest<HTMLElement>(PROFILE_LINK_SELECTOR) : null;

  const onPointerOver = (event: PointerEvent) => {
    if (event.pointerType !== "mouse") return;
    const link = linkFrom(event.target);
    if (link) scheduleShow(link, { x: event.clientX, y: event.clientY });
  };

  const onPointerOut = (event: PointerEvent) => {
    if (event.pointerType !== "mouse") return;
    const link = linkFrom(event.target);
    if (link && !link.contains(event.relatedTarget as Node | null)) scheduleHide();
  };

  const onFocusIn = (event: FocusEvent) => {
    const link = linkFrom(event.target);
    if (link && isFocusVisible(link)) {
      window.clearTimeout(hideTimer);
      show(link);
    }
  };

  const onFocusOut = (event: FocusEvent) => {
    if (linkFrom(event.target)) hide();
  };

  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key === "Escape" && card && !card.hidden) hide();
  };

  // A tap or click elsewhere, or the link being followed, closes it.
  const onPointerDown = (event: PointerEvent) => {
    if (card && !card.hidden && !card.contains(event.target as Node)) hide();
  };

  root.addEventListener("pointerover", onPointerOver);
  root.addEventListener("pointerout", onPointerOut);
  root.addEventListener("focusin", onFocusIn);
  root.addEventListener("focusout", onFocusOut);
  root.addEventListener("keydown", onKeyDown);
  root.addEventListener("pointerdown", onPointerDown);
  window.addEventListener("scroll", onScrollOrResize, { passive: true });
  window.addEventListener("resize", onScrollOrResize, { passive: true });

  return () => {
    hide();
    root.removeEventListener("pointerover", onPointerOver);
    root.removeEventListener("pointerout", onPointerOut);
    root.removeEventListener("focusin", onFocusIn);
    root.removeEventListener("focusout", onFocusOut);
    root.removeEventListener("keydown", onKeyDown);
    root.removeEventListener("pointerdown", onPointerDown);
    window.removeEventListener("scroll", onScrollOrResize);
    window.removeEventListener("resize", onScrollOrResize);
    window.cancelAnimationFrame(frame);
    card?.remove();
    card = null;
  };
}
