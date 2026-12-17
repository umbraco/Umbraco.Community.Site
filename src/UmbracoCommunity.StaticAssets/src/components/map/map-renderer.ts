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
    onBack: () => void;
}

export interface MapHandle {
    marker(slug: string): HTMLButtonElement | undefined;
    setSelected(slug: string | undefined): void;
    showPlace(slug: string, animate: boolean): void;
    showAll(animate: boolean): void;
    highlight(slug: string | undefined): void;
    destroy(): void;
}

const FIT_PADDING = { top: 72, right: 56, bottom: 40, left: 56 };
const PLACE_ZOOM = 16;
const SELECT_ZOOM = 16.5;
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
    button.setAttribute("aria-label", `${place.number} ${place.name}, ${place.categoryLabel}`);
    button.setAttribute("aria-pressed", "false");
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

const MAX_BUILDING_DISTANCE = 12;

function distanceToSegment(lng: number, lat: number, a: number[], b: number[]): number {
    const k = Math.cos((lat * Math.PI) / 180);
    const [px, py, ax, ay, bx, by] = [lng * k, lat, a[0] * k, a[1], b[0] * k, b[1]];
    const lengthSquared = (bx - ax) ** 2 + (by - ay) ** 2;
    const t = lengthSquared ? Math.max(0, Math.min(1, ((px - ax) * (bx - ax) + (py - ay) * (by - ay)) / lengthSquared)) : 0;
    return Math.hypot(px - (ax + t * (bx - ax)), py - (ay + t * (by - ay))) * 111320;
}

/** The building holding the point, else the nearest one within about 12 m; independent of zoom. */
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

function createBackButton(label: string, onClick: () => void) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "dc-map-back";
    button.hidden = true;
    button.innerHTML = `<svg viewBox="0 0 16 16" width="16" height="16" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><circle cx="8" cy="8" r="4.5"/><path d="M8 1v2.5M8 12.5V15M1 8h2.5M12.5 8H15"/></svg><span></span>`;
    button.querySelector("span")!.textContent = label;
    button.addEventListener("click", onClick);
    return button;
}

export function distanceLabel(meters: number) {
    return meters < 1000 ? `${Math.max(50, Math.round(meters / 50) * 50)} m` : `${(meters / 1000).toFixed(1)} km`;
}

const EDGE_INSET = 30;
const EDGE_CLAMP = 8;
const GROUP_X = 150;
const GROUP_Y = 40;
const ZOOM_AREA = { right: 54, height: 86 };
const ARROW = `<svg viewBox="0 0 14 14" width="14" height="14" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M2 7h9M7 3l4 4-4 4"/></svg>`;

interface EdgePoint {
    place: MapPlace;
    distance: number;
    x: number;
    y: number;
    angle: number;
}

/** Pills on the map edge pointing to places out of view; pills close together are grouped as "Name +N". */
function createEdgeArrows(container: HTMLElement, places: MapPlace[], map: maplibregl.Map, from: () => MapPlace | undefined, onSelect: (slug: string) => void, onFit: (slugs: MapPlace[]) => void) {
    const layer = document.createElement("div");
    layer.className = "dc-map-edges";
    container.append(layer);
    const pills = new Map<string, HTMLButtonElement>();

    const pillFor = (key: string) => {
        let pill = pills.get(key);
        if (!pill) {
            pill = document.createElement("button");
            pill.type = "button";
            pill.className = "dc-map-edge";
            pill.dataset.mapEdge = key;
            layer.append(pill);
            pills.set(key, pill);
        }
        return pill;
    };

    return {
        update() {
            const width = container.clientWidth;
            const height = container.clientHeight;
            const cx = width / 2;
            const cy = height / 2;
            const origin = from();
            const centre = origin ? new maplibregl.LngLat(origin.lng, origin.lat) : map.getCenter();
            const points: EdgePoint[] = [];
            for (const place of places) {
                if (place === origin) continue;
                const point = map.project([place.lng, place.lat]);
                if (point.x >= 0 && point.x <= width && point.y >= 0 && point.y <= height) continue;
                const dx = point.x - cx;
                const dy = point.y - cy;
                const scale = Math.min((cx - EDGE_INSET) / Math.abs(dx || 1), (cy - EDGE_INSET) / Math.abs(dy || 1));
                points.push({ place, distance: centre.distanceTo(new maplibregl.LngLat(place.lng, place.lat)), x: cx + dx * scale, y: cy + dy * scale, angle: Math.atan2(dy, dx) });
            }
            points.sort((a, b) => a.distance - b.distance);
            const groups: EdgePoint[][] = [];
            for (const point of points) {
                const group = groups.find(([first]) => Math.abs(first.x - point.x) < GROUP_X && Math.abs(first.y - point.y) < GROUP_Y);
                if (group) group.push(point);
                else groups.push([point]);
            }

            const used = new Set<string>();
            for (const group of groups) {
                const [first] = group;
                const key = first.place.slug;
                used.add(key);
                const pill = pillFor(key);
                const distance = distanceLabel(first.distance);
                const name = group.length > 1 ? `${first.place.name} +${group.length - 1}` : first.place.name;
                const signature = `${name}|${distance}`;
                if (pill.dataset.signature !== signature) {
                    pill.dataset.signature = signature;
                    pill.innerHTML = `<i class="dc-map-edge__arrow">${ARROW}</i><strong></strong><small></small>`;
                    pill.querySelector("strong")!.textContent = name;
                    pill.querySelector("small")!.textContent = distance;
                    pill.setAttribute(
                        "aria-label",
                        group.length > 1 ? `${group.length} places, nearest ${first.place.name}, ${distance} away. Show them` : `${first.place.name}, ${distance} away. Show it`,
                    );
                }
                pill.onclick = () => (group.length > 1 ? onFit(group.map((point) => point.place)) : onSelect(key));
                pill.querySelector("svg")!.style.transform = `rotate(${first.angle}rad)`;
                const pillWidth = pill.offsetWidth;
                const pillHeight = pill.offsetHeight;
                let left = Math.min(Math.max(first.x - pillWidth / 2, EDGE_CLAMP), width - pillWidth - EDGE_CLAMP);
                const top = Math.min(Math.max(first.y - pillHeight / 2, EDGE_CLAMP), height - pillHeight - EDGE_CLAMP);
                if (left < ZOOM_AREA.right && top + pillHeight > height - ZOOM_AREA.height) left = ZOOM_AREA.right;
                pill.style.left = `${left}px`;
                pill.style.top = `${top}px`;
            }
            for (const [key, pill] of pills) {
                if (used.has(key)) continue;
                pill.remove();
                pills.delete(key);
            }
        },
    };
}

