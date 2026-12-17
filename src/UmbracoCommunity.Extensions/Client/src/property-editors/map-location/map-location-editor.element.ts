import {
  LitElement,
  css,
  html,
  nothing,
  customElement,
  property,
  query,
  state,
  unsafeCSS,
} from "@umbraco-cms/backoffice/external/lit";
import { UmbElementMixin } from "@umbraco-cms/backoffice/element-api";
import { UmbChangeEvent } from "@umbraco-cms/backoffice/event";
import type { UmbPropertyEditorUiElement } from "@umbraco-cms/backoffice/property-editor";
import { isInRange, parseLocation, roundLocation, type MapLocation, type ParseResult } from "./parse-location.js";
import { LocationMap, isInArea, loadMapArea, mapStyles, type MapArea } from "./location-map.js";

const MESSAGES: Record<Exclude<ParseResult, { ok: true }>["reason"], string> = {
  empty: "",
  "short-link":
    "Short links (maps.app.goo.gl) can't be read here. Open the link, then copy the full address from the browser's address bar.",
  "out-of-range": "Those coordinates aren't on Earth. Latitude goes from -90 to 90 and longitude from -180 to 180.",
  unrecognised: "That isn't a Google Maps link or coordinates. Paste a link with a pin in it, or coordinates like 55.3959, 10.3883.",
};

const format = ({ lat, lng }: MapLocation) => `${lat}, ${lng}`;

/** Paste a Google Maps link or coordinates, or click the map, to pick a point. Stored as { lat, lng }. */
@customElement("map-location-editor")
export class MapLocationEditorElement extends UmbElementMixin(LitElement) implements UmbPropertyEditorUiElement {
  @property({ type: Object })
  value?: Partial<MapLocation>;

  @property({ type: Boolean, reflect: true })
  readonly = false;

  @state() private _text = "";
  @state() private _error?: string;
  @state() private _area?: MapArea;
  @state() private _mapError = false;

  @query("#map") private _container?: HTMLElement;

  #map?: LocationMap;
  #resizeObserver = new ResizeObserver(() => this.#map?.resize());

  get #location(): MapLocation | undefined {
    const { lat, lng } = this.value ?? {};
    return typeof lat === "number" && typeof lng === "number" && isInRange({ lat, lng }) ? { lat, lng } : undefined;
  }

  override async firstUpdated() {
    const location = this.#location;
    this._text = location ? format(location) : "";
    try {
      this._area = await loadMapArea();
      await this.updateComplete;
      if (!this._container) return;
      this.#map = new LocationMap(this._container, {
        area: this._area,
        location,
        readonly: this.readonly,
        onPick: (picked) => this.#pick(picked, false),
      });
      this.#resizeObserver.observe(this._container);
    } catch {
      this._mapError = true;
    }
  }

  override updated(changed: Map<PropertyKey, unknown>) {
    if (changed.has("readonly")) this.#map?.setReadonly(this.readonly);
  }

  override disconnectedCallback() {
    super.disconnectedCallback();
    this.#resizeObserver.disconnect();
    this.#map?.destroy();
    this.#map = undefined;
  }

  #setValue(next: MapLocation | undefined) {
    this.value = next;
    this.dispatchEvent(new UmbChangeEvent());
  }

  #pick(location: MapLocation, pan: boolean) {
    const rounded = roundLocation(location);
    this._text = format(rounded);
    this._error = undefined;
    this.#map?.setLocation(rounded, pan);
    this.#setValue(rounded);
  }

  #onInput(event: Event) {
    this._text = (event.target as HTMLInputElement).value;
  }

  #onChange(event: Event) {
    this.#commit((event.target as HTMLInputElement).value);
  }

  #commit(text: string) {
    this._text = text;
    const result = parseLocation(text);
    if (result.ok) {
      this.#pick(result.location, true);
    } else if (result.reason === "empty") {
      this.#clear();
    } else {
      this._error = MESSAGES[result.reason];
    }
  }

  #onPaste(event: ClipboardEvent) {
    const pasted = event.clipboardData?.getData("text")?.trim();
    if (!pasted) return;
    event.preventDefault();
    this.#commit(pasted);
  }

  #clear() {
    this._text = "";
    this._error = undefined;
    this.#map?.setLocation(undefined, false);
    this.#setValue(undefined);
  }

  override render() {
    const location = this.#location;
    const outside = location && this._area && !isInArea(location, this._area);
    return html`
      <uui-input
        label="Google Maps link or coordinates"
        placeholder="Paste a Google Maps link, or coordinates like 55.3959, 10.3883"
        .value=${this._text}
        ?readonly=${this.readonly}
        @input=${this.#onInput}
        @change=${this.#onChange}
        @paste=${this.#onPaste}
      >
        ${location && !this.readonly
          ? html`<uui-button slot="append" compact label="Clear" @click=${this.#clear}></uui-button>`
          : nothing}
      </uui-input>
      ${this._error ? html`<p class="error" role="alert">${this._error}</p>` : nothing}
      ${outside ? html`<p class="warning" role="status">This point is outside the map area, so it won't show on the map.</p>` : nothing}
      ${this._mapError
        ? html`<p class="hint">The map couldn't load. You can still paste a link or coordinates.</p>`
        : html`<div id="map" class="map"></div>`}
      ${this.readonly
        ? nothing
        : html`<p class="hint">Click the map to place the pin, or drag the pin to move it.</p>`}
      ${location
        ? html`<a class="hint" href=${`https://www.google.com/maps/search/?api=1&query=${location.lat},${location.lng}`} target="_blank" rel="noopener noreferrer">Check on Google Maps</a>`
        : nothing}
    `;
  }

  static override styles = [
    unsafeCSS(mapStyles),
    css`
      :host {
        display: grid;
        gap: var(--uui-size-space-3);
      }

      uui-input {
        width: 100%;
      }

      .map {
        height: 320px;
        border: 1px solid var(--uui-color-border);
        border-radius: var(--uui-border-radius);
        overflow: hidden;
      }

      :host([readonly]) .map {
        opacity: 0.85;
      }

      .hint {
        margin: 0;
        color: var(--uui-color-text-alt);
        font-size: var(--uui-type-small-size);
      }

      .error {
        margin: 0;
        color: var(--uui-color-danger-standalone);
      }

      .warning {
        margin: 0;
        color: var(--uui-color-warning-standalone);
      }
    `,
  ];
}

export default MapLocationEditorElement;

declare global {
  interface HTMLElementTagNameMap {
    "map-location-editor": MapLocationEditorElement;
  }
}
