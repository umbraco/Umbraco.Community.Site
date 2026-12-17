import { customElement } from "lit/decorators.js";
import type { MapHandle, MapPlace } from "./map-renderer.js";

const elementName = "dc-map";
export const PLACE_PARAM = "place";

/** Adds the interactive map to the server-rendered list of places, which stays as it is if the map can't load. */
@customElement(elementName)
export class DcMapElement extends HTMLElement {
    #observer?: IntersectionObserver;
    #map?: MapHandle;
    #selected?: string;
    #returnFocus?: HTMLElement;

    get #items() {
        return [...this.querySelectorAll<HTMLElement>("li[data-place]")];
    }

    #item(slug: string) {
        return this.#items.find((item) => item.dataset.place === slug);
    }

    connectedCallback() {
        if (!this.querySelector("[data-map-canvas]") || !this.#items.length) return;
        this.#observer = new IntersectionObserver(
            (entries) => {
                if (!entries.some((entry) => entry.isIntersecting)) return;
                this.#observer?.disconnect();
                void this.#load();
            },
            { rootMargin: "300px" },
        );
        this.#observer.observe(this);
    }

    disconnectedCallback() {
        this.#observer?.disconnect();
        this.#map?.destroy();
        this.#map = undefined;
    }

    async #load() {
        const canvas = this.querySelector<HTMLElement>("[data-map-canvas]")!;
        const places: MapPlace[] = this.#items.map((item) => ({
            slug: item.dataset.place ?? "",
            name: item.querySelector("[data-place-name]")?.textContent?.trim() ?? "",
            number: item.querySelector("[data-place-number]")?.textContent?.trim() ?? "",
            category: item.dataset.category ?? "other",
            categoryLabel: item.closest(".dc-map-places__group")?.querySelector("h4")?.textContent?.trim() ?? "",
            lat: Number(item.dataset.lat),
            lng: Number(item.dataset.lng),
        }));

        this.classList.add("is-enhanced");
        canvas.hidden = false;
        try {
            const { renderMap } = await import("./map-renderer.js");
            this.#map = await renderMap(canvas, {
                tiles: this.dataset.tiles ?? "/map/copenhagen.pmtiles",
                places,
                onMarkerClick: (slug) => this.select(slug, this.#map?.marker(slug)),
            });
        } catch (error) {
            console.warn("The map couldn't load, so only the list of places is shown.", error);
            this.classList.remove("is-enhanced");
            canvas.hidden = true;
            return;
        }

        this.#enhanceList();
        this.querySelector<HTMLButtonElement>("[data-map-back]")?.addEventListener("click", () => this.back());
        this.querySelector<HTMLElement>("[data-map-details]")?.addEventListener("keydown", (event) => {
            if (event.key === "Escape") this.back();
        });
        this.classList.add("is-ready");

        const fromUrl = new URLSearchParams(window.location.search).get(PLACE_PARAM);
        if (fromUrl && this.#item(fromUrl)) this.select(fromUrl, undefined, { focus: false, animate: false });
    }

    #enhanceList() {
        for (const item of this.#items) {
            const name = item.querySelector<HTMLElement>("[data-place-name]");
            if (!name || name.querySelector("button")) continue;
            const button = document.createElement("button");
            button.type = "button";
            button.className = "dc-map-place__select";
            button.dataset.mapSelect = item.dataset.place;
            button.append(...name.childNodes);
            name.append(button);
            button.addEventListener("click", () => this.select(item.dataset.place!, button));
        }
    }

    select(slug: string, origin?: HTMLElement, { focus = true, animate = !reducedMotion() } = {}) {
        const item = this.#item(slug);
        const details = this.querySelector<HTMLElement>("[data-map-details]");
        const body = this.querySelector<HTMLElement>("[data-map-details-body]");
        if (!item || !details || !body) return;

        this.#selected = slug;
        this.#returnFocus = origin;
        this.#highlight(slug);

        body.replaceChildren(...detailsFor(item));
        details.hidden = false;
        this.querySelector<HTMLElement>("[data-map-list]")?.setAttribute("hidden", "");

        this.#map?.showPlace(slug, animate);
        this.#announce(`Showing ${placeName(item)}`);
        setPlaceParam(slug);
        if (focus) body.querySelector<HTMLElement>("[data-map-details-heading]")?.focus();
    }

    back() {
        if (!this.#selected) return;
        const slug = this.#selected;
        this.#selected = undefined;
        this.#highlight(undefined);

        this.querySelector<HTMLElement>("[data-map-details]")?.setAttribute("hidden", "");
        this.querySelector<HTMLElement>("[data-map-list]")?.removeAttribute("hidden");

        this.#announce("Showing all places");
        setPlaceParam(undefined);
        const target = this.#returnFocus?.isConnected
            ? this.#returnFocus
            : this.querySelector<HTMLElement>(`[data-map-select="${CSS.escape(slug)}"]`);
        target?.focus();
        this.#returnFocus = undefined;
    }

    #highlight(slug: string | undefined) {
        for (const item of this.#items) {
            const selected = item.dataset.place === slug;
            item.classList.toggle("is-selected", selected);
            const marker = this.#map?.marker(item.dataset.place ?? "");
            marker?.classList.toggle("is-selected", selected);
            marker?.setAttribute("aria-pressed", String(selected));
        }
        this.#map?.highlight(slug);
    }

    #announce(message: string) {
        const status = this.querySelector<HTMLElement>("[data-map-status]");
        if (status) status.textContent = message;
    }
}

function reducedMotion() {
    return window.matchMedia?.("(prefers-reduced-motion: reduce)").matches ?? false;
}

function placeName(item: HTMLElement) {
    return item.querySelector("[data-place-name]")?.textContent?.trim() ?? "";
}

export function detailsFor(item: HTMLElement): Node[] {
    const heading = document.createElement("h4");
    heading.className = "dc-map-details__name";
    heading.tabIndex = -1;
    heading.dataset.mapDetailsHeading = "";
    heading.textContent = placeName(item);

    const nodes: Node[] = [heading];
    const image = item.querySelector<HTMLImageElement>(".dc-map-place__image");
    if (image) nodes.push(image.cloneNode(true));
    for (const part of item.querySelectorAll(".dc-map-place__address, .dc-map-place__description, .dc-map-place__links")) {
        nodes.push(part.cloneNode(true));
    }
    return nodes;
}

function setPlaceParam(slug: string | undefined) {
    const url = new URL(window.location.href);
    if (slug) url.searchParams.set(PLACE_PARAM, slug);
    else url.searchParams.delete(PLACE_PARAM);
    window.history.replaceState(window.history.state, "", url);
}

declare global {
    interface HTMLElementTagNameMap {
        [elementName]: DcMapElement;
    }
}
