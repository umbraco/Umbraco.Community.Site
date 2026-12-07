import { customElement } from "lit/decorators.js";

const elementName = "dc-profile-directory";
export const SEARCH_DELAY_MS = 300;

/**
 * Refreshes the profile directory's results as the visitor types or ticks "MVPs only", without the Search button.
 * The form is a plain GET form, so without JavaScript it still works: this only fetches the page for the new query,
 * swaps in its [data-directory-results] and keeps the address in step (history.replaceState). The result count is
 * announced through the [data-directory-status] live region. If a fetch fails, it falls back to loading the page.
 */
@customElement(elementName)
export class DcProfileDirectoryElement extends HTMLElement {
    #form?: HTMLFormElement | null;
    #timer?: ReturnType<typeof setTimeout>;
    #controller?: AbortController;

    connectedCallback() {
        this.#form = this.querySelector<HTMLFormElement>("[data-directory-form]");
        if (!this.#form || !this.#results) return;

        this.classList.add("is-live");
        this.#form.addEventListener("input", this.#onInput);
        this.#form.addEventListener("change", this.#onChange);
        this.#form.addEventListener("submit", this.#onSubmit);
    }

    disconnectedCallback() {
        clearTimeout(this.#timer);
        this.#controller?.abort();
        this.#form?.removeEventListener("input", this.#onInput);
        this.#form?.removeEventListener("change", this.#onChange);
        this.#form?.removeEventListener("submit", this.#onSubmit);
    }

    get #results() {
        return this.querySelector<HTMLElement>("[data-directory-results]");
    }

    #onInput = (event: Event) => {
        if (!(event.target instanceof HTMLInputElement) || event.target.type !== "search") return;
        clearTimeout(this.#timer);
        this.#timer = setTimeout(() => void this.refresh(), SEARCH_DELAY_MS);
    };

    #onChange = (event: Event) => {
        if (!(event.target instanceof HTMLInputElement) || event.target.type !== "checkbox") return;
        clearTimeout(this.#timer);
        void this.refresh();
    };

    #onSubmit = (event: Event) => {
        event.preventDefault();
        clearTimeout(this.#timer);
        void this.refresh();
    };

    /** The address of the first page of results for what the form says now. */
    url(): URL {
        const url = new URL(this.#form?.getAttribute("action") || window.location.pathname, window.location.href);
        const params = new URLSearchParams();
        for (const [key, value] of new FormData(this.#form ?? undefined)) {
            const text = typeof value === "string" ? value.trim() : "";
            if (text) params.append(key, text);
        }
        url.search = params.toString();
        return url;
    }

    async refresh() {
        const results = this.#results;
        if (!results) return;

        const url = this.url();
        this.#controller?.abort();
        const controller = new AbortController();
        this.#controller = controller;
        results.setAttribute("aria-busy", "true");

        try {
            const response = await fetch(url, { signal: controller.signal, headers: { Accept: "text/html" } });
            if (!response.ok) throw new Error(`Directory responded ${response.status}`);
            const page = new DOMParser().parseFromString(await response.text(), "text/html");
            const fresh = page.querySelector("[data-directory-results]");
            if (!fresh) throw new Error("No results in the directory page");
            if (controller.signal.aborted) return;

            results.innerHTML = fresh.innerHTML;
            history.replaceState(history.state, "", url);
            this.#announce(results);
        } catch (error) {
            if (controller.signal.aborted) return;
            window.location.assign(url.href);
        } finally {
            if (this.#controller === controller) results.removeAttribute("aria-busy");
        }
    }

    #announce(results: HTMLElement) {
        const status = this.querySelector<HTMLElement>("[data-directory-status]");
        if (!status) return;
        const count = results.querySelector<HTMLElement>("[data-directory-count]") ?? results;
        status.textContent = (count.textContent ?? "").replace(/\s+/g, " ").trim();
    }
}

declare global {
    interface HTMLElementTagNameMap {
        [elementName]: DcProfileDirectoryElement;
    }
}
