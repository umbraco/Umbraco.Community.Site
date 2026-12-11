import { LitElement, css, customElement, html, nothing, property, state, svg } from "@umbraco-cms/backoffice/external/lit";

export interface LineSeries {
  label: string;
  /** A CSS colour, e.g. a `--uui-color-*` variable. */
  color: string;
  /** Sorted by x. Every series of one chart shares its x values unless the chart is a step chart. */
  points: Array<{ x: number; y: number }>;
}

export interface AxisTick {
  x: number;
  label: string;
}

const WIDTH = 720;
const HEIGHT = 260;
const MARGIN = { top: 16, right: 96, bottom: 28, left: 44 };

/** A round upper bound for the y axis and the step between its gridlines. */
function niceScale(max: number): { top: number; step: number } {
  if (max <= 0) return { top: 4, step: 1 };
  const rough = max / 4;
  const magnitude = 10 ** Math.floor(Math.log10(rough));
  const step = [1, 2, 2.5, 5, 10].map((m) => m * magnitude).find((s) => s >= rough) ?? rough;
  const whole = Math.max(1, Math.ceil(step));
  return { top: Math.ceil(max / whole) * whole, step: whole };
}

/**
 * A small SVG line chart for the Community stats dashboard: thin lines, a label at the end of each line, and a tooltip
 * with every series' value under the pointer. `step` draws a step line (the value holds until the next point). The
 * chart is an image to assistive technology (`aria-label`); the dashboard's table carries the same data as text.
 */
@customElement("community-stats-line-chart")
export class CommunityStatsLineChartElement extends LitElement {
  @property({ attribute: false }) series: LineSeries[] = [];
  @property({ attribute: false }) ticks: AxisTick[] = [];
  /** Shown at the top of the tooltip for the hovered x. */
  @property({ attribute: false }) formatX: (x: number) => string = (x) => String(x);
  /** The x range; defaults to the range of the points. */
  @property({ attribute: false }) domain?: [number, number];
  @property({ type: Boolean }) step = false;
  @property() label = "";

  @state() private hoverX?: number;

