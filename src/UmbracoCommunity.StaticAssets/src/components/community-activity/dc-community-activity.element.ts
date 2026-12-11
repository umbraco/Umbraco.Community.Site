import { customElement } from "lit/decorators.js";

const elementName = "dc-community-activity";

/**
 * Enhances the server-rendered Community activity block. "Load more" is a plain link (`?activity-before=`), so it works
 * without JavaScript; this element loads the next page in place instead, from the community activity API (the link's
 * `data-api-url`), which answers with the same [data-activity-days] and [data-activity-more] markup the block renders.
 * It appends the new days, swaps in the new "Load more" link (or none on the last page), moves focus to the first new
 * day's heading and announces how many entries were added in the [data-activity-status] live region. If the fetch
 * fails it follows the link instead.
 */
@customElement(elementName)
export class DcCommunityActivityElement extends HTMLElement {
    #controller?: AbortController;

    connectedCallback() {
        this.addEventListener("click", this.#onClick);
    }

    disconnectedCallback() {
        this.#controller?.abort();
        this.removeEventListener("click", this.#onClick);
    }

    #onClick = (event: MouseEvent) => {
        if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        const more = (event.target as Element | null)?.closest?.<HTMLAnchorElement>("[data-activity-more-link]");
        if (!more || !this.contains(more) || !more.dataset.apiUrl) return;
        event.preventDefault();
        void this.loadMore(more);
    };

    /** Appends the page "Load more" `link` points to. */
    async loadMore(link: HTMLAnchorElement) {
        const result = await this.#fetchPage(link.dataset.apiUrl!);
        if (result === null) {
            window.location.assign(link.href);
            return;
        }
        if (result === undefined) return;

        this.#announce(result.entries === 0
            ? "Nothing older to show."
            : `${result.entries} more ${result.entries === 1 ? "entry" : "entries"} loaded.`);

        // Focus the first new day's heading, so keyboard and screen reader users carry on from there.
        const headingId = result.added[0]?.querySelector("h2, h3")?.id;
        if (headingId) this.querySelector<HTMLElement>(`#${CSS.escape(headingId)}`)?.focus();
    }

    /**
     * Fetches a page from the API and appends its days to the feed. Returns what was added, null when it failed (so the
     * caller can fall back) or undefined when a newer request took over.
     */
    async #fetchPage(href: string): Promise<{ entries: number; added: Element[] } | null | undefined> {
        const days = this.querySelector<HTMLElement>("[data-activity-days]");
        const more = this.querySelector<HTMLElement>("[data-activity-more]");
        if (!days || !more) return null;

        this.#controller?.abort();
        const controller = new AbortController();
        this.#controller = controller;
        days.setAttribute("aria-busy", "true");

        try {
            const response = await fetch(href, { signal: controller.signal, headers: { Accept: "text/html" } });
            if (!response.ok) throw new Error(`Activity feed responded ${response.status}`);
            const page = new DOMParser().parseFromString(await response.text(), "text/html");
            const freshDays = page.querySelector("[data-activity-days]");
            const freshMore = page.querySelector("[data-activity-more]");
            if (!freshDays) throw new Error("No activity in the response");
            if (controller.signal.aborted) return undefined;

            const entries = freshDays.querySelectorAll(".community-activity__entry").length;
            const added = Array.from(freshDays.querySelectorAll(".community-activity__day"), (day) => document.importNode(day, true));
            days.append(...added);
            more.innerHTML = freshMore?.innerHTML ?? "";
            return { entries, added };
        } catch {
            return controller.signal.aborted ? undefined : null;
        } finally {
            if (this.#controller === controller) days.removeAttribute("aria-busy");
        }
    }

    #announce(text: string) {
        const status = this.querySelector<HTMLElement>("[data-activity-status]");
        if (status) status.textContent = text;
    }
}

declare global {
    interface HTMLElementTagNameMap {
        [elementName]: DcCommunityActivityElement;
    }
}
