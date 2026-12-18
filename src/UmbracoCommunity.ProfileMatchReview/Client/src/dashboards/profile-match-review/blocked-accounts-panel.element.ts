import { LitElement, html, css, customElement, state, nothing } from "@umbraco-cms/backoffice/external/lit";
import { UmbElementMixin } from "@umbraco-cms/backoffice/element-api";
import { umbConfirmModal } from "@umbraco-cms/backoffice/modal";
import { UMB_NOTIFICATION_CONTEXT } from "@umbraco-cms/backoffice/notification";
import type { UmbNotificationContext } from "@umbraco-cms/backoffice/notification";
import { deleteBlockedAccountsById, getBlockedAccounts, postBlockedAccounts } from "../../api/sdk.gen.js";
import type { BlockedAccountResponse as BlockedAccount } from "../../api/types.gen.js";
import { apiErrorMessage } from "./api-error.js";

/** DD-MM-YYYY, in the browser's time zone. */
function formatDate(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${pad(date.getDate())}-${pad(date.getMonth() + 1)}-${date.getFullYear()}`;
}

/**
 * Accounts moderators blocked (spam, abuse). A blocked GitHub account can't sign up or sign in again, a signed-in
 * member is signed out, and the profile is shown nowhere. Blocking deletes nothing; unblocking lets the account sign in
 * again but leaves the profile hidden until the member shows it. The API client is configured by the entry point.
 */
@customElement("profile-blocked-accounts-panel")
export class ProfileBlockedAccountsPanelElement extends UmbElementMixin(LitElement) {
  @state() private items: BlockedAccount[] = [];
  @state() private loading = false;
  @state() private error?: string;
  @state() private busyId?: number;
  @state() private blocking = false;
  @state() private handle = "";
  @state() private reason = "";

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
      this.items = (await getBlockedAccounts()).data;
    } catch (e) {
      this.error = apiErrorMessage(e);
    } finally {
      this.loading = false;
    }
  }

  async #block(event: Event) {
    event.preventDefault();
    const handle = this.handle.trim();
    if (!handle || this.blocking) return;

    try {
      await umbConfirmModal(this, {
        headline: "Block this account?",
        content: html`<p>Block <strong>${handle}</strong>?</p>
          <p>
            Their profile disappears everywhere at once, they're signed out, and this GitHub account can't sign up or sign in
            again. Nothing is deleted.
          </p>`,
        color: "danger",
        confirmLabel: "Block account",
      });
    } catch {
      return; // Cancelled.
    }

    this.blocking = true;
    try {
      const block = (await postBlockedAccounts({ body: { handle, reason: this.reason.trim() || null } })).data;
      this.#notifications?.peek("positive", {
        data: {
          message: block.gitHubUserId
            ? `@${block.handle} blocked.`
            : `@${block.handle} blocked by handle only: no GitHub login was found for it.`,
        },
      });
      this.handle = "";
      this.reason = "";
      await this.#load();
    } catch (e) {
      this.#notifications?.peek("danger", { data: { message: apiErrorMessage(e) } });
    } finally {
      this.blocking = false;
    }
  }

  async #unblock(account: BlockedAccount) {
    try {
      await umbConfirmModal(this, {
        headline: `Unblock @${account.handle}?`,
        content: html`<p><strong>@${account.handle}</strong> will be able to sign in again.</p>
          <p>Their profile stays hidden until they choose to show it again.</p>`,
        color: "danger",
        confirmLabel: "Unblock",
      });
    } catch {
      return; // Cancelled.
    }

    this.busyId = account.id;
    try {
      await deleteBlockedAccountsById({ path: { id: account.id } });
      this.#notifications?.peek("positive", { data: { message: `@${account.handle} unblocked.` } });
      await this.#load();
    } catch (e) {
      this.#notifications?.peek("danger", { data: { message: apiErrorMessage(e) } });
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
    uui-box {
      margin-bottom: var(--uui-size-space-4, 16px);
    }
    form {
      display: grid;
      gap: var(--uui-size-space-4, 16px);
      max-width: 40rem;
    }
    .field {
      display: grid;
      gap: var(--uui-size-space-2, 6px);
    }
    .hint,
    .meta {
      color: var(--uui-color-text-alt);
      font-size: var(--uui-type-small-size);
    }
    uui-input,
    uui-textarea {
      width: 100%;
    }
    code {
      word-break: break-all;
    }
  `;

  #renderForm() {
    return html`
      <uui-box headline="Block an account">
        <form @submit=${this.#block}>
          <div class="field">
            <uui-label for="blocked-account-handle" required>GitHub handle or profile URL</uui-label>
            <uui-input
              id="blocked-account-handle"
              label="GitHub handle or profile URL"
              placeholder="octocat or https://community.umbraco.com/p/octocat/"
              required
              .value=${this.handle}
              @input=${(e: Event) => (this.handle = (e.target as HTMLInputElement).value)}
            ></uui-input>
          </div>
          <div class="field">
            <uui-label for="blocked-account-reason">Reason (optional)</uui-label>
            <uui-textarea
              id="blocked-account-reason"
              label="Reason (optional)"
              maxlength="500"
              .value=${this.reason}
              @input=${(e: Event) => (this.reason = (e.target as HTMLTextAreaElement).value)}
            ></uui-textarea>
            <span class="hint">For other moderators. Don't include email addresses or other personal details.</span>
          </div>
          <div>
            <uui-button
              type="submit"
              look="primary"
              color="danger"
              label="Block account"
              ?disabled=${!this.handle.trim() || this.blocking}
              .state=${this.blocking ? "waiting" : undefined}
            ></uui-button>
          </div>
        </form>
      </uui-box>
    `;
  }

  #renderTable() {
    if (this.items.length === 0) {
      return this.loading || this.error ? nothing : html`<uui-box><p>No blocked accounts.</p></uui-box>`;
    }

    return html`
      <uui-box headline="Blocked accounts">
        <uui-table aria-label="Blocked accounts">
          <uui-table-head>
            <uui-table-head-cell>Handle</uui-table-head-cell>
            <uui-table-head-cell>GitHub id</uui-table-head-cell>
            <uui-table-head-cell>Reason</uui-table-head-cell>
            <uui-table-head-cell>Blocked</uui-table-head-cell>
            <uui-table-head-cell>By</uui-table-head-cell>
            <uui-table-head-cell><span class="meta">Actions</span></uui-table-head-cell>
          </uui-table-head>
          ${this.items.map(
            (account) => html`
              <uui-table-row>
                <uui-table-cell>
                  <a href="https://github.com/${encodeURIComponent(account.handle)}" target="_blank" rel="noopener noreferrer"
                    >@${account.handle}</a
                  >
                </uui-table-cell>
                <uui-table-cell>
                  ${account.gitHubUserId ? html`<code>${account.gitHubUserId}</code>` : html`<span class="meta">handle only</span>`}
                </uui-table-cell>
                <uui-table-cell>${account.reason ?? html`<span class="meta">none given</span>`}</uui-table-cell>
                <uui-table-cell>${formatDate(account.blockedUtc)}</uui-table-cell>
                <uui-table-cell>${account.blockedBy ?? html`<span class="meta">unknown</span>`}</uui-table-cell>
                <uui-table-cell>
                  <uui-button
                    look="secondary"
                    label="Unblock @${account.handle}"
                    ?disabled=${this.busyId === account.id}
                    @click=${() => this.#unblock(account)}
                    >Unblock</uui-button
                  >
                </uui-table-cell>
              </uui-table-row>
            `,
          )}
        </uui-table>
      </uui-box>
    `;
  }

  render() {
    return html`
      <p class="intro">
        Block spam or abusive accounts. A blocked GitHub account's profile disappears everywhere, the member is signed out,
        and the account can't sign up or sign in again, even under a new handle. Nothing is deleted; delete the account
        separately if needed.
      </p>
      ${this.#renderForm()}
      ${this.error ? html`<uui-box><p>${this.error}</p></uui-box>` : nothing}
      ${this.#renderTable()}
      ${this.loading ? html`<uui-loader></uui-loader>` : nothing}
    `;
  }
}

export default ProfileBlockedAccountsPanelElement;

declare global {
  interface HTMLElementTagNameMap {
    "profile-blocked-accounts-panel": ProfileBlockedAccountsPanelElement;
  }
}
