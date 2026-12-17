import * as maplibregl from "maplibre-gl";
import "maplibre-gl/dist/maplibre-gl.css";
import workerUrl from "maplibre-gl/dist/maplibre-gl-worker.mjs?worker&url";
import { Protocol } from "pmtiles";
import { layers, namedFlavor } from "@protomaps/basemaps";

export interface MapPlace {
    slug: string;
    name: string;
    number: string;
    category: string;
    lng: number;
    lat: number;
}

export interface MapRenderOptions {
    tiles: string;
    places: MapPlace[];
    onMarkerClick: (slug: string) => void;
}

export interface MapHandle {
    marker(slug: string): HTMLButtonElement | undefined;
    showPlace(slug: string, animate: boolean): void;
    showAll(animate: boolean): void;
    destroy(): void;
}

const FIT_PADDING = { top: 72, right: 56, bottom: 40, left: 56 };
const PLACE_ZOOM = 16;
let setUpDone = false;

function setUp() {
    if (setUpDone) return;
    maplibregl.setWorkerUrl(new URL(workerUrl, import.meta.url).href);
    maplibregl.addProtocol("pmtiles", new Protocol().tile);
    setUpDone = true;
}

function createMarker(place: MapPlace, onClick: (slug: string) => void) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "dc-map-marker";
    button.dataset.mapMarker = place.slug;
    button.dataset.category = place.category;
    button.setAttribute("aria-label", place.name);
    button.innerHTML = `<span class="dc-map-marker__number" aria-hidden="true"></span>`;
    button.firstElementChild!.textContent = place.number;
    button.addEventListener("click", (event) => {
        event.stopPropagation();
        onClick(place.slug);
    });
    return button;
}

/** Resolves once the map has loaded; rejects when WebGL or the tiles fail, so the caller can keep the list. */
export function renderMap(container: HTMLElement, options: MapRenderOptions): Promise<MapHandle> {
    setUp();
    const origin = window.location.origin;
    const bounds = new maplibregl.LngLatBounds();
    options.places.forEach((place) => bounds.extend([place.lng, place.lat]));

    return new Promise((resolve, reject) => {
        let map: maplibregl.Map;
        try {
            map = new maplibregl.Map({
                container,
                bounds,
                fitBoundsOptions: { padding: FIT_PADDING, maxZoom: PLACE_ZOOM },
                maxZoom: 18,
                cooperativeGestures: true,
                attributionControl: false,
                style: {
                    version: 8,
                    glyphs: `${origin}/map/fonts/{fontstack}/{range}.pbf`,
                    sprite: `${origin}/map/sprites/light`,
                    sources: {
                        protomaps: {
                            type: "vector",
                            url: `pmtiles://${new URL(options.tiles, origin).href}`,
                            attribution: '<a href="https://www.openstreetmap.org/copyright">© OpenStreetMap</a>',
                        },
                    },
                    layers: layers("protomaps", namedFlavor("light"), { lang: "en" }),
                },
            });
        } catch (error) {
            reject(error);
            return;
        }

        const fail = (event: maplibregl.ErrorEvent) => {
            map.remove();
            reject(event.error);
        };
        map.once("error", fail);

        map.addControl(new maplibregl.AttributionControl({ compact: true }));
        map.addControl(new maplibregl.NavigationControl({ showCompass: false }));

        const markers = new Map<string, HTMLButtonElement>();
        for (const place of options.places) {
            const element = createMarker(place, options.onMarkerClick);
            markers.set(place.slug, element);
            new maplibregl.Marker({ element, anchor: "bottom" }).setLngLat([place.lng, place.lat]).addTo(map);
        }
        const bySlug = new Map(options.places.map((place) => [place.slug, place]));

        map.once("load", () => {
            map.off("error", fail);
            resolve({
                marker: (slug) => markers.get(slug),
                showPlace(slug, animate) {
                    const place = bySlug.get(slug);
                    if (!place) return;
                    const target = { center: [place.lng, place.lat] as [number, number], zoom: Math.max(map.getZoom(), PLACE_ZOOM - 1) };
                    if (animate) map.flyTo(target);
                    else map.jumpTo(target);
                },
                showAll(animate) {
                    map.fitBounds(bounds, { padding: FIT_PADDING, maxZoom: PLACE_ZOOM, animate });
                },
                destroy: () => map.remove(),
            });
        });
    });
}
