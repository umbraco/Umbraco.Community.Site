import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { AccountNavElement } from "./dc-account-nav.element";

if (!customElements.get("dc-account-nav")) {
  customElements.define("dc-account-nav", AccountNavElement);
}

// The markup AccountPage.cshtml renders.
const markup = `
  <dc-account-nav>
    <nav class="account-page__nav" aria-label="Account">
      <ul>
        <li><a href="#profile" data-account-nav-link>Profile</a></li>
        <li><a href="#timeline" data-account-nav-link>Timeline</a></li>
        <li><a href="#feeds" data-account-nav-link>Feeds &amp; links</a></li>
      </ul>
    </nav>
    <div>
      <section id="profile" data-account-panel>
        <h2 tabindex="-1">Profile</h2>
        <details id="delete-account"><summary>Delete my account</summary><p id="delete-warning">Can't be undone</p></details>
      </section>
      <section id="timeline" data-account-panel><h2 tabindex="-1">Timeline</h2></section>
      <section id="feeds" data-account-panel>
        <h2 tabindex="-1">Feeds &amp; links</h2>
        <p id="link-suggestions">Links we found</p>
      </section>
    </div>
  </dc-account-nav>
`;

// The test setup replaces window.location with a plain object; this sets its hash.
function setHash(hash: string) {
  (window as unknown as { location: object }).location = { ...window.location, hash };
}

function mount(hash = ""): AccountNavElement {
  setHash(hash);
  document.body.innerHTML = markup;
  return document.querySelector("dc-account-nav")!;
}

function shown(): string[] {
  return [...document.querySelectorAll<HTMLElement>("[data-account-panel]")].filter((p) => !p.hidden).map((p) => p.id);
}

function link(name: string): HTMLAnchorElement {
  return document.querySelector<HTMLAnchorElement>(`a[href="#${name}"]`)!;
}

function current(): string[] {
  return [...document.querySelectorAll('[aria-current="page"]')].map((a) => a.getAttribute("href")!);
}

