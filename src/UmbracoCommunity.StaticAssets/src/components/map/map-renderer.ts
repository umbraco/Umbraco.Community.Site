import * as maplibregl from "maplibre-gl";
import "maplibre-gl/dist/maplibre-gl.css";
import workerUrl from "maplibre-gl/dist/maplibre-gl-worker.mjs?worker&url";
import { Protocol } from "pmtiles";
import { layers, namedFlavor, type Flavor } from "@protomaps/basemaps";

export interface MapPlace {
    slug: string;
    name: string;
    number: string;
    category: string;
    categoryLabel: string;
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
    highlight(slug: string | undefined): void;
    destroy(): void;
}

const FIT_PADDING = { top: 72, right: 56, bottom: 40, left: 56 };
const PLACE_ZOOM = 16;
let setUpDone = false;

const FLAVOR: Flavor = {
    ...namedFlavor("light"),
    background: "#fdeee9",
    earth: "#fdeee9",
    water: "#dfe4f6",
    park_a: "#f9dcd6",
    park_b: "#f9dcd6",
    wood_a: "#f9dcd6",
    wood_b: "#f9dcd6",
    buildings: "#f7cbc4",
    major: "#ffffff",
    highway: "#ffffff",
    highway_casing_early: "#f3c3bd",
    highway_casing_late: "#f3c3bd",
    railway: "#f4b9b1",
    roads_label_minor: "#c2665b",
    roads_label_major: "#c2665b",
    subplace_label: "#2b3a9a",
    city_label: "#2b3a9a",
    ocean_label: "#7f8bc4",
};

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
    button.innerHTML = `<span class="dc-map-marker__number" aria-hidden="true"></span><span class="dc-map-marker__label" aria-hidden="true"><strong></strong><small></small></span>`;
    button.querySelector(".dc-map-marker__number")!.textContent = place.number;
    button.querySelector(".dc-map-marker__label strong")!.textContent = place.name;
    button.querySelector(".dc-map-marker__label small")!.textContent = place.categoryLabel;
    button.addEventListener("click", (event) => {
        event.stopPropagation();
        onClick(place.slug);
    });
    return button;
}

const LABEL_MIN_ZOOM = 13.5;
const LABEL_FLIP_MARGIN = 190;
const reducedMotion = () => window.matchMedia("(prefers-reduced-motion: reduce)").matches;

function firstSymbolLayer(map: maplibregl.Map) {
    return map.getStyle().layers.find((layer) => layer.type === "symbol")?.id;
}

type Ring = number[][];

function insideRing(lng: number, lat: number, ring: Ring): boolean {
    let inside = false;
    for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
        const [xi, yi] = ring[i];
        const [xj, yj] = ring[j];
        if (yi > lat !== yj > lat && lng < ((xj - xi) * (lat - yi)) / (yj - yi) + xi) inside = !inside;
    }
    return inside;
}

function polygonsOf(geometry: GeoJSON.Geometry): Ring[][] {
    if (geometry.type === "Polygon") return [geometry.coordinates];
    if (geometry.type === "MultiPolygon") return geometry.coordinates;
    return [];
}

const MAX_BUILDING_DISTANCE = 30;

function distanceToSegment(lng: number, lat: number, a: number[], b: number[]): number {
    const k = Math.cos((lat * Math.PI) / 180);
    const [px, py, ax, ay, bx, by] = [lng * k, lat, a[0] * k, a[1], b[0] * k, b[1]];
    const lengthSquared = (bx - ax) ** 2 + (by - ay) ** 2;
    const t = lengthSquared ? Math.max(0, Math.min(1, ((px - ax) * (bx - ax) + (py - ay) * (by - ay)) / lengthSquared)) : 0;
    return Math.hypot(px - (ax + t * (bx - ax)), py - (ay + t * (by - ay))) * 111320;
}

/** The building holding the point, else the nearest one within about 30 m; independent of zoom. */
function buildingAt(map: maplibregl.Map, lng: number, lat: number): GeoJSON.Geometry | undefined {
    const layer = map.getLayer("buildings") as { source: string; sourceLayer?: string } | undefined;
    if (!layer) return undefined;
    const features = map.querySourceFeatures(layer.source, { sourceLayer: layer.sourceLayer });
    let nearest: { geometry: GeoJSON.Geometry; distance: number } | undefined;
    for (const feature of features) {
        for (const polygon of polygonsOf(feature.geometry)) {
            if (insideRing(lng, lat, polygon[0]) && !polygon.slice(1).some((hole) => insideRing(lng, lat, hole))) return feature.geometry;
            const ring = polygon[0];
            for (let i = 1; i < ring.length; i++) {
                const distance = distanceToSegment(lng, lat, ring[i - 1], ring[i]);
                if (distance < MAX_BUILDING_DISTANCE && (!nearest || distance < nearest.distance)) nearest = { geometry: feature.geometry, distance };
            }
        }
    }
    return nearest?.geometry;
}

