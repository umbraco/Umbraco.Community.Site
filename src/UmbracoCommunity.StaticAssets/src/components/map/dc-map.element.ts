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
    #places = new Map<string, MapPlace>();
    #card?: HTMLElement;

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
            name: placeName(item),
            number: item.querySelector("[data-place-number]")?.textContent?.trim() ?? "",
            category: item.dataset.category ?? "other",
            categoryLabel: item.closest(".dc-map-places__group")?.querySelector("h4")?.textContent?.trim() ?? "",
            lat: Number(item.dataset.lat),
            lng: Number(item.dataset.lng),
        }));
        this.#places = new Map(places.map((place) => [place.slug, place]));

        this.classList.add("is-enhanced");
        canvas.hidden = false;
        try {
            const { renderMap } = await import("./map-renderer.js");
            this.#map = await renderMap(canvas, {
                tiles: this.dataset.tiles ?? "/map/copenhagen.pmtiles",
                places,
                onMarkerClick: (slug) => this.#toggle(slug, this.#map?.marker(slug)),
                onBack: () => {
                    const home = this.#home;
                    const marker = this.#map?.marker(home.slug);
                    this.select(home.slug, marker);
                    if (isWide()) marker?.focus();
                },
            });
        } catch (error) {
            console.warn("The map couldn't load, so only the list of places is shown.", error);
            this.classList.remove("is-enhanced");
            canvas.hidden = true;
            return;
        }

        const home = places.find((place) => place.category === "main-venue") ?? places[0];
        this.#enhanceList(home);
        this.#card = createCard(() => this.deselect());
        canvas.append(this.#card);
        canvas.after(createFooter(home));
        this.addEventListener("keydown", (event) => {
            if (event.key === "Escape" && this.#selected) this.deselect();
        });
        this.classList.add("is-ready");

        const fromUrl = new URLSearchParams(window.location.search).get(PLACE_PARAM);
        if (fromUrl && this.#item(fromUrl)) this.select(fromUrl, undefined, { focus: false, animate: false });
    }

    #enhanceList(home: MapPlace) {
        for (const item of this.#items) {
            const slug = item.dataset.place!;
            const place = this.#places.get(slug)!;
            const name = item.querySelector<HTMLElement>("[data-place-name]");
            if (!name || name.querySelector("button")) continue;

            const more = document.createElement("div");
            more.className = "dc-map-place__more";
            more.id = `${item.id || slug}-more`;
            const street = item.querySelector(".dc-map-place__address")?.textContent?.trim().split(",")[0] ?? "";
            const walk = document.createElement("p");
            walk.className = "dc-map-place__walk";
            walk.textContent = place === home ? `The ${place.categoryLabel.toLowerCase() || "main venue"}.` : `About ${walkingMinutes(home, place)} minutes on foot from ${home.name}.`;
            const parts = [...item.querySelectorAll(".dc-map-place__body > :not([data-place-name]), .dc-map-place__image")];
            more.append(...parts);
            const links = more.querySelector(".dc-map-place__links");
            if (links) links.before(walk);
            else more.append(walk);

            const button = document.createElement("button");
            button.type = "button";
            button.className = "dc-map-place__select";
            button.dataset.mapSelect = slug;
            button.setAttribute("aria-expanded", "false");
            button.setAttribute("aria-controls", more.id);
            button.innerHTML = `<span class="dc-map-place__ring" aria-hidden="true"></span><span class="dc-map-place__name"></span><span class="sr-only">, </span><span class="dc-map-place__meta"></span>`;
            button.querySelector(".dc-map-place__ring")!.textContent = place.number;
            button.querySelector(".dc-map-place__name")!.textContent = place.name;
            const meta = button.querySelector(".dc-map-place__meta")!;
            meta.textContent = place.categoryLabel;
            if (street) {
                const short = document.createElement("span");
                short.className = "dc-map-place__street";
                short.textContent = ` · ${street}`;
                meta.append(short);
            }
            name.replaceChildren(button);
            name.closest(".dc-map-place__body")!.append(more);
            button.addEventListener("click", () => this.#toggle(slug, button));

            const hover = (on: boolean) => this.#hover(slug, on);
            item.addEventListener("pointerenter", () => hover(true));
            item.addEventListener("pointerleave", () => hover(false));
            item.addEventListener("focusin", () => hover(true));
            item.addEventListener("focusout", () => hover(false));
            const marker = this.#map?.marker(slug);
            marker?.addEventListener("pointerenter", () => hover(true));
            marker?.addEventListener("pointerleave", () => hover(false));
            marker?.addEventListener("focus", () => hover(true));
            marker?.addEventListener("blur", () => hover(false));
        }
    }

    #hover(slug: string, on: boolean) {
        this.#item(slug)?.classList.toggle("is-hover", on);
        this.#map?.marker(slug)?.classList.toggle("is-hover", on);
    }

    #toggle(slug: string, origin?: HTMLElement) {
        if (this.#selected === slug && isWide()) this.deselect({ focus: false });
        else this.select(slug, origin);
    }

    select(slug: string, origin?: HTMLElement, { focus = true, animate = !reducedMotion() } = {}) {
        const item = this.#item(slug);
        const place = this.#places.get(slug);
        if (!item || !place) return;

        this.#selected = slug;
        this.#returnFocus = origin;
        this.#highlight(slug);
        this.#fillCard(item, place);

        this.#map?.setSelected(slug);
        this.#map?.showPlace(slug, animate);
        this.#announce(`Showing ${place.name}`);
        setPlaceParam(slug);

        if (isWide()) return;
        if (origin?.matches("[data-map-select]")) {
            this.querySelector("[data-map-canvas]")?.scrollIntoView({ behavior: reducedMotion() ? "auto" : "smooth", block: "nearest" });
        }
        if (focus) this.#card?.querySelector<HTMLElement>("h3")?.focus({ preventScroll: true });
    }

    deselect({ focus = true } = {}) {
        if (!this.#selected) return;
        const slug = this.#selected;
        this.#selected = undefined;
        this.#highlight(undefined);
        if (this.#card) this.#card.hidden = true;
        this.#map?.setSelected(undefined);

        this.#announce("Showing all places");
        setPlaceParam(undefined);
        if (focus) {
            const target = this.#returnFocus?.isConnected ? this.#returnFocus : this.querySelector<HTMLElement>(`[data-map-select="${CSS.escape(slug)}"]`);
            target?.focus();
        }
        this.#returnFocus = undefined;
    }

    #fillCard(item: HTMLElement, place: MapPlace) {
        if (!this.#card) return;
        this.#card.querySelector("h3")!.textContent = `${place.number} ${place.name}`;
        this.#card.querySelector(".dc-map-card__type")!.textContent = place.categoryLabel;
        const body = this.#card.querySelector(".dc-map-card__body")!;
        body.replaceChildren(...[...item.querySelectorAll(".dc-map-place__address, .dc-map-place__description, .dc-map-place__walk, .dc-map-place__links")].map((part) => part.cloneNode(true)));
        this.#card.hidden = false;
    }

    #highlight(slug: string | undefined) {
        for (const item of this.#items) {
            const selected = item.dataset.place === slug;
            item.classList.toggle("is-selected", selected);
            item.querySelector("[data-map-select]")?.setAttribute("aria-expanded", String(selected));
            const marker = this.#map?.marker(item.dataset.place ?? "");
            marker?.classList.toggle("is-selected", selected);
            marker?.setAttribute("aria-pressed", String(selected));
        }
        this.#map?.highlight(slug);
        this.querySelector<HTMLAnchorElement>("[data-map-google]")?.replaceWith(googleLink(slug ? this.#places.get(slug) : undefined, this.#home));
        const note = this.querySelector("[data-map-distance-note]");
        if (note) note.textContent = distanceNote(slug ? this.#places.get(slug) : undefined);
    }

    get #home() {
        const places = [...this.#places.values()];
        return places.find((place) => place.category === "main-venue") ?? places[0];
    }

    #announce(message: string) {
        const status = this.querySelector<HTMLElement>("[data-map-status]");
        if (status) status.textContent = message;
    }
}

const WIDE = "(min-width: 1024px)";

function isWide() {
    return window.matchMedia?.(WIDE).matches ?? true;
}

function reducedMotion() {
    return window.matchMedia?.("(prefers-reduced-motion: reduce)").matches ?? false;
}

function placeName(item: HTMLElement) {
    return item.querySelector("[data-place-name]")?.textContent?.trim() ?? "";
}

export function walkingMinutes(from: MapPlace, to: MapPlace) {
    const radians = (degrees: number) => (degrees * Math.PI) / 180;
    const dLat = radians(to.lat - from.lat);
    const dLng = radians(to.lng - from.lng);
    const a = Math.sin(dLat / 2) ** 2 + Math.cos(radians(from.lat)) * Math.cos(radians(to.lat)) * Math.sin(dLng / 2) ** 2;
    const meters = 6371000 * 2 * Math.atan2(Math.sqrt(a), Math.sqrt(1 - a));
    return Math.max(1, Math.round((meters * 1.3) / 80));
}

let cardCount = 0;

function createCard(onClose: () => void) {
    const card = document.createElement("section");
    card.className = "dc-map-card";
    card.hidden = true;
    card.setAttribute("aria-labelledby", "dc-map-card-title-" + ++cardCount);
    card.innerHTML = `<button type="button" class="dc-map-card__close" aria-label="Close details">×</button><h3 id="dc-map-card-title-${cardCount}" tabindex="-1"></h3><p class="dc-map-card__type"></p><div class="dc-map-card__body"></div>`;
    card.querySelector("button")!.addEventListener("click", onClose);
    return card;
}

function googleLink(place: MapPlace | undefined, home: MapPlace | undefined) {
    const target = place ?? home;
    const link = document.createElement("a");
    link.dataset.mapGoogle = "";
    link.target = "_blank";
    link.rel = "noopener noreferrer";
    link.textContent = "Open in Google Maps ↗";
    if (target) {
        link.href = `https://www.google.com/maps/search/?api=1&query=${target.lat},${target.lng}`;
        link.setAttribute("aria-label", `Open ${target.name} in Google Maps (opens in a new tab)`);
    }
    return link;
}

function createFooter(home: MapPlace) {
    const footer = document.createElement("div");
    footer.className = "dc-map-footer";
    const note = document.createElement("p");
    note.dataset.mapDistanceNote = "";
    note.textContent = distanceNote(undefined);
    footer.append(note, googleLink(undefined, home));
    return footer;
}

export function distanceNote(place: MapPlace | undefined) {
    return `Distances are in a straight line from ${place ? place.name : "the middle of the map"}.`;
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
