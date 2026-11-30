import { LitElement, html, css, customElement, state, nothing } from "@umbraco-cms/backoffice/external/lit";
import { UmbElementMixin } from "@umbraco-cms/backoffice/element-api";
import { umbConfirmModal } from "@umbraco-cms/backoffice/modal";
import { UMB_NOTIFICATION_CONTEXT } from "@umbraco-cms/backoffice/notification";
import type { UmbNotificationContext } from "@umbraco-cms/backoffice/notification";
import { ProfileMatchReviewApi } from "./api/profile-match-review-api.js";
import type { DeletedAccount } from "./api/profile-match-review-types.js";

/**
 * The members who deleted their account from the account page. Everything the site stored about them is already gone,
 * but the external content platform isn't told, so each one waits here (GitHub handle, the platform's profile id when
 * known, when they deleted it) for a moderator to remove them there by hand, then remove them from this list. The parent
 * dashboard sets up the API auth before this is shown.
 */
@customElement("profile-deleted-accounts-panel")
export class ProfileDeletedAccountsPanelElement extends UmbElementMixin(LitElement) {
  @state() private items: DeletedAccount[] = [];
  @state() private loading = false;
  @state() private error?: string;
  @state() private busyId?: number;

  #notifications?: UmbNotificationContext;

  constructor() {
    super();
    this.consumeContext(UMB_NOTIFICATION_CONTEXT, (context) => {
      this.#notifications = context;
    });
  }

  connectedCallback() {
    super.connectedCallback();
    void this.#load();
  }

  async #load() {
    this.loading = true;
    this.error = undefined;
    try {
      this.items = await ProfileMatchReviewApi.listDeletedAccounts();
    } catch (e) {
      this.error = e instanceof Error ? e.message : String(e);
    } finally {
      this.loading = false;
    }
  }

  async #remove(account: DeletedAccount) {
    try {
      await umbConfirmModal(this, {
        headline: `Remove @${account.handle} from this list?`,
        content: html`<p>Only do this once <strong>@${account.handle}</strong> has been removed from the external platform.</p>
          <p>The list is the only record that they deleted their account; once removed, it's gone.</p>`,
        color: "danger",
        confirmLabel: "Done, remove record",
      });
    } catch {
      return; // Cancelled.
    }

    this.busyId = account.id;
    try {
      await ProfileMatchReviewApi.removeDeletedAccount(account.id);
      this.#notifications?.peek("positive", { data: { message: `@${account.handle} removed from the list.` } });
      await this.#load();
    } catch (e) {
      this.#notifications?.peek("danger", { data: { message: e instanceof Error ? e.message : String(e) } });
    } finally {
      this.busyId = undefined;
    }
  }

  static styles = css`
    :host {
      display: block;
    }
    .intro {
      margin: 0 0 var(--uui-size-space-4, 16px);
      color: var(--uui-color-text-alt);
    }
    .account {
      margin-bottom: var(--uui-size-space-4, 16px);
    }
    .account-body {
      padding: var(--uui-size-space-4, 16px);
      display: grid;
      gap: var(--uui-size-space-3, 12px);
    }
    .meta {
      color: var(--uui-color-text-alt);
      font-size: var(--uui-type-small-size);
    }
    code {
      word-break: break-all;
    }
  `;

  #renderAccount(account: DeletedAccount) {
    return html`
      <uui-box class="account" headline="@${account.handle}">
        <div class="account-body">
          <div>
            <a href="https://github.com/${encodeURIComponent(account.handle)}" target="_blank" rel="noopener noreferrer"
              >github.com/${account.handle}</a
            >
          </div>
          <div>
            Platform profile id:
            ${account.platformProfileId ? html`<code>${account.platformProfileId}</code>` : html`<span class="meta">not known</span>`}
          </div>
          <div class="meta">Deleted ${new Date(account.deletedUtc).toLocaleString()}</div>
          <div>
            <uui-button
              look="primary"
              color="danger"
              label="Done, remove record"
              ?disabled=${this.busyId === account.id}
              @click=${() => this.#remove(account)}
            ></uui-button>
          </div>
        </div>
      </uui-box>
    `;
  }

  render() {
    return html`
      <p class="intro">
        These members deleted their account. Everything this site stored about them is gone, but the external platform
        wasn't told: remove each one there by hand, then remove the record here.
      </p>
      ${this.error ? html`<uui-box><p>${this.error}</p></uui-box>` : nothing}
      ${!this.loading && !this.error && this.items.length === 0 ? html`<uui-box><p>Nothing here.</p></uui-box>` : nothing}
      ${this.items.map((account) => this.#renderAccount(account))}
      ${this.loading ? html`<uui-loader></uui-loader>` : nothing}
    `;
  }
}

export default ProfileDeletedAccountsPanelElement;

declare global {
  interface HTMLElementTagNameMap {
    "profile-deleted-accounts-panel": ProfileDeletedAccountsPanelElement;
  }
}
