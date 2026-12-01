import {
  LitElement,
  css,
  html,
  customElement,
  state,
} from "@umbraco-cms/backoffice/external/lit";
import { UmbElementMixin } from "@umbraco-cms/backoffice/element-api";
import { UMB_SERVER_CONTEXT } from "@umbraco-cms/backoffice/server";
import { UMB_NOTIFICATION_CONTEXT } from "@umbraco-cms/backoffice/notification";
import { regenerate, status } from "../api/sdk.gen.js";
import type { SeedExportStatus } from "../api/types.gen.js";
import { problemStatus } from "../utils/problem-details.js";

const PUBLIC_DOWNLOAD_PATH = "/seed/latest.zip";

@customElement("seed-export-dashboard")
export class SeedExportDashboardElement extends UmbElementMixin(LitElement) {
  @state() private _status: SeedExportStatus | null = null;
  @state() private _loading = false;
  @state() private _triggering = false;
  @state() private _baseUrl = "";

  #pollHandle: ReturnType<typeof setInterval> | null = null;
  #notificationContext?: typeof UMB_NOTIFICATION_CONTEXT.TYPE;

  constructor() {
    super();

    this.consumeContext(UMB_NOTIFICATION_CONTEXT, (ctx) => {
      this.#notificationContext = ctx;
    });

    // The server URL is only needed for the public download link; API calls go through the configured client.
    this.consumeContext(UMB_SERVER_CONTEXT, (serverContext) => {
      this._baseUrl = serverContext?.getServerUrl() || window.location.origin;
      this.#refresh();
    });
  }

  connectedCallback() {
    super.connectedCallback();
    this.#pollHandle = setInterval(() => {
      // Poll faster while a regenerate is in flight.
      if (this._status?.isRunning) this.#refresh();
    }, 5_000);
  }

  disconnectedCallback() {
    super.disconnectedCallback();
    if (this.#pollHandle) {
      clearInterval(this.#pollHandle);
      this.#pollHandle = null;
    }
  }

  async #refresh() {
    if (!this._baseUrl) return;
    this._loading = true;
    try {
      const { data } = await status();
      this._status = data;
    } catch (err) {
      console.error("Failed to fetch seed export status", err);
    } finally {
      this._loading = false;
    }
  }

  async #regenerate() {
    if (this._triggering || this._status?.isRunning) return;
    this._triggering = true;
    try {
      let started = false;
      try {
        await regenerate();
        started = true;
      } catch (err) {
        // The client throws the error body; the backoffice's interceptors make it ProblemDetails with the status.
        const httpStatus = problemStatus(err);
        if (httpStatus === 409) {
          this.#notificationContext?.peek("warning", {
            data: { headline: "A regeneration is already in progress", message: "" },
          });
        } else if (httpStatus !== undefined) {
          this.#notificationContext?.peek("danger", {
            data: { headline: `Failed to trigger regeneration (HTTP ${httpStatus})`, message: "" },
          });
        } else {
          throw err;
        }
      }
      if (started) {
        this.#notificationContext?.peek("positive", {
          data: { headline: "Snapshot regeneration started", message: "" },
        });
      }
      await this.#refresh();
    } catch (err) {
      const message = err instanceof Error ? err.message : String(err);
      this.#notificationContext?.peek("danger", {
        data: { headline: "Failed to trigger regeneration", message },
      });
    } finally {
      this._triggering = false;
    }
  }

  #formatBytes(bytes: number | null): string {
    if (bytes === null) return "—";
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    if (bytes < 1024 * 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
    return `${(bytes / (1024 * 1024 * 1024)).toFixed(2)} GB`;
  }

  #formatRelative(iso: string | null): string {
    if (!iso) return "never";
    const then = new Date(iso).getTime();
    const now = Date.now();
    const seconds = Math.round((now - then) / 1000);
    if (seconds < 60) return `${seconds}s ago`;
    if (seconds < 3600) return `${Math.round(seconds / 60)}m ago`;
    if (seconds < 86_400) return `${Math.round(seconds / 3600)}h ago`;
    return `${Math.round(seconds / 86_400)}d ago`;
  }

  #renderStatus() {
    if (!this._status) {
      return html`<p>Loading status…</p>`;
    }
    const s = this._status;
    return html`
      <dl>
        <dt>State</dt>
        <dd>${s.isRunning ? html`<strong>Running</strong> (started ${this.#formatRelative(s.startedAt)})` : "Idle"}</dd>

        <dt>Last success</dt>
        <dd>
          ${s.lastSuccessAt
            ? html`${this.#formatRelative(s.lastSuccessAt)} — ${this.#formatBytes(s.lastSuccessSizeBytes)}
                <br /><small>${new Date(s.lastSuccessAt).toLocaleString()}</small>`
            : "never"}
        </dd>

        ${s.lastFailureAt
          ? html`
              <dt>Last failure</dt>
              <dd>
                ${this.#formatRelative(s.lastFailureAt)}
                <br /><small>${new Date(s.lastFailureAt).toLocaleString()}</small>
                ${s.lastError ? html`<br /><code>${s.lastError}</code>` : null}
              </dd>
            `
          : null}
      </dl>
    `;
  }

  render() {
    const downloadUrl = `${this._baseUrl}${PUBLIC_DOWNLOAD_PATH}`;
    const canDownload = this._status?.lastSuccessAt != null;

    return html`
      <uui-box headline="Snapshot exports">
        <p>
          A full export of the Community site (schema + content + media) runs every 24 hours at
          20:15&nbsp;UTC and is served at the URL below. Contributors use this snapshot to seed
          their local development environment.
        </p>

        ${this.#renderStatus()}

        <div class="actions">
          <uui-button
            look="primary"
            color="default"
            label=${this._triggering || this._status?.isRunning ? "Regenerating…" : "Regenerate now"}
            ?disabled=${this._triggering || this._status?.isRunning || this._loading}
            @click=${() => this.#regenerate()}
          ></uui-button>

          <uui-button
            look="secondary"
            label="Refresh status"
            ?disabled=${this._loading}
            @click=${() => this.#refresh()}
          ></uui-button>
        </div>

        <div class="download">
          <strong>Download URL:</strong>
          ${canDownload
            ? html`<a href=${downloadUrl} target="_blank" rel="noopener">${downloadUrl}</a>`
            : html`<span><code>${downloadUrl}</code> (no snapshot yet)</span>`}
        </div>
      </uui-box>
    `;
  }

  static styles = css`
    :host {
      display: block;
      padding: var(--uui-size-layout-1);
    }

    uui-box {
      max-width: 48rem;
    }

    dl {
      display: grid;
      grid-template-columns: max-content 1fr;
      gap: 0.25rem 1rem;
      margin: 1rem 0;
    }

    dt {
      font-weight: 600;
      text-transform: uppercase;
      font-size: 0.75rem;
      letter-spacing: 0.05em;
      color: var(--uui-color-text-alt);
      align-self: center;
    }

    dd {
      margin: 0;
    }

    .actions {
      display: flex;
      gap: 0.5rem;
      margin: 1rem 0;
    }

    .download {
      margin-top: 1rem;
      padding-top: 1rem;
      border-top: 1px solid var(--uui-color-divider);
      word-break: break-all;
    }

    code {
      font-family: var(--uui-font-monospace, monospace);
      background: var(--uui-color-surface-alt);
      padding: 0.1rem 0.3rem;
      border-radius: 3px;
    }
  `;
}

export default SeedExportDashboardElement;

declare global {
  interface HTMLElementTagNameMap {
    "seed-export-dashboard": SeedExportDashboardElement;
  }
}
