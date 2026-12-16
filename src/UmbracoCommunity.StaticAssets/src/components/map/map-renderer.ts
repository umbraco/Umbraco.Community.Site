import * as maplibregl from "maplibre-gl";
import "maplibre-gl/dist/maplibre-gl.css";
import workerUrl from "maplibre-gl/dist/maplibre-gl-worker.mjs?worker&url";
import { Protocol } from "pmtiles";
import { layers, namedFlavor } from "@protomaps/basemaps";

export interface MapPlace {
    id: string;
    name: string;
    lng: number;
    lat: number;
}

export interface MapRenderOptions {
    tiles: string;
    center: [number, number];
    zoom: number;
    places: MapPlace[];
}

let protocolAdded = false;

function setUp() {
    if (protocolAdded) return;
    maplibregl.setWorkerUrl(new URL(workerUrl, import.meta.url).href);
    maplibregl.addProtocol("pmtiles", new Protocol().tile);
    protocolAdded = true;
}

export function renderMap(container: HTMLElement, options: MapRenderOptions) {
    setUp();
    const origin = window.location.origin;

    const map = new maplibregl.Map({
        container,
        center: options.center,
        zoom: options.zoom,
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

    map.addControl(new maplibregl.AttributionControl({ compact: true }));
    map.addControl(new maplibregl.NavigationControl({ showCompass: false }));

    for (const place of options.places) {
        const marker = document.createElement("button");
        marker.type = "button";
        marker.className = "dc-map__marker";
        marker.setAttribute("aria-label", place.name);
        marker.dataset.mapMarker = place.id;
        new maplibregl.Marker({ element: marker }).setLngLat([place.lng, place.lat]).addTo(map);
    }

    return map;
}
