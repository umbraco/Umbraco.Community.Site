import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { COPIED_RESET_MS, SeasonCardElement, allMadeMessage, makeAnotherLabel, parseSvg, readyMessage, renderSeasonCard, renderSeasonCardItem } from "./dc-season-card.element";
import { SeasonCardLimitError, SeasonCardService, type SeasonCard } from "../../services/season-card.service";
import * as clipboard from "../../util/clipboard";

if (!customElements.get("dc-season-card")) {
  customElements.define("dc-season-card", SeasonCardElement);
}

const svg =
  '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 400 400" role="img" aria-label="Red fox" focusable="false"><circle cx="200" cy="200" r="150" fill="#f79c37"/></svg>';

const card: SeasonCard = {
  animalName: "Red fox",
  reason: "You share what you learn with warmth and curiosity.",
  svg,
  shareUrl: "https://example.com/wrapped/AAAAAAAAAAAAAAAAAAAAAA",
};

const owl: SeasonCard = {
  ...card,
  animalName: "Snowy owl",
  shareUrl: "https://example.com/wrapped/BBBBBBBBBBBBBBBBBBBBBB",
  story: "You keep watch over the forum at night, answering questions about Contentment 6.0.",
};

// The markup SeasonCardPanel.cshtml renders before the member has a card.
const inviteMarkup = `
  <dc-season-card max-cards="3">
    <p data-season-card-invite>For your Umbraco Wrapped we pick an animal that suits you.</p>
    <div class="dc-season-card__actions" data-season-card-make><button type="button" data-season-card-create>Create my card</button></div>
    <p role="status" data-season-card-status></p>
    <ul data-season-card-list hidden></ul>
  </dc-season-card>
`;

// The markup once the member has one card, with two left.
const cardMarkup = `
  <dc-season-card max-cards="3">
    <div class="dc-season-card__actions" data-season-card-make><button type="button" data-season-card-create>Make another card — 2 left</button></div>
    <p role="status" data-season-card-status></p>
    <ul data-season-card-list>
      <li data-season-card-item data-share-url="${card.shareUrl}">
        <figure class="dc-season-card"><figcaption><p class="dc-season-card__animal">Red fox</p></figcaption></figure>
        <div class="dc-season-card__actions"><button type="button" data-season-card-share>Share</button></div>
      </li>
    </ul>
  </dc-season-card>
`;

function mount(markup: string): SeasonCardElement {
  document.body.innerHTML = markup;
  return document.querySelector("dc-season-card")!;
}

function status(): string {
  return document.querySelector("[data-season-card-status]")?.textContent ?? "";
}

function animals(): string[] {
  return [...document.querySelectorAll("[data-season-card-item] .dc-season-card__animal")].map((element) => element.textContent ?? "");
}

const settle = () => new Promise((resolve) => setTimeout(resolve, 0));

