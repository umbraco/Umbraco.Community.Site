import { LitElement, css, customElement, html, nothing, property, state, svg } from "@umbraco-cms/backoffice/external/lit";

export interface Bar {
  label: string;
  value: number;
  /** Shown at the end of the bar; defaults to the value. */
  valueText?: string;
  /** Draws the bar in a muted colour. */
  muted?: boolean;
}

const WIDTH = 720;
const ROW = 34;
const BAR = 20;
const LABEL_WIDTH = 130;
const VALUE_SPACE = 90;

/**
 * Horizontal bars with the label on the left and the count at the end of each bar (4px rounded ends), and a tooltip on
 * hover. An image to assistive technology (`aria-label`); the counts are also in the dashboard's text.
 */
@customElement("community-stats-bar-chart")
export class CommunityStatsBarChartElement extends LitElement {
  @property({ attribute: false }) bars: Bar[] = [];
  @property() label = "";

  @state() private hovered?: number;

  render() {
    const height = this.bars.length * ROW;
    const max = Math.max(1, ...this.bars.map((b) => b.value));
    const plot = WIDTH - LABEL_WIDTH - VALUE_SPACE;
    const hovered = this.hovered === undefined ? undefined : this.bars[this.hovered];

    return html`
      <div class="chart">
        <svg viewBox="0 0 ${WIDTH} ${height}" role="img" aria-label=${this.label} @pointerleave=${() => (this.hovered = undefined)}>
          ${this.bars.map((bar, i) => {
            const y = i * ROW + (ROW - BAR) / 2;
            // A bar for zero still shows as a sliver, so the row doesn't look missing.
            const width = Math.max(bar.value > 0 ? 8 : 2, (bar.value / max) * plot);
            return svg`
              <g class="row ${this.hovered === i ? "hovered" : ""}" @pointerenter=${() => (this.hovered = i)}>
                <rect class="hit" x="0" y=${i * ROW} width=${WIDTH} height=${ROW}></rect>
                <text class="label" x=${LABEL_WIDTH - 10} y=${y + BAR / 2} text-anchor="end" dominant-baseline="middle">${bar.label}</text>
                <rect class="bar ${bar.muted ? "muted" : ""}" x=${LABEL_WIDTH} y=${y} width=${width} height=${BAR} rx="4" ry="4"></rect>
                <text class="value" x=${LABEL_WIDTH + width + 8} y=${y + BAR / 2} dominant-baseline="middle">${bar.valueText ?? bar.value.toLocaleString("en-GB")}</text>
              </g>`;
          })}
        </svg>
        ${hovered
          ? html`<div class="tooltip" style="top: ${(((this.hovered ?? 0) * ROW) / height) * 100}%" aria-hidden="true">
              <strong>${hovered.label}</strong>: ${hovered.valueText ?? hovered.value.toLocaleString("en-GB")}
            </div>`
          : nothing}
      </div>
    `;
  }

  static styles = css`
    :host {
      display: block;
    }
    .chart {
      position: relative;
    }
    svg {
      display: block;
      width: 100%;
      height: auto;
      font-family: inherit;
    }
    .hit {
      fill: transparent;
    }
    .label {
      fill: var(--uui-color-text, #1b264f);
      font-size: 13px;
    }
    .value {
      fill: var(--uui-color-text, #1b264f);
      font-size: 13px;
      font-weight: 700;
    }
    .bar {
      fill: var(--uui-color-interactive, #3544b1);
    }
    .bar.muted {
      fill: var(--uui-color-border-emphasis, #a1a1a1);
    }
    .row.hovered .bar {
      fill: var(--uui-color-interactive-emphasis, #2152a3);
    }
    .row.hovered .bar.muted {
      fill: var(--uui-color-text-alt, #515054);
    }
    .tooltip {
      position: absolute;
      left: 18%; /* LABEL_WIDTH / WIDTH */
      transform: translateY(-100%);
      pointer-events: none;
      background: var(--uui-color-surface, #fff);
      border: 1px solid var(--uui-color-border, #d8d7d9);
      border-radius: var(--uui-border-radius, 3px);
      box-shadow: var(--uui-shadow-depth-1, 0 1px 3px rgba(0, 0, 0, 0.12));
      padding: var(--uui-size-space-2, 6px) var(--uui-size-space-3, 9px);
      font-size: var(--uui-type-small-size, 12px);
      white-space: nowrap;
    }
  `;
}

declare global {
  interface HTMLElementTagNameMap {
    "community-stats-bar-chart": CommunityStatsBarChartElement;
  }
}