  #domain(): [number, number] {
    if (this.domain) return this.domain;
    const xs = this.series.flatMap((s) => s.points.map((p) => p.x));
    return xs.length ? [Math.min(...xs), Math.max(...xs)] : [0, 1];
  }

  #scales() {
    const [x0, x1] = this.#domain();
    const max = Math.max(0, ...this.series.flatMap((s) => s.points.map((p) => p.y)));
    const { top, step } = niceScale(max);
    const plotWidth = WIDTH - MARGIN.left - MARGIN.right;
    const plotHeight = HEIGHT - MARGIN.top - MARGIN.bottom;
    const x = (value: number) => MARGIN.left + (x1 === x0 ? plotWidth / 2 : ((value - x0) / (x1 - x0)) * plotWidth);
    const y = (value: number) => MARGIN.top + plotHeight - (value / top) * plotHeight;
    const invertX = (px: number) => x0 + ((px - MARGIN.left) / plotWidth) * (x1 - x0);
    return { x, y, invertX, top, step, x0, x1 };
  }

  /** The value of a series at x: the last point at or before it (a step), else for a line the nearest point. */
  #valueAt(series: LineSeries, x: number): { x: number; y: number } | undefined {
    const before = series.points.filter((p) => p.x <= x);
    if (this.step) return before.at(-1) ?? { x, y: 0 };
    let nearest = series.points[0];
    for (const p of series.points) if (Math.abs(p.x - x) < Math.abs(nearest.x - x)) nearest = p;
    return nearest;
  }

  #path(series: LineSeries, x: (v: number) => number, y: (v: number) => number, domainEnd: number): string {
    if (series.points.length === 0) return "";
    if (!this.step) {
      return series.points.map((p, i) => `${i ? "L" : "M"}${x(p.x).toFixed(1)},${y(p.y).toFixed(1)}`).join("");
    }
    // A step line from zero: up at each point, held until the next one, then to the end of the range.
    let d = `M${x(this.#domain()[0]).toFixed(1)},${y(0).toFixed(1)}`;
    let previous = 0;
    for (const p of series.points) {
      d += `H${x(p.x).toFixed(1)}`;
      if (p.y !== previous) d += `V${y(p.y).toFixed(1)}`;
      previous = p.y;
    }
    return `${d}H${x(domainEnd).toFixed(1)}`;
  }

  #onPointerMove(event: PointerEvent, invertX: (px: number) => number, x0: number, x1: number) {
    const svgElement = event.currentTarget as SVGSVGElement;
    const box = svgElement.getBoundingClientRect();
    const px = ((event.clientX - box.left) / box.width) * WIDTH;
    const value = Math.min(x1, Math.max(x0, invertX(px)));
    if (this.step) {
      this.hoverX = value;
      return;
    }
    // Snap to the nearest point of the first series.
    const points = this.series[0]?.points ?? [];
    let nearest = points[0]?.x;
    for (const p of points) if (nearest === undefined || Math.abs(p.x - value) < Math.abs(nearest - value)) nearest = p.x;
    this.hoverX = nearest;
  }

  render() {
    const { x, y, invertX, top, step, x0, x1 } = this.#scales();
    const gridValues: number[] = [];
    for (let v = 0; v <= top; v += step) gridValues.push(v);
    const hover = this.hoverX;

    // End labels, nudged apart when two lines end close together.
    const ends = this.series
      .map((s) => ({ s, value: s.points.at(-1)?.y ?? 0 }))
      .map((e) => ({ ...e, py: y(e.value) }))
      .sort((a, b) => a.py - b.py);
    for (let i = 1; i < ends.length; i++) {
      if (ends[i].py - ends[i - 1].py < 14) ends[i].py = ends[i - 1].py + 14;
    }

    return html`
      <figure>
        <div class="chart">
          <svg
            viewBox="0 0 ${WIDTH} ${HEIGHT}"
            role="img"
            aria-label=${this.label}
            @pointermove=${(e: PointerEvent) => this.#onPointerMove(e, invertX, x0, x1)}
            @pointerleave=${() => (this.hoverX = undefined)}
          >
            ${gridValues.map(
              (v) => svg`
                <line class="grid" x1=${MARGIN.left} x2=${WIDTH - MARGIN.right} y1=${y(v)} y2=${y(v)}></line>
                <text class="axis" x=${MARGIN.left - 8} y=${y(v)} text-anchor="end" dominant-baseline="middle">${v.toLocaleString("en-GB")}</text>`,
            )}
            ${this.ticks.map(
              (t) => svg`<text class="axis" x=${x(t.x)} y=${HEIGHT - 8} text-anchor="middle">${t.label}</text>`,
            )}
            ${this.series.map(
              (s) => svg`<path class="line" d=${this.#path(s, x, y, x1)} style="stroke: ${s.color}"></path>`,
            )}
            ${ends.map(
              (e) => svg`<text class="end" x=${WIDTH - MARGIN.right + 8} y=${e.py} dominant-baseline="middle" style="fill: ${e.s.color}">
                ${e.value.toLocaleString("en-GB")} ${e.s.label.toLowerCase()}</text>`,
            )}
            ${hover === undefined
              ? nothing
              : svg`
                <line class="rule" x1=${x(hover)} x2=${x(hover)} y1=${MARGIN.top} y2=${HEIGHT - MARGIN.bottom}></line>
                ${this.series.map((s) => {
                  const p = this.#valueAt(s, hover);
                  return p ? svg`<circle cx=${x(this.step ? hover : p.x)} cy=${y(p.y)} r="4" style="fill: ${s.color}"></circle>` : nothing;
                })}`}
          </svg>
          ${hover === undefined ? nothing : this.#renderTooltip(hover, x(hover))}
        </div>
        ${this.series.length > 1
          ? html`<figcaption class="legend">
              ${this.series.map((s) => html`<span><i style="background: ${s.color}"></i>${s.label}</span>`)}
            </figcaption>`
          : nothing}
      </figure>
    `;
  }

  #renderTooltip(hover: number, px: number) {
    const left = (px / WIDTH) * 100;
    return html`<div class="tooltip ${left > 60 ? "left" : ""}" style="left: ${left}%" aria-hidden="true">
      <strong>${this.formatX(hover)}</strong>
      ${this.series.map((s) => {
        const p = this.#valueAt(s, hover);
        return html`<div><i style="background: ${s.color}"></i>${s.label}: ${(p?.y ?? 0).toLocaleString("en-GB")}</div>`;
      })}
    </div>`;
  }

  static styles = css`
    :host {
      display: block;
    }
    figure {
      margin: 0;
    }
    .chart {
      position: relative;
    }
    svg {
      display: block;
      width: 100%;
      height: auto;
      overflow: visible;
      font-family: inherit;
    }
    .grid {
      stroke: var(--uui-color-divider, #e9e9eb);
      stroke-width: 1;
    }
    .axis {
      fill: var(--uui-color-text-alt, #515054);
      font-size: 11px;
    }
    .line {
      fill: none;
      stroke-width: 2;
      stroke-linejoin: round;
      stroke-linecap: round;
    }
    .end {
      font-size: 12px;
      font-weight: 700;
    }
    .rule {
      stroke: var(--uui-color-border-emphasis, #a1a1a1);
      stroke-width: 1;
      stroke-dasharray: 3 3;
    }
    circle {
      stroke: var(--uui-color-surface, #fff);
      stroke-width: 2;
    }
    .tooltip {
      position: absolute;
      top: 0;
      transform: translateX(12px);
      pointer-events: none;
      background: var(--uui-color-surface, #fff);
      border: 1px solid var(--uui-color-border, #d8d7d9);
      border-radius: var(--uui-border-radius, 3px);
      box-shadow: var(--uui-shadow-depth-1, 0 1px 3px rgba(0, 0, 0, 0.12));
      padding: var(--uui-size-space-2, 6px) var(--uui-size-space-3, 9px);
      font-size: var(--uui-type-small-size, 12px);
      white-space: nowrap;
    }
    .tooltip.left {
      transform: translateX(calc(-100% - 12px));
    }
    .tooltip i,
    .legend i {
      display: inline-block;
      width: 10px;
      height: 2px;
      margin-right: 6px;
      vertical-align: middle;
    }
    .legend {
      display: flex;
      gap: var(--uui-size-space-5, 18px);
      margin-top: var(--uui-size-space-2, 6px);
      font-size: var(--uui-type-small-size, 12px);
      color: var(--uui-color-text-alt, #515054);
    }
  `;
}

declare global {
  interface HTMLElementTagNameMap {
    "community-stats-line-chart": CommunityStatsLineChartElement;
  }
}
