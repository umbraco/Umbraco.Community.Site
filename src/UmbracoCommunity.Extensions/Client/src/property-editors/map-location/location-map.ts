import * as maplibregl from "maplibre-gl";
import workerUrl from "maplibre-gl/dist/maplibre-gl-worker.mjs?worker&url";
import { PMTiles, Protocol } from "pmtiles";
import { layers, namedFlavor } from "@protomaps/basemaps";
import type { MapLocation } from "./parse-location.js";

export { default as mapStyles } from "maplibre-gl/dist/maplibre-gl.css?inline";

export const TILES_PATH = "/map/copenhagen.pmtiles";

export interface MapArea {
  center: MapLocation;
  zoom: number;
  bounds: [west: number, south: number, east: number, north: number];
}

const protocol = new Protocol();
let setUpDone = false;

function setUp() {
  if (setUpDone) return;
  maplibregl.setWorkerUrl(new URL(workerUrl, import.meta.url).href);
  maplibregl.addProtocol("pmtiles", protocol.tile);
  setUpDone = true;
}

function tilesUrl() {
  return new URL(TILES_PATH, window.location.origin).href;
}

export async function loadMapArea(): Promise<MapArea> {
  setUp();
  const tiles = new PMTiles(tilesUrl());
  protocol.add(tiles);
  const header = await tiles.getHeader();
  return {
    center: { lat: header.centerLat, lng: header.centerLon },
    zoom: header.centerZoom,
    bounds: [header.minLon, header.minLat, header.maxLon, header.maxLat],
  };
}

export function isInArea({ lat, lng }: MapLocation, { bounds: [west, south, east, north] }: MapArea) {
  return lng >= west && lng <= east && lat >= south && lat <= north;
}

export interface LocationMapOptions {
  area: MapArea;
  location?: MapLocation;
  readonly: boolean;
  onPick: (location: MapLocation) => void;
}

export class LocationMap {
  #map: maplibregl.Map;
  #marker: maplibregl.Marker;
  #readonly: boolean;

  constructor(container: HTMLElement, { area, location, readonly, onPick }: LocationMapOptions) {
    setUp();
    const origin = window.location.origin;
    const start = location ?? area.center;
    this.#readonly = readonly;

    this.#map = new maplibregl.Map({
      container,
      center: [start.lng, start.lat],
      zoom: location ? Math.max(area.zoom, 15) : area.zoom,
      maxZoom: 18,
      maxBounds: [
        [area.bounds[0] - 0.05, area.bounds[1] - 0.05],
        [area.bounds[2] + 0.05, area.bounds[3] + 0.05],
      ],
      attributionControl: false,
      style: {
        version: 8,
        glyphs: `${origin}/map/fonts/{fontstack}/{range}.pbf`,
        sprite: `${origin}/map/sprites/light`,
        sources: {
          protomaps: {
            type: "vector",
            url: `pmtiles://${tilesUrl()}`,
            attribution: '<a href="https://www.openstreetmap.org/copyright">© OpenStreetMap</a>',
          },
        },
        layers: layers("protomaps", namedFlavor("light"), { lang: "en" }),
      },
    });

    this.#map.addControl(new maplibregl.AttributionControl({ compact: true }));
    this.#map.addControl(new maplibregl.NavigationControl({ showCompass: false }));

    this.#marker = new maplibregl.Marker({ color: "#3544b1", draggable: !readonly });
    this.#marker.on("dragend", () => {
      const { lat, lng } = this.#marker.getLngLat();
      onPick({ lat, lng });
    });
    if (location) this.#marker.setLngLat([location.lng, location.lat]).addTo(this.#map);

    this.#map.on("click", (event) => {
      if (this.#readonly) return;
      onPick({ lat: event.lngLat.lat, lng: event.lngLat.lng });
    });
  }

  setReadonly(readonly: boolean) {
    this.#readonly = readonly;
    this.#marker.setDraggable(!readonly);
  }

  setLocation(location: MapLocation | undefined, pan: boolean) {
    if (!location) {
      this.#marker.remove();
      return;
    }
    this.#marker.setLngLat([location.lng, location.lat]).addTo(this.#map);
    if (pan) this.#map.easeTo({ center: [location.lng, location.lat], zoom: Math.max(this.#map.getZoom(), 15) });
  }

  resize() {
    this.#map.resize();
  }

  destroy() {
    this.#map.remove();
  }
}