const REVEAL_MARGIN = 70;
const MOVE_DURATION = 380;
const easeInOutCubic = (t: number) => (t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2);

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

        map.addControl(new maplibregl.NavigationControl({ showCompass: false }), "bottom-left");
        map.addControl(new maplibregl.AttributionControl({ compact: true }), "bottom-left");

        const markers = new Map<string, HTMLButtonElement>();
        for (const place of options.places) {
            const element = createMarker(place, options.onMarkerClick);
            markers.set(place.slug, element);
            new maplibregl.Marker({ element, anchor: "center" }).setLngLat([place.lng, place.lat]).addTo(map);
        }
        const bySlug = new Map(options.places.map((place) => [place.slug, place]));

        const labelZoom = () => container.classList.toggle("is-zoomed-out", map.getZoom() < LABEL_MIN_ZOOM);
        const home = options.places.find((place) => place.category === "main-venue") ?? options.places[0];
        let selected: string | undefined;
        let atHome = true;
        const back = createBackButton(`Back to ${home.name}`, options.onBack);
        container.append(back);
        const updateBack = () => (back.hidden = selected === home.slug || (!selected && atHome));
        const leaveHome = () => {
            atHome = false;
            updateBack();
        };
        const move = (target: maplibregl.FitBoundsOptions & maplibregl.EaseToOptions) => ({ ...target, duration: reducedMotion() ? 0 : MOVE_DURATION, easing: easeInOutCubic });
        const arrows = createEdgeArrows(container, options.places, map, () => (selected ? bySlug.get(selected) : undefined), options.onMarkerClick, (group) => {
            const groupBounds = new maplibregl.LngLatBounds();
            group.forEach((place) => groupBounds.extend([place.lng, place.lat]));
            leaveHome();
            map.fitBounds(groupBounds, move({ padding: FIT_PADDING, maxZoom: PLACE_ZOOM }));
        });
        const flip = () => {
            const width = container.clientWidth;
            const height = container.clientHeight;
            markers.forEach((element, slug) => {
                const place = bySlug.get(slug)!;
                const point = map.project([place.lng, place.lat]);
                element.classList.toggle("is-flipped", point.x > width - LABEL_FLIP_MARGIN);
                element.tabIndex = point.x >= 0 && point.x <= width && point.y >= 0 && point.y <= height ? 0 : -1;
            });
        };
        const refresh = () => {
            labelZoom();
            flip();
            arrows.update();
        };
        map.on("move", refresh);
        map.on("resize", refresh);
        map.on("movestart", (event) => {
            if (event.originalEvent) leaveHome();
        });

        map.once("load", () => {
            refresh();
            map.addSource("selected-building", { type: "geojson", data: { type: "FeatureCollection", features: [] } });
            map.addLayer({ id: "selected-building", type: "fill", source: "selected-building", paint: { "fill-color": "#1b2a6b" } }, firstSymbolLayer(map));
            map.off("error", fail);
            resolve({
                marker: (slug) => markers.get(slug),
                setSelected(slug) {
                    selected = slug;
                    container.classList.toggle("has-selection", !!slug);
                    updateBack();
                    arrows.update();
                },
                showPlace(slug, animate) {
                    const place = bySlug.get(slug);
                    if (!place) return;
                    const point = map.project([place.lng, place.lat]);
                    const card = container.querySelector<HTMLElement>(".dc-map-card:not([hidden])");
                    const covered = card && getComputedStyle(card).display !== "none" ? container.clientHeight - card.offsetTop : 0;
                    const visibleHeight = container.clientHeight - covered;
                    const inView =
                        point.x > REVEAL_MARGIN && point.x < container.clientWidth - REVEAL_MARGIN && point.y > REVEAL_MARGIN && point.y < visibleHeight - REVEAL_MARGIN;
                    if (inView && map.getZoom() >= SELECT_ZOOM) return;
                    leaveHome();
                    const zoom = Math.max(map.getZoom(), SELECT_ZOOM);
                    const shift = covered / 2 / 2 ** (zoom - map.getZoom());
                    const center = map.unproject([point.x, point.y + shift]);
                    const target = { center: [center.lng, center.lat] as [number, number], zoom };
                    if (animate) map.easeTo(move(target));
                    else map.jumpTo(target);
                },
                showAll(animate) {
                    map.fitBounds(bounds, { padding: FIT_PADDING, maxZoom: PLACE_ZOOM, ...(animate ? move({}) : { animate: false }) });
                    atHome = true;
                    updateBack();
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