class ResetControl implements maplibregl.IControl {
    #element = document.createElement("div");
    constructor(onClick: () => void) {
        this.#element.className = "maplibregl-ctrl dc-map-reset";
        const button = document.createElement("button");
        button.type = "button";
        button.textContent = "Show all places";
        button.addEventListener("click", onClick);
        this.#element.append(button);
    }
    onAdd() {
        return this.#element;
    }
    onRemove() {
        this.#element.remove();
    }
}

function distanceLabel(meters: number) {
    return meters < 1000 ? `${Math.round(meters / 10) * 10} m` : `${(meters / 1000).toFixed(1)} km`;
}

/** Small pills on the map edge pointing to places that are out of view. */
function createEdgeArrows(container: HTMLElement, options: MapRenderOptions, bySlug: Map<string, MapPlace>, map: maplibregl.Map) {
    const layer = document.createElement("div");
    layer.className = "dc-map-edges";
    container.append(layer);
    const pills = new Map<string, HTMLButtonElement>();
    for (const place of options.places) {
        const pill = document.createElement("button");
        pill.type = "button";
        pill.className = "dc-map-edge";
        pill.tabIndex = -1;
        pill.setAttribute("aria-hidden", "true");
        pill.hidden = true;
        pill.addEventListener("click", () => options.onMarkerClick(place.slug));
        layer.append(pill);
        pills.set(place.slug, pill);
    }
    return {
        update() {
            const width = container.clientWidth;
            const height = container.clientHeight;
            const centre = map.getCenter();
            const cx = width / 2;
            const cy = height / 2;
            for (const [slug, pill] of pills) {
                const place = bySlug.get(slug)!;
                const point = map.project([place.lng, place.lat]);
                const inside = point.x > 0 && point.x < width && point.y > 0 && point.y < height;
                pill.hidden = inside;
                if (inside) continue;
                const dx = point.x - cx;
                const dy = point.y - cy;
                const angle = (Math.atan2(dy, dx) * 180) / Math.PI;
                pill.style.setProperty("--edge-angle", `${angle}deg`);
                pill.textContent = "";
                const arrow = document.createElement("span");
                arrow.className = "dc-map-edge__arrow";
                arrow.textContent = "➤";
                const name = document.createElement("span");
                name.className = "dc-map-edge__name";
                name.textContent = place.name;
                pill.append(name, ` · ${distanceLabel(centre.distanceTo(new maplibregl.LngLat(place.lng, place.lat)))} `, arrow);
                const halfWidth = pill.offsetWidth / 2;
                const halfHeight = pill.offsetHeight / 2;
                const fit = (sideInset: number) => Math.min((cx - halfWidth - sideInset) / Math.abs(dx || 1), (cy - halfHeight - 10) / Math.abs(dy || 1));
                let scale = fit(10);
                const nearControls = cx + dx * scale + halfWidth > cx * 2 - 52 && cy + dy * scale - halfHeight < 84;
                if (nearControls) scale = fit(52);
                pill.style.left = `${cx + dx * scale}px`;
                pill.style.top = `${cy + dy * scale}px`;
            }
        },
    };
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
                    layers: layers("protomaps", FLAVOR, { lang: "en" }).filter((layer) => !layer.id.startsWith("pois")),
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
            new maplibregl.Marker({ element, anchor: "center" }).setLngLat([place.lng, place.lat]).addTo(map);
        }
        const bySlug = new Map(options.places.map((place) => [place.slug, place]));

        const labelZoom = () => container.classList.toggle("is-zoomed-out", map.getZoom() < LABEL_MIN_ZOOM);
        const arrows = createEdgeArrows(container, options, bySlug, map);
        const flip = () => {
            const width = container.clientWidth;
            markers.forEach((element, slug) => {
                const place = bySlug.get(slug)!;
                element.classList.toggle("is-flipped", map.project([place.lng, place.lat]).x > width - LABEL_FLIP_MARGIN);
            });
        };
        const refresh = () => {
            labelZoom();
            flip();
            arrows.update();
        };
        map.on("move", refresh);
        map.addControl(new ResetControl(() => map.fitBounds(bounds, { padding: FIT_PADDING, maxZoom: PLACE_ZOOM, animate: !reducedMotion() })), "top-left");

        map.once("load", () => {
            refresh();
            map.addSource("selected-building", { type: "geojson", data: { type: "FeatureCollection", features: [] } });
            map.addLayer({ id: "selected-building", type: "fill", source: "selected-building", paint: { "fill-color": "#1b2a6b" } }, firstSymbolLayer(map));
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
                highlight(slug) {
                    const place = slug ? bySlug.get(slug) : undefined;
                    const source = map.getSource("selected-building") as maplibregl.GeoJSONSource | undefined;
                    if (!source) return;
                    const empty = { type: "FeatureCollection" as const, features: [] };
                    if (!place) return source.setData(empty);
                    const apply = () => {
                        const found = buildingAt(map, place.lng, place.lat);
                        source.setData(found ? { type: "FeatureCollection", features: [{ type: "Feature", properties: {}, geometry: found }] } : empty);
                    };
                    source.setData(empty);
                    map.once("idle", apply);
                },
                destroy: () => map.remove(),
            });
        });
    });
}
