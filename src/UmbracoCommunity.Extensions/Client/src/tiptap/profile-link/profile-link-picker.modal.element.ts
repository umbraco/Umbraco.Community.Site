import { css, customElement, html, nothing, repeat, state } from "@umbraco-cms/backoffice/external/lit";
import { UmbModalBaseElement } from "@umbraco-cms/backoffice/modal";
import { getCommunityProfile, searchCommunityProfiles } from "../../api/sdk.gen.js";
import type { RichTextProfilePickerProfile } from "../../api/types.gen.js";
import { problemDetail, problemStatus } from "../../utils/problem-details.js";
import type { ProfileLinkPickerModalData, ProfileLinkPickerModalValue } from "./profile-link-picker.modal-token.js";

const SEARCH_DELAY_MS = 300;
const MAX_SEARCH_LENGTH = 100;

/**
 * The search to start with for the text an editor linked: the name as written, without a possessive ("Lee's") or the
 * punctuation around it, as every word has to match.
 */
export function searchTextFrom(text: string | undefined): string {
  return (text ?? "")
    .replace(/\s+/g, " ")
    .trim()
    .replace(/['’]s$/i, "")
    .replace(/^[^\p{L}\p{N}@]+|[^\p{L}\p{N}]+$/gu, "")
    .slice(0, MAX_SEARCH_LENGTH);
}

/**
 * Picks the community profile a name in rich text links to. Only offers profiles that are public and listed in the
 * directory on the page's site, the same rule the page uses when it renders the links.
 */
@customElement("umbraco-community-profile-link-picker-modal")
export class ProfileLinkPickerModalElement extends UmbModalBaseElement<
  ProfileLinkPickerModalData,
  ProfileLinkPickerModalValue
> {
  @state() private _query = "";
  @state() private _results: Array<RichTextProfilePickerProfile> = [];
  @state() private _searching = false;
  @state() private _searched = false;
  @state() private _listsProfiles = true;
  @state() private _error?: string;
  @state() private _current?: RichTextProfilePickerProfile | null;

  #timer?: number;
  #searchId = 0;

  override connectedCallback() {
    super.connectedCallback();
    // Start with the linked text, so the person is usually found without typing. An empty search still says whether
    // the page's site shows profiles at all.
    this._query = searchTextFrom(this.data?.text);
    void this.#search(this._query);
    void this.#loadCurrent();
  }

  override disconnectedCallback() {
    super.disconnectedCallback();
    window.clearTimeout(this.#timer);
  }

  override firstUpdated() {
    // `autofocus` doesn't work inside the modal's shadow DOM, so put the cursor in the search box ourselves, with the
    // starting search selected so typing replaces it.
    requestAnimationFrame(() => {
      const input = this.shadowRoot?.querySelector<HTMLElement>("uui-input");
      input?.focus();
      input?.shadowRoot?.querySelector<HTMLInputElement>("input")?.select();
    });
  }

  async #loadCurrent() {
    const memberKey = this.data?.currentMemberKey;
    if (!memberKey || !this.data?.contentKey) return;
    try {
      const { data } = await getCommunityProfile({ path: { memberKey }, query: { contentKey: this.data.contentKey } });
      this._current = data;
    } catch {
      // A profile that's been hidden since: the link stays as plain text on the page until it's changed or removed.
      this._current = null;
    }
  }

  #onInput(event: InputEvent) {
    this._query = (event.target as HTMLInputElement).value;
    window.clearTimeout(this.#timer);
    this.#timer = window.setTimeout(() => void this.#search(this._query), SEARCH_DELAY_MS);
  }

  async #search(query: string) {
    if (!this.data?.contentKey) {
      this._error = "Save the page first, so we know which site it's on.";
      return;
    }

    const id = ++this.#searchId;
    this._searching = query.trim().length > 0;
    this._error = undefined;
    try {
      const { data } = await searchCommunityProfiles({ query: { contentKey: this.data.contentKey, query } });
      if (id !== this.#searchId) return;
      this._listsProfiles = data.listsProfiles;
      this._results = data.profiles;
      this._searched = query.trim().length > 0;
    } catch (error) {
      if (id !== this.#searchId) return;
      this._results = [];
      this._error =
        problemDetail(error) ??
        (problemStatus(error) === 403 ? "You don't have access to search profiles." : "Couldn't search profiles. Try again.");
    } finally {
      if (id === this.#searchId) this._searching = false;
    }
  }

  #pick(profile: RichTextProfilePickerProfile) {
    this.value = { memberKey: profile.memberKey };
    this._submitModal();
  }

  #remove() {
    this.value = { remove: true };
    this._submitModal();
  }

  override render() {
    const headline = `Link "${this.data?.text ?? ""}" to a community profile`;
    return html`
      <umb-body-layout .headline=${headline}>
        <uui-box>
          <div class="note" role="note">
            <uui-icon name="icon-alert"></uui-icon>
            <div>
              <strong>Only use profile links in the main text of a Community site page.</strong>
              <p>
                Never in an article's teaser: teasers are shown inside the article's card on other pages, and a link
                there breaks the card. The same goes for anything else that is already a link.
              </p>
            </div>
          </div>
          ${this.#renderCurrent()} ${this._listsProfiles ? this.#renderSearch() : this.#renderNoProfiles()}
        </uui-box>
        <div slot="actions">
          <uui-button label="Close" @click=${() => this._rejectModal()}></uui-button>
          ${this.data?.currentMemberKey
            ? html`<uui-button label="Remove link" look="primary" color="danger" @click=${this.#remove}></uui-button>`
            : nothing}
        </div>
      </umb-body-layout>
    `;
  }

  #renderCurrent() {
    if (!this.data?.currentMemberKey || this._current === undefined) return nothing;
    return html`<p class="current">
      ${this._current
        ? html`Currently linked to <strong>${this._current.name}</strong>. Pick someone else to change it.`
        : html`Currently linked to a profile that isn't public or listed any more, so it shows as plain text.`}
    </p>`;
  }

  #renderNoProfiles() {
    return html`<p class="message">
      This site doesn't show community profiles, so a link here would only show as plain text.
    </p>`;
  }

  #renderSearch() {
    return html`
      <uui-input
        label="Search profiles"
        placeholder="Search by name, address or GitHub handle"
        .value=${this._query}
        @input=${this.#onInput}>
        <uui-icon name="icon-search" slot="prepend"></uui-icon>
      </uui-input>
      ${this._error ? html`<p class="message error" role="alert">${this._error}</p>` : nothing}
      <div role="status" class="status">${this.#statusText()}</div>
      ${this._results.length
        ? html`<ul class="results">
            ${repeat(
              this._results,
              (profile) => profile.memberKey,
              (profile) => html`<li>
                <button
                  type="button"
                  class="profile"
                  aria-current=${profile.memberKey === this.data?.currentMemberKey ? "true" : "false"}
                  @click=${() => this.#pick(profile)}>
                  <img src=${profile.avatarUrl} alt="" width="40" height="40" loading="lazy" />
                  <span>
                    <span class="name">${profile.name}</span>
                    ${profile.headline ? html`<span class="headline">${profile.headline}</span>` : nothing}
                  </span>
                </button>
              </li>`,
            )}
          </ul>`
        : nothing}
    `;
  }

  #statusText() {
    if (this._searching) return "Searching…";
    if (!this._searched || this._error) return "";
    return this._results.length
      ? `${this._results.length} ${this._results.length === 1 ? "profile" : "profiles"} found`
      : "No profiles found - they must be public and flagged to appear in the directory.";
  }

  static override styles = [
    css`
      .note {
        display: flex;
        gap: var(--uui-size-space-3);
        margin: 0 0 var(--uui-size-space-5);
        padding: var(--uui-size-space-4);
        border-left: 4px solid var(--uui-color-warning-standalone);
        border-radius: var(--uui-border-radius);
        background: var(--uui-color-warning);
        color: var(--uui-color-warning-contrast);
      }

      .note uui-icon {
        flex: none;
        margin-top: 2px;
        font-size: 1.25em;
      }

      .note p {
        margin: var(--uui-size-space-2) 0 0;
      }

      .current,
      .message {
        margin: 0 0 var(--uui-size-space-4);
      }

      .error {
        color: var(--uui-color-danger);
      }

      uui-input {
        width: 100%;
      }

      .status {
        margin-block: var(--uui-size-space-3);
        color: var(--uui-color-text-alt);
        font-size: var(--uui-type-small-size);
      }

      .results {
        list-style: none;
        margin: 0;
        padding: 0;
      }

      .profile {
        display: flex;
        gap: var(--uui-size-space-4);
        align-items: center;
        width: 100%;
        padding: var(--uui-size-space-3);
        border: 0;
        border-radius: var(--uui-border-radius);
        background: none;
        font: inherit;
        color: inherit;
        text-align: start;
        cursor: pointer;
      }

      .profile:hover,
      .profile:focus-visible {
        background: var(--uui-color-surface-emphasis);
      }

      .profile[aria-current="true"] {
        background: var(--uui-color-current);
      }

      .profile img {
        flex: none;
        border-radius: 50%;
        object-fit: cover;
      }

      .name {
        display: block;
        font-weight: 700;
      }

      .headline {
        display: block;
        color: var(--uui-color-text-alt);
        font-size: var(--uui-type-small-size);
      }
    `,
  ];
}

export default ProfileLinkPickerModalElement;

declare global {
  interface HTMLElementTagNameMap {
    "umbraco-community-profile-link-picker-modal": ProfileLinkPickerModalElement;
  }
}
