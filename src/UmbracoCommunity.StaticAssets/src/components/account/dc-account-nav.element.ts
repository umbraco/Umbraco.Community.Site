import { customElement } from "lit/decorators.js";

const elementName = "dc-account-nav";

/**
 * The account page's side menu. Server rendered, all panels visible and the menu links plain in-page anchors, so it all
 * works without JavaScript; once this element upgrades it shows one panel at a time:
 * - the address's hash picks the panel (`/account#timeline`), the first one when it names none; a hash naming something
 *   inside a panel opens that panel, and a closed `<details>` it names (or that holds what it names) is opened too
 *   (`/account#delete-account`);
 * - choosing a menu link adds a history entry, so back and forward move between panels;
 * - the open panel's link gets `aria-current="page"`, and on a switch focus moves to the panel's heading and the panel's
 *   top is scrolled into view when it would otherwise be missed (see `#bringIntoView`).
 *
 * Markup: menu links carry `data-account-nav-link` and `href="#{panel id}"`; panels carry `data-account-panel` and an
 * id, and start with a heading (`tabindex="-1"`).
 */
@customElement(elementName)
export class AccountNavElement extends HTMLElement {
  #panels: HTMLElement[] = [];
  #links: HTMLAnchorElement[] = [];
  #active: HTMLElement | null = null;

  readonly #onClick = (event: MouseEvent) => {
    if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) {
      return;
    }
    const link = (event.target as Element | null)?.closest<HTMLAnchorElement>("a[data-account-nav-link]");
    const panel = link ? this.#panelFor(link.hash) : null;
    if (!link || !panel) return;

    event.preventDefault();
    if (panel !== this.#active) {
      history.pushState(history.state, "", link.hash);
    }
    this.#show(panel, true);
  };

  // Back and forward between panels, and links elsewhere on the page that point at a panel.
  readonly #onLocationChange = () => {
    const panel = this.#panelFor(window.location.hash) ?? this.#panels[0];
    if (panel && panel !== this.#active) this.#show(panel, true);
    this.#openDetailsFor(window.location.hash);
  };

  connectedCallback() {
    this.#panels = [...this.querySelectorAll<HTMLElement>("[data-account-panel]")];
    this.#links = [...this.querySelectorAll<HTMLAnchorElement>("a[data-account-nav-link]")];
    if (this.#panels.length === 0) return;

    // On arrival the panel is just shown; focus stays where the browser put it.
    this.#show(this.#panelFor(window.location.hash) ?? this.#panels[0], false);
    this.#openDetailsFor(window.location.hash);

    this.addEventListener("click", this.#onClick);
    window.addEventListener("popstate", this.#onLocationChange);
    window.addEventListener("hashchange", this.#onLocationChange);
  }

  disconnectedCallback() {
    this.removeEventListener("click", this.#onClick);
    window.removeEventListener("popstate", this.#onLocationChange);
    window.removeEventListener("hashchange", this.#onLocationChange);
  }

  /** The element inside this menu's panels that a hash names, if any. */
  #targetFor(hash: string): HTMLElement | null {
    const id = decodeURIComponent(hash.replace(/^#/, ""));
    if (!id) return null;
    const target = this.ownerDocument.getElementById(id);
    return target && this.contains(target) ? target : null;
  }

  /** The panel a hash names: the panel itself, or the panel holding the element it names. */
  #panelFor(hash: string): HTMLElement | null {
    const target = this.#targetFor(hash);
    if (!target) return null;
    return this.#panels.find((panel) => panel === target || panel.contains(target)) ?? null;
  }

  /** Opens the closed `<details>` a hash names, or the one holding the element it names. */
  #openDetailsFor(hash: string) {
    const details = this.#targetFor(hash)?.closest("details");
    if (details && this.contains(details) && !details.open) details.open = true;
  }

  #show(panel: HTMLElement, moveFocus: boolean) {
    this.#active = panel;
    for (const other of this.#panels) {
      other.hidden = other !== panel;
    }
    for (const link of this.#links) {
      if (link.hash === `#${panel.id}`) {
        link.setAttribute("aria-current", "page");
      } else {
        link.removeAttribute("aria-current");
      }
    }

    if (moveFocus) {
      const heading = panel.querySelector<HTMLElement>("h2, h3, [tabindex='-1']");
      heading?.focus({ preventScroll: true });
      this.#bringIntoView(panel);
    }
  }

  /**
   * Scrolls the panel's top into view, clear of the site's fixed header and, from --md up, the compact profile bar (the
   * page's scroll padding plus the panel's scroll margin), when it is above the screen (a long panel may have been
   * scrolled far down) or, where the menu sits above the panels (small screens), when it starts in the lower half of
   * the screen or below it, so a switch made from the menu doesn't go unnoticed. Left alone otherwise, so the page
   * doesn't jump; smooth unless the visitor prefers reduced motion.
   */
  #bringIntoView(panel: HTMLElement) {
    const top = panel.getBoundingClientRect().top;
    const clearOfHeader =
      (parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop) || 0) +
      (parseFloat(getComputedStyle(panel).scrollMarginTop) || 0);
    const menu = this.querySelector("nav");
    const menuAbove = !!menu && menu.getBoundingClientRect().bottom <= top;
    if (top >= clearOfHeader && !(menuAbove && top > window.innerHeight / 2)) return;

    const reduceMotion = window.matchMedia?.("(prefers-reduced-motion: reduce)").matches ?? false;
    panel.scrollIntoView?.({ block: "start", behavior: reduceMotion ? "auto" : "smooth" });
  }
}

declare global {
  interface HTMLElementTagNameMap {
    [elementName]: AccountNavElement;
  }
}
