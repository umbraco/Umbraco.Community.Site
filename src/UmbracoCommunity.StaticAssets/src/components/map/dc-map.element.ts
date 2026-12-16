import { customElement } from "lit/decorators.js";
import type { MapPlace } from "./map-renderer.js";

const elementName = "dc-map";

/** Loads the map renderer once the map is near the screen; the server-rendered list of places works without it. */
@customElement(elementName)
export class DcMapElement extends HTMLElement {
    #observer?: IntersectionObserver;

    connectedCallback() {
        this.#observer = new IntersectionObserver(
            (entries) => {
                if (!entries.some((entry) => entry.isIntersecting)) return;
                this.#observer?.disconnect();
                void this.#load();
            },
            { rootMargin: "200px" },
        );
        this.#observer.observe(this);
    }

    disconnectedCallback() {
        this.#observer?.disconnect();
    }

    async #load() {
        const canvas = this.querySelector<HTMLElement>("[data-map-canvas]");
        const tiles = this.dataset.tiles;
        if (!canvas || !tiles) return;

        const [lng, lat] = (this.dataset.center ?? "").split(",").map(Number);
        const places: MapPlace[] = [...this.querySelectorAll<HTMLElement>("[data-map-place]")].map((item) => ({
            id: item.dataset.mapPlace ?? "",
            name: item.dataset.name ?? item.textContent?.trim() ?? "",
            lng: Number(item.dataset.lng),
            lat: Number(item.dataset.lat),
        }));

        const { renderMap } = await import("./map-renderer.js");
        canvas.hidden = false;
        renderMap(canvas, { tiles, center: [lng, lat], zoom: Number(this.dataset.zoom ?? 14), places });
        this.classList.add("is-ready");
    }
}