describe("SeasonCardElement", () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  afterEach(() => {
    document.body.innerHTML = "";
    delete (navigator as { share?: unknown }).share;
    delete (navigator as { canShare?: unknown }).canShare;
  });

  it("makes the first card and shows it in place of the invitation, with its own Share button", async () => {
    const create = vi.spyOn(SeasonCardService, "create").mockResolvedValue({ card, cardsLeft: 2 });
    mount(inviteMarkup);

    document.querySelector<HTMLButtonElement>("[data-season-card-create]")!.click();
    await settle();

    expect(create).toHaveBeenCalledTimes(1);
    expect(document.querySelector("[data-season-card-invite]")).toBeNull();
    expect(document.querySelector<HTMLElement>("[data-season-card-list]")!.hidden).toBe(false);
    const item = document.querySelector<HTMLElement>("[data-season-card-item]")!;
    expect(item.dataset.shareUrl).toBe(card.shareUrl);
    expect(item.querySelector(".dc-season-card__animal")?.textContent).toBe("Red fox");
    expect(item.querySelector(".dc-season-card__reason")?.textContent).toBe(card.reason);
    expect(item.querySelector(".dc-season-card__art svg")?.getAttribute("aria-label")).toBe("Red fox");
    const share = item.querySelector<HTMLButtonElement>("[data-season-card-share]");
    expect(share?.textContent).toBe("Share your Red fox card");
    expect(document.activeElement).toBe(share);
    expect(document.querySelector("[data-season-card-create]")?.textContent).toBe("Make another card — 2 left");
    expect(status()).toBe("Your card is ready. You can make 2 more this year.");
  });

  it("puts a new card at the top of the list, keeps the earlier ones and counts down", async () => {
    vi.spyOn(SeasonCardService, "create").mockResolvedValue({ card: owl, cardsLeft: 1 });
    const element = mount(cardMarkup);
    const button = document.querySelector<HTMLButtonElement>("[data-season-card-create]")!;

    button.click();
    expect(element.getAttribute("aria-busy")).toBe("true");
    expect(button.getAttribute("aria-disabled")).toBe("true");
    expect(status()).toContain("Drawing your card");
    await settle();

    expect(animals()).toEqual(["Snowy owl", "Red fox"]);
    const items = document.querySelectorAll<HTMLElement>("[data-season-card-item]");
    expect(items[0].dataset.shareUrl).toBe(owl.shareUrl);
    expect(items[1].dataset.shareUrl).toBe(card.shareUrl);
    expect(items[0].querySelector(".dc-season-card__story")?.textContent).toBe(owl.story);
    expect(button.textContent).toBe("Make another card — 1 left");
    expect(element.hasAttribute("aria-busy")).toBe(false);
    expect(button.hasAttribute("aria-disabled")).toBe(false);
    expect(document.activeElement).toBe(items[0].querySelector("[data-season-card-share]"));
  });

  it("says plainly that the member is done once the last card is made", async () => {
    vi.spyOn(SeasonCardService, "create").mockResolvedValue({ card: owl, cardsLeft: 0 });
    mount(cardMarkup);

    document.querySelector<HTMLButtonElement>("[data-season-card-create]")!.click();
    await settle();

    expect(document.querySelector("[data-season-card-create]")).toBeNull();
    expect(document.querySelector("[data-season-card-done]")?.textContent).toBe("You've made all 3 of your Umbraco Wrapped cards for this year.");
    expect(document.activeElement).toBe(document.querySelector("[data-season-card-item] [data-season-card-share]"));
    expect(status()).toBe("Your card is ready. That was your last card for this year.");
  });

  it("shows the done note when the server says all cards are made", async () => {
    vi.spyOn(SeasonCardService, "create").mockRejectedValue(new SeasonCardLimitError("You've made all 3 of your Umbraco Wrapped cards for this year."));
    mount(cardMarkup);

    document.querySelector<HTMLButtonElement>("[data-season-card-create]")!.click();
    await settle();

    expect(document.querySelector("[data-season-card-create]")).toBeNull();
    expect(document.querySelector("[data-season-card-done]")).not.toBeNull();
    expect(animals()).toEqual(["Red fox"]);
    expect(status()).toBe("You've made all 3 of your Umbraco Wrapped cards for this year.");
  });

  it("asks only once while a request is running", async () => {
    let resolve: (value: { card: SeasonCard; cardsLeft: number }) => void = () => {};
    const create = vi.spyOn(SeasonCardService, "create").mockReturnValue(new Promise((r) => (resolve = r)));
    mount(inviteMarkup);
    const button = document.querySelector<HTMLButtonElement>("[data-season-card-create]")!;

    button.click();
    button.click();
    resolve({ card, cardsLeft: 2 });
    await settle();

    expect(create).toHaveBeenCalledTimes(1);
    expect(animals()).toEqual(["Red fox"]);
  });

  it("keeps the cards and the button and shows the server's message when a card can't be made", async () => {
    vi.spyOn(SeasonCardService, "create").mockRejectedValue(new Error("We couldn't draw your card just now. Please try again later."));
    mount(cardMarkup);

    document.querySelector<HTMLButtonElement>("[data-season-card-create]")!.click();
    await settle();

    const button = document.querySelector("[data-season-card-create]");
    expect(button?.hasAttribute("aria-disabled")).toBe(false);
    expect(button?.textContent).toBe("Make another card — 2 left");
    expect(animals()).toEqual(["Red fox"]);
    expect(status()).toBe("We couldn't draw your card just now. Please try again later.");
  });

  it("keeps the invitation when the first card can't be made", async () => {
    vi.spyOn(SeasonCardService, "create").mockRejectedValue(new Error("Your profile is hidden."));
    mount(inviteMarkup);

    document.querySelector<HTMLButtonElement>("[data-season-card-create]")!.click();
    await settle();

    expect(document.querySelector("[data-season-card-invite]")).not.toBeNull();
    expect(document.querySelector("[data-season-card-item]")).toBeNull();
    expect(status()).toBe("Your profile is hidden.");
  });

  it("shares each card's own link with the Web Share API when the browser has it", async () => {
    vi.spyOn(SeasonCardService, "create").mockResolvedValue({ card: owl, cardsLeft: 1 });
    const share = vi.fn().mockResolvedValue(undefined);
    (navigator as { share?: unknown }).share = share;
    const copy = vi.spyOn(clipboard, "copyToClipboard");
    mount(cardMarkup);
    document.querySelector<HTMLButtonElement>("[data-season-card-create]")!.click();
    await settle();

    const buttons = document.querySelectorAll<HTMLButtonElement>("[data-season-card-share]");
    buttons[1].click();
    await settle();
    buttons[0].click();
    await settle();

    expect(share).toHaveBeenNthCalledWith(1, { title: "My Umbraco Wrapped: Red fox", url: card.shareUrl });
    expect(share).toHaveBeenNthCalledWith(2, { title: "My Umbraco Wrapped: Snowy owl", url: owl.shareUrl });
    expect(copy).not.toHaveBeenCalled();
  });

  it("does nothing more when the member closes the share sheet", async () => {
    (navigator as { share?: unknown }).share = vi.fn().mockRejectedValue(new DOMException("Cancelled", "AbortError"));
    const copy = vi.spyOn(clipboard, "copyToClipboard");
    mount(cardMarkup);

    document.querySelector<HTMLButtonElement>("[data-season-card-share]")!.click();
    await settle();

    expect(copy).not.toHaveBeenCalled();
    expect(status()).toBe("");
  });

  it("copies the link when there is no share sheet", async () => {
    const copy = vi.spyOn(clipboard, "copyToClipboard").mockResolvedValue(true);
    mount(cardMarkup);

    document.querySelector<HTMLButtonElement>("[data-season-card-share]")!.click();
    await settle();

    expect(copy).toHaveBeenCalledWith(card.shareUrl);
    expect(status()).toBe("Link copied. Paste it wherever you'd like to share your card.");
  });

  describe("after copying a link", () => {
    beforeEach(() => {
      vi.useFakeTimers();
    });

    afterEach(() => {
      vi.useRealTimers();
    });

    const flip = () => document.querySelector<HTMLElement>("[data-season-card-flip]");
    const shareButton = () => document.querySelector<HTMLButtonElement>("[data-season-card-share]")!;

    it("lays the new wrapper out face up before turning it, so the first Share animates too", async () => {
      vi.spyOn(clipboard, "copyToClipboard").mockResolvedValue(true);
      const flippedWhenLaidOut: boolean[] = [];
      const layout = vi.spyOn(HTMLElement.prototype, "getBoundingClientRect").mockImplementation(function (this: HTMLElement) {
        if (this.matches("[data-season-card-flip]")) flippedWhenLaidOut.push(this.classList.contains("is-flipped"));
        return new DOMRect();
      });
      mount(cardMarkup);

      shareButton().click();
      await vi.advanceTimersByTimeAsync(0);

      expect(flippedWhenLaidOut).toEqual([false]);
      expect(flip()?.classList.contains("is-flipped")).toBe(true);
      layout.mockRestore();
    });

    it("turns the card over to a back that says the link was copied, keeping focus on Share", async () => {
      vi.spyOn(clipboard, "copyToClipboard").mockResolvedValue(true);
      mount(cardMarkup);
      shareButton().focus();

      shareButton().click();
      await vi.advanceTimersByTimeAsync(0);

      expect(flip()?.classList.contains("is-flipped")).toBe(true);
      const back = flip()!.querySelector<HTMLElement>("[data-season-card-back]")!;
      expect(back.textContent).toContain("Link copied");
      expect(back.textContent).toContain("Paste it wherever you'd like to share your card.");
      expect(back.querySelector("svg")).not.toBeNull();
      expect(back.inert).toBe(false);
      // The words are announced by the status line instead; the link stays reachable.
      expect(back.querySelector(".dc-season-card__back-title")?.getAttribute("aria-hidden")).toBe("true");
      expect(back.querySelector(".dc-season-card__back-hint")?.getAttribute("aria-hidden")).toBe("true");
      expect(flip()!.querySelector(".dc-season-card")?.getAttribute("aria-hidden")).toBe("true");
      expect(document.activeElement).toBe(shareButton());
      // Announced once, without showing the same words again under the button.
      const statusLine = document.querySelector("[data-season-card-status]")!;
      expect(statusLine.textContent).toContain("Link copied");
      expect(statusLine.classList.contains("sr-only")).toBe(true);
    });

    it("links from the back to the card's share page", async () => {
      vi.spyOn(clipboard, "copyToClipboard").mockResolvedValue(true);
      mount(cardMarkup);

      shareButton().click();
      await vi.advanceTimersByTimeAsync(0);

      const open = flip()!.querySelector<HTMLAnchorElement>("[data-season-card-open]")!;
      expect(open.getAttribute("href")).toBe(card.shareUrl);
      expect(open.textContent).toContain("Open my Wrapped page");
      expect(open.closest("[aria-hidden]")).toBeNull();

      // Following the link doesn't turn the card back.
      open.addEventListener("click", (event) => event.preventDefault());
      open.click();
      expect(flip()?.classList.contains("is-flipped")).toBe(true);
    });

    it("keeps the back's link out of reach while the card faces up", async () => {
      vi.spyOn(clipboard, "copyToClipboard").mockResolvedValue(true);
      mount(cardMarkup);

      shareButton().click();
      await vi.advanceTimersByTimeAsync(COPIED_RESET_MS + 100);

      expect(flip()?.classList.contains("is-flipped")).toBe(false);
      expect(flip()!.querySelector<HTMLElement>("[data-season-card-back]")!.inert).toBe(true);
    });

    it("stays turned while focus is on the back's link, and turns back once it leaves", async () => {
      vi.spyOn(clipboard, "copyToClipboard").mockResolvedValue(true);
      mount(cardMarkup);

      shareButton().click();
      await vi.advanceTimersByTimeAsync(0);
      flip()!.querySelector<HTMLAnchorElement>("[data-season-card-open]")!.focus();
      await vi.advanceTimersByTimeAsync(COPIED_RESET_MS * 2);
      expect(flip()?.classList.contains("is-flipped")).toBe(true);

      shareButton().focus();
      await vi.advanceTimersByTimeAsync(COPIED_RESET_MS + 100);
      expect(flip()?.classList.contains("is-flipped")).toBe(false);
    });

    it("turns back on Escape, moving focus from the back's link to Share", async () => {
      vi.spyOn(clipboard, "copyToClipboard").mockResolvedValue(true);
      mount(cardMarkup);

      shareButton().click();
      await vi.advanceTimersByTimeAsync(0);
      const open = flip()!.querySelector<HTMLAnchorElement>("[data-season-card-open]")!;
      open.focus();
      open.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));

      expect(flip()?.classList.contains("is-flipped")).toBe(false);
      expect(document.activeElement).toBe(shareButton());
    });

    it("turns back by itself after a moment", async () => {
      vi.spyOn(clipboard, "copyToClipboard").mockResolvedValue(true);
      mount(cardMarkup);

      shareButton().click();
      await vi.advanceTimersByTimeAsync(COPIED_RESET_MS - 100);
      expect(flip()?.classList.contains("is-flipped")).toBe(true);

      await vi.advanceTimersByTimeAsync(200);
      expect(flip()?.classList.contains("is-flipped")).toBe(false);
      expect(flip()!.querySelector(".dc-season-card")?.hasAttribute("aria-hidden")).toBe(false);
    });

    it("turns back early when the back is clicked", async () => {
      vi.spyOn(clipboard, "copyToClipboard").mockResolvedValue(true);
      mount(cardMarkup);
      shareButton().click();
      await vi.advanceTimersByTimeAsync(0);

      flip()!.querySelector<HTMLElement>("[data-season-card-back]")!.click();

      expect(flip()?.classList.contains("is-flipped")).toBe(false);
    });

    it("doesn't turn the card when the share sheet is used", async () => {
      (navigator as { share?: unknown }).share = vi.fn().mockResolvedValue(undefined);
      mount(cardMarkup);

      shareButton().click();
      await vi.advanceTimersByTimeAsync(0);

      expect(flip()).toBeNull();
    });

    it("says under the button when the link couldn't be copied, without turning the card", async () => {
      vi.spyOn(clipboard, "copyToClipboard").mockResolvedValue(false);
      mount(cardMarkup);

      shareButton().click();
      await vi.advanceTimersByTimeAsync(0);

      expect(flip()).toBeNull();
      const error = document.querySelector("[data-season-card-item] [data-season-card-share-error]");
      expect(error?.textContent).toBe("Couldn't copy the link. Please try again.");
      expect(status()).toBe("Couldn't copy the link. Please try again.");

      // Trying again clears the old message.
      vi.spyOn(clipboard, "copyToClipboard").mockResolvedValue(true);
      shareButton().click();
      await vi.advanceTimersByTimeAsync(0);
      expect(document.querySelector("[data-season-card-share-error]")).toBeNull();
      expect(flip()?.classList.contains("is-flipped")).toBe(true);
    });
  });
});

