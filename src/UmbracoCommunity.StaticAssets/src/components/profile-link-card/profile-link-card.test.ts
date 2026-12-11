import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { initProfileLinkCards, placeCard, readCardData, renderCard } from "./profile-link-card.js";

function link(attributes: Record<string, string>): HTMLAnchorElement {
  const a = document.createElement("a");
  a.className = "dc-profile-link";
  a.href = "/p/jane/";
  for (const [name, value] of Object.entries(attributes)) a.setAttribute(name, value);
  a.textContent = "Jane";
  return a;
}

describe("readCardData", () => {
  it("reads the card's details from the link", () => {
    const data = readCardData(
      link({
        "data-card-name": "Jane Doe",
        "data-card-avatar": "/media/jane.webp",
        "data-card-headline": "Developer",
        "data-card-mvp-years": "2026,2025",
        "data-card-mvp-current": "",
      }),
    );

    expect(data).toEqual({
      name: "Jane Doe",
      avatarUrl: "/media/jane.webp",
      headline: "Developer",
      mvpYears: [2026, 2025],
      isCurrentMvp: true,
    });
  });

  it("has no MVP years or headline when they're left out", () => {
    const data = readCardData(link({ "data-card-name": "Jane", "data-card-avatar": "/a.webp" }));

    expect(data?.mvpYears).toEqual([]);
    expect(data?.isCurrentMvp).toBe(false);
    expect(data?.headline).toBeUndefined();
  });

  it("is null without a name", () => {
    expect(readCardData(link({}))).toBeNull();
  });
});

describe("renderCard", () => {
  it("shows the photo, name, MVP count and headline as text", () => {
    const card = document.createElement("div");
    renderCard(card, {
      name: "<b>Jane</b>",
      avatarUrl: "/a.webp",
      headline: "Dev",
      mvpYears: [2026, 2025],
      isCurrentMvp: true,
    });

    expect(card.querySelector("img")?.className).toContain("dc-profile-link-card__avatar--mvp");
    expect(card.querySelector(".dc-profile-link-card__name")?.textContent).toBe("<b>Jane</b>");
    expect(card.querySelector("b")).toBeNull();
    expect(card.querySelector(".dc-profile-link-card__mvp")?.textContent).toBe("MVP × 2");
    expect(card.querySelector(".dc-profile-link-card__mvp")?.getAttribute("title")).toBe("Umbraco MVP 2026, 2025");
    expect(card.querySelector(".dc-profile-link-card__headline")?.textContent).toBe("Dev");
  });

  it("leaves out the MVP pill and headline when there are none", () => {
    const card = document.createElement("div");
    renderCard(card, { name: "Jane", avatarUrl: "/a.webp", mvpYears: [], isCurrentMvp: false });

    expect(card.querySelector(".dc-profile-link-card__mvp")).toBeNull();
    expect(card.querySelector(".dc-profile-link-card__headline")).toBeNull();
  });
});

describe("placeCard", () => {
  const viewport = { width: 1000, height: 800, scrollX: 0, scrollY: 500 };
  const card = { width: 300, height: 120 };

  it("goes under the link, in page coordinates", () => {
    expect(placeCard({ top: 100, bottom: 120, left: 200 }, card, viewport)).toEqual({ top: 628, left: 200 });
  });

  it("goes above the link when it doesn't fit below", () => {
    expect(placeCard({ top: 700, bottom: 720, left: 200 }, card, viewport)).toEqual({ top: 500 + 700 - 8 - 120, left: 200 });
  });

  it("stays below when it fits neither way", () => {
    expect(placeCard({ top: 50, bottom: 70, left: 200 }, { width: 300, height: 760 }, viewport).top).toBe(578);
  });

  it("stays inside the viewport horizontally", () => {
    expect(placeCard({ top: 100, bottom: 120, left: 900 }, card, viewport).left).toBe(692);
    expect(placeCard({ top: 100, bottom: 120, left: -20 }, card, viewport).left).toBe(8);
  });
});

describe("initProfileLinkCards", () => {
  let stop: (() => void) | undefined;

  // jsdom's :focus-visible depends on earlier tests' events, so treat every focus as keyboard focus here.
  beforeEach(() => {
    const matches = Element.prototype.matches;
    vi.spyOn(Element.prototype, "matches").mockImplementation(function (this: Element, selector: string) {
      return selector === ":focus-visible" ? true : matches.call(this, selector);
    });
  });

  afterEach(() => {
    vi.restoreAllMocks();
    (document.activeElement as HTMLElement | null)?.blur();
    stop?.();
    document.body.replaceChildren();
  });

  it("shows the card when the link gets keyboard focus and closes it on Escape", () => {
    const a = link({ "data-card-name": "Jane Doe", "data-card-avatar": "/a.webp" });
    document.body.append(a);
    stop = initProfileLinkCards();

    a.focus();
    const card = document.querySelector<HTMLElement>(".dc-profile-link-card");
    expect(card?.hidden).toBe(false);
    expect(card?.getAttribute("aria-hidden")).toBe("true");
    expect(card?.textContent).toContain("Jane Doe");

    document.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape" }));
    expect(card?.hidden).toBe(true);
  });

  it("closes the card when focus leaves the link", () => {
    const a = link({ "data-card-name": "Jane Doe", "data-card-avatar": "/a.webp" });
    document.body.append(a);
    stop = initProfileLinkCards();

    a.focus();
    a.blur();

    expect(document.querySelector<HTMLElement>(".dc-profile-link-card")?.hidden).toBe(true);
  });

  it("ignores links without card details", () => {
    const a = link({});
    document.body.append(a);
    stop = initProfileLinkCards();

    a.focus();

    expect(document.querySelector(".dc-profile-link-card")).toBeNull();
  });
});