describe("dc-account-nav", () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  afterEach(() => {
    document.body.innerHTML = "";
    setHash("");
    vi.unstubAllGlobals();
  });

  it("shows the first panel when the address names none, and marks its link as current", () => {
    mount();

    expect(shown()).toEqual(["profile"]);
    expect(current()).toEqual(["#profile"]);
  });

  it("shows the panel the address's hash names, without moving focus", () => {
    mount("#timeline");

    expect(shown()).toEqual(["timeline"]);
    expect(current()).toEqual(["#timeline"]);
    expect(document.activeElement).toBe(document.body);
  });

  it("shows the panel holding the element the hash names", () => {
    mount("#link-suggestions");

    expect(shown()).toEqual(["feeds"]);
  });

  it("opens the <details> the hash names, in its panel", () => {
    mount("#delete-account");

    expect(shown()).toEqual(["profile"]);
    expect(document.querySelector<HTMLDetailsElement>("#delete-account")!.open).toBe(true);
  });

  it("opens the <details> holding the element the hash names", () => {
    mount("#delete-warning");

    expect(document.querySelector<HTMLDetailsElement>("#delete-account")!.open).toBe(true);
  });

  it("leaves <details> closed when the hash names something else", () => {
    mount("#profile");

    expect(document.querySelector<HTMLDetailsElement>("#delete-account")!.open).toBe(false);
  });

  it("opens the <details> a later hash change names, switching panels", () => {
    vi.spyOn(history, "pushState").mockImplementation(() => {});
    mount("#feeds");
    expect(shown()).toEqual(["feeds"]);

    setHash("#delete-account");
    window.dispatchEvent(new HashChangeEvent("hashchange"));

    expect(shown()).toEqual(["profile"]);
    expect(document.querySelector<HTMLDetailsElement>("#delete-account")!.open).toBe(true);
  });

  it("falls back to the first panel for a hash it doesn't know", () => {
    mount("#nothing-here");

    expect(shown()).toEqual(["profile"]);
  });

  it("switches panels from the menu, adds a history entry and moves focus to the panel's heading", () => {
    const pushState = vi.spyOn(history, "pushState").mockImplementation(() => {});
    mount();

    link("feeds").click();

    expect(shown()).toEqual(["feeds"]);
    expect(current()).toEqual(["#feeds"]);
    expect(pushState).toHaveBeenCalledWith(null, "", "#feeds");
    expect(document.activeElement).toBe(document.querySelector("#feeds h2"));
  });

  it("follows back and forward", () => {
    vi.spyOn(history, "pushState").mockImplementation(() => {});
    mount();
    link("timeline").click();
    expect(shown()).toEqual(["timeline"]);

    setHash("#profile");
    window.dispatchEvent(new PopStateEvent("popstate"));

    expect(shown()).toEqual(["profile"]);
    expect(current()).toEqual(["#profile"]);
    expect(document.activeElement).toBe(document.querySelector("#profile h2"));
  });

  it("leaves a click with a modifier key to the browser", () => {
    mount();

    link("feeds").dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true, ctrlKey: true }));

    expect(shown()).toEqual(["profile"]);
  });

  describe("bringing the chosen panel into view", () => {
    // jsdom has no layout: places the menu and a panel on the screen (tops and bottoms in px from the top of a
    // 800px-tall screen) and records what the panel is scrolled with.
    function layout(menu: { top: number; bottom: number }, panel: { top: number }, reduceMotion = false) {
      vi.stubGlobal("innerHeight", 800);
      vi.stubGlobal("matchMedia", (query: string) => ({ matches: reduceMotion && query.includes("reduce") }));
      vi.spyOn(document.querySelector("nav")!, "getBoundingClientRect").mockReturnValue({ ...menu } as DOMRect);
      const target = document.querySelector<HTMLElement>("#feeds")!;
      vi.spyOn(target, "getBoundingClientRect").mockReturnValue({ top: panel.top } as DOMRect);
      const scrollIntoView = vi.fn();
      target.scrollIntoView = scrollIntoView;
      return scrollIntoView;
    }

    beforeEach(() => {
      vi.spyOn(history, "pushState").mockImplementation(() => {});
    });

    it("scrolls to a panel that starts low on the screen when the menu sits above it (small screens)", () => {
      mount();
      const scrollIntoView = layout({ top: 300, bottom: 600 }, { top: 640 });

      link("feeds").click();

      expect(scrollIntoView).toHaveBeenCalledWith({ block: "start", behavior: "smooth" });
      expect(document.activeElement).toBe(document.querySelector("#feeds h2"));
    });

    it("jumps instead of scrolling smoothly when the visitor prefers reduced motion", () => {
      mount();
      const scrollIntoView = layout({ top: 300, bottom: 600 }, { top: 640 }, true);

      link("feeds").click();

      expect(scrollIntoView).toHaveBeenCalledWith({ block: "start", behavior: "auto" });
    });

    it("leaves the page where it is when the panel already starts in the top half of the screen", () => {
      mount();
      const scrollIntoView = layout({ top: 20, bottom: 220 }, { top: 250 });

      link("feeds").click();

      expect(scrollIntoView).not.toHaveBeenCalled();
    });

    it("leaves the page where it is when the menu is beside the panel (--md up), however low the panel starts", () => {
      mount();
      const scrollIntoView = layout({ top: 640, bottom: 1000 }, { top: 640 });

      link("feeds").click();

      expect(scrollIntoView).not.toHaveBeenCalled();
    });

    it("scrolls back up to a panel whose top is above the screen", () => {
      mount();
      const scrollIntoView = layout({ top: -900, bottom: -700 }, { top: -650 });

      link("feeds").click();

      expect(scrollIntoView).toHaveBeenCalledWith({ block: "start", behavior: "smooth" });
    });
  });
});