describe("messages", () => {
  it("count the cards left", () => {
    expect(makeAnotherLabel(2)).toBe("Make another card — 2 left");
    expect(readyMessage(1)).toBe("Your card is ready. You can make 1 more this year.");
    expect(readyMessage(0)).toBe("Your card is ready. That was your last card for this year.");
    expect(allMadeMessage(3)).toBe("You've made all 3 of your Umbraco Wrapped cards for this year.");
    expect(allMadeMessage(1)).toBe("You've made your Umbraco Wrapped card for this year.");
  });
});

describe("renderSeasonCardItem", () => {
  it("leaves out the Share button for a card without a link", () => {
    const item = renderSeasonCardItem({ ...card, shareUrl: null });

    expect(item.querySelector("[data-season-card-share]")).toBeNull();
    expect(item.dataset.shareUrl).toBeUndefined();
  });

  it("puts the animal in the Share button's name as text", () => {
    const item = renderSeasonCardItem({ ...card, animalName: "<b>Fox</b>" });

    expect(item.querySelector("[data-season-card-share] b")).toBeNull();
    expect(item.querySelector("[data-season-card-share]")?.textContent).toBe("Share your <b>Fox</b> card");
  });
});

describe("renderSeasonCard", () => {
  it("shows the story under the reason, as text", () => {
    const figure = renderSeasonCard({ ...card, story: "<b>You</b> tend your den." });

    const story = figure.querySelector(".dc-season-card__story");
    expect(story?.textContent).toBe("<b>You</b> tend your den.");
    expect(story?.querySelector("b")).toBeNull();
    expect(figure.querySelector(".dc-season-card__reason")?.nextElementSibling).toBe(story);
  });

  it("shows a card without a story as before", () => {
    expect(renderSeasonCard(card).querySelector(".dc-season-card__story")).toBeNull();
    expect(renderSeasonCard({ ...card, story: null }).querySelector(".dc-season-card__story")).toBeNull();
  });

  it("puts the names in as text, not markup", () => {
    const figure = renderSeasonCard({ ...card, animalName: "<img src=x onerror=alert(1)>", reason: "<b>hi</b>" });

    expect(figure.querySelector("img")).toBeNull();
    expect(figure.querySelector("b")).toBeNull();
    expect(figure.querySelector(".dc-season-card__animal")?.textContent).toBe("<img src=x onerror=alert(1)>");
  });
});

describe("parseSvg", () => {
  it("returns the svg element of well-formed SVG", () => {
    const element = parseSvg(svg);
    expect(element?.localName).toBe("svg");
    expect(element?.querySelector("circle")).not.toBeNull();
  });

  it("returns nothing for markup that isn't an SVG document", () => {
    expect(parseSvg("")).toBeNull();
    expect(parseSvg("<div>not svg</div>")).toBeNull();
    expect(parseSvg("<svg xmlns='http://www.w3.org/2000/svg'><unclosed></svg>")).toBeNull();
  });
});
