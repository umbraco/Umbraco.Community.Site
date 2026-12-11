import { LitElement, html, type TemplateResult } from "lit";
import { customElement, property, state } from "lit/decorators.js";
import {
  ProfileOnboardingService,
  EMPTY_NAME_MESSAGE,
  MAX_AVATAR_BYTES,
  MAX_AVATAR_MB,
  MAX_BIO_LENGTH,
  MAX_DISPLAY_NAME_LENGTH,
  MAX_HEADLINE_LENGTH,
  INVALID_SLUG_MESSAGE,
  MAX_SLUG_LENGTH,
  PROFILE_ADDRESS_CHANGED_EVENT,
  isValidSlug,
  normalizeSlug,
  type ProfileAddressChangedDetail,
  type ProfileDetails,
} from "../../services/profile-onboarding.service.js";
import { iconUpload } from "../../svg/lucide-icons.js";

const elementName = "dc-profile-details-editor";

let instanceCount = 0;

type FieldKey = "displayName" | "headline" | "bio";

type FieldValues = Record<FieldKey, string>;

interface FieldConfig {
  key: FieldKey;
  label: string;
  maxLength: number;
  multiline: boolean;
  required: boolean;
  hint: string;
  save: (value: string) => Promise<ProfileDetails>;
}

const FIELDS: FieldConfig[] = [
  {
    key: "displayName",
    label: "Name",
    maxLength: MAX_DISPLAY_NAME_LENGTH,
    multiline: false,
    required: true,
    hint: "The name shown on your profile.",
    save: (value) => ProfileOnboardingService.updateDisplayName(value),
  },
  {
    key: "headline",
    label: "Headline",
    maxLength: MAX_HEADLINE_LENGTH,
    multiline: false,
    required: false,
    hint: "A short line shown under your name. Leave it empty to show no headline.",
    save: (value) => ProfileOnboardingService.updateHeadline(value),
  },
  {
    key: "bio",
    label: "Bio",
    maxLength: MAX_BIO_LENGTH,
    multiline: true,
    required: false,
    hint: "A few words about you. Leave it empty to show no bio.",
    save: (value) => ProfileOnboardingService.updateBio(value),
  },
];

/**
 * Edits the member's photo, display name, headline and bio on the Account page. The text fields hold the member's own
 * text and nothing else: there are no placeholders or GitHub fallbacks. The name is required; an empty headline or bio
 * is simply not shown on the profile. (Removing an uploaded photo does go back to the GitHub avatar.)
 */
@customElement(elementName)
export class ProfileDetailsEditorElement extends LitElement {
  @property({ attribute: "avatar-url" })
  avatarUrl = "";

  @property({ type: Boolean, attribute: "has-custom-avatar" })
  hasCustomAvatar = false;

  /** The member's display name. */
  @property({ attribute: "display-name" })
  displayName = "";

  /** The member's headline. Empty when they show none. */
  @property()
  headline = "";

  /** The member's bio. Empty when they show none. */
  @property()
  bio = "";

  /** The profile URL without the address, ending in a slash. Empty when the member has no address to edit. */
  @property({ attribute: "address-base-url" })
  addressBaseUrl = "";

  /** The profile's current address. */
  @property({ attribute: "address-slug" })
  addressSlug = "";

  /** True when the member has a stand-in address because their GitHub handle was taken. */
  @property({ type: Boolean, attribute: "address-needs-choosing" })
  addressNeedsChoosing = false;

  /** The member's public profile URL, linked after a successful save. */
  @property({ attribute: "profile-url" })
  profileUrl = "";

  @state()
  private _avatarUrl = "";

  @state()
  private _hasCustomAvatar = false;

  /** The member's saved values, as shown on their profile. */
  @state()
  private _saved: FieldValues = { displayName: "", headline: "", bio: "" };

  @state()
  private _drafts: FieldValues = { displayName: "", headline: "", bio: "" };

  /** True once the member has emptied the name field (or tried to save it empty), until it has text again. */
  @state()
  private _nameInvalid = false;

  @state()
  private _savedSlug = "";

  @state()
  private _slugDraft = "";

  @state()
  private _slugInvalid = false;

  @state()
  private _slugNeedsChoosing = false;

  /** True once the member has chosen to change their address. Until then it is only shown, not editable. */
  @state()
  private _editingSlug = false;

  @state()
  private _savingPhoto = false;

  @state()
  private _savingDetails = false;

  /** Announces photo changes, next to the photo controls. */
  @state()
  private _photoStatus = "";

  /** Announces saves of the text fields, next to the Save button. */
  @state()
  private _statusMessage = "";

  /** True after a successful save, until the form is edited again. */
  @state()
  private _showProfileLink = false;

  @state()
  private _photoError = "";

  @state()
  private _detailsError = "";

  readonly #id = `${elementName}-${++instanceCount}`;

  // Render in light DOM so the site's existing form/button styles apply without duplication.
  protected createRenderRoot() {
    return this;
  }

  connectedCallback() {
    super.connectedCallback();
    this._savedSlug = this.addressSlug ?? "";
    this._slugDraft = this._savedSlug;
    this._slugNeedsChoosing = this.addressNeedsChoosing;
    this._avatarUrl = this.avatarUrl;
    this._hasCustomAvatar = this.hasCustomAvatar;
    this._saved = {
      displayName: this.displayName ?? "",
      headline: this.headline ?? "",
      bio: this.bio ?? "",
    };
    this._drafts = { ...this._saved };
  }

  get #hasAddress(): boolean {
    return this.addressSlug !== "" || this._savedSlug !== "";
  }

  /** A member whose address was taken is asked to choose, so their field is open from the start. */
  get #isEditingSlug(): boolean {
    return this._editingSlug || this._slugNeedsChoosing;
  }

  #slugUrl(slug: string): string {
    return `${this.addressBaseUrl}${encodeURIComponent(slug)}`;
  }

  async #startEditingSlug() {
    this._editingSlug = true;
    await this.updateComplete;
    this.querySelector<HTMLInputElement>(`#${this.#id}-address`)?.focus();
  }

  async #cancelEditingSlug() {
    this._editingSlug = false;
    this._slugDraft = this._savedSlug;
    this._slugInvalid = false;
    await this.updateComplete;
    this.querySelector<HTMLButtonElement>(`#${this.#id}-change-address`)?.focus();
  }

  #onSlugInput(event: Event) {
    this._slugDraft = (event.target as HTMLInputElement).value;
    const normalized = normalizeSlug(this._slugDraft);
    this._slugInvalid = normalized !== "" && !isValidSlug(normalized);
    this._showProfileLink = false;
  }

  #applyDetails(details: ProfileDetails) {
    this._saved = {
      displayName: details.displayName ?? "",
      headline: details.headline ?? "",
      bio: details.bio ?? "",
    };
  }

  #fieldId(key: FieldKey): string {
    return `${this.#id}-${key}`;
  }

  #errorText(error: unknown, fallback: string): string {
    return error instanceof Error && error.message ? error.message : fallback;
  }

  async #onPhotoChange(event: Event) {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;

    // Ignore further choices while an upload is in flight. The input is not disabled, so a
    // keyboard user keeps focus on it.
    if (this._savingPhoto) {
      input.value = "";
      return;
    }

    this._photoError = "";
    this._photoStatus = "";

    if (file.size > MAX_AVATAR_BYTES) {
      // Reset so choosing the same file again still fires a change event.
      input.value = "";
      this._photoError = `That image is too large. Please choose one under ${MAX_AVATAR_MB}MB.`;
      return;
    }

    this._savingPhoto = true;
    try {
      const result = await ProfileOnboardingService.uploadAvatar(file);
      this._avatarUrl = result.avatarUrl;
      this._hasCustomAvatar = result.hasCustomAvatar;
      this._photoStatus = "Your photo has been updated.";
    } catch (error) {
      this._photoError = this.#errorText(error, "Couldn't upload that image. Please try again.");
    } finally {
      this._savingPhoto = false;
      input.value = "";
    }
  }

  async #useGitHubPhoto() {
    if (this._savingPhoto) return;

    this._photoError = "";
    this._photoStatus = "";
    this._savingPhoto = true;
    try {
      const result = await ProfileOnboardingService.removeAvatar();
      this._avatarUrl = result.avatarUrl;
      this._hasCustomAvatar = result.hasCustomAvatar;
      this._photoStatus = "Your GitHub photo is used again.";
      // The button that had focus is gone now, so move focus to the upload control.
      await this.updateComplete;
      this.querySelector<HTMLInputElement>(`#${this.#id}-photo`)?.focus();
    } catch (error) {
      this._photoError = this.#errorText(error, "Couldn't remove your photo. Please try again.");
    } finally {
      this._savingPhoto = false;
    }
  }

  #onInput(key: FieldKey, event: Event) {
    const value = (event.target as HTMLInputElement | HTMLTextAreaElement).value;
    this._drafts = { ...this._drafts, [key]: value };
    if (key === "displayName") this._nameInvalid = value.trim() === "";
    // The saved profile no longer matches what's in the form.
    this._showProfileLink = false;
  }

  async #save(event: Event) {
    event.preventDefault();
    if (this._savingDetails) return;

    const trimmed: FieldValues = {
      displayName: this._drafts.displayName.trim(),
      headline: this._drafts.headline.trim(),
      bio: this._drafts.bio.trim(),
    };
    const changed = FIELDS.filter((field) => trimmed[field.key] !== this._saved[field.key]);
    const slug = normalizeSlug(this._slugDraft);
    // Saving a stand-in address as it is also counts as choosing it.
    const slugChanged =
      this.#hasAddress &&
      this.#isEditingSlug &&
      (slug.toLowerCase() !== this._savedSlug.toLowerCase() || this._slugNeedsChoosing);

    this._detailsError = "";
    this._statusMessage = "";
    this._showProfileLink = false;

    if (!trimmed.displayName) {
      this._nameInvalid = true;
      await this.updateComplete;
      this.querySelector<HTMLInputElement>(`#${this.#fieldId("displayName")}`)?.focus();
      return;
    }

    if (this.#hasAddress && this.#isEditingSlug && !isValidSlug(slug)) {
      this._slugInvalid = true;
      await this.updateComplete;
      this.querySelector<HTMLInputElement>(`#${this.#id}-address`)?.focus();
      return;
    }

    if (changed.length === 0 && !slugChanged) {
      this._drafts = trimmed;
      this._slugDraft = this._savedSlug;
      this._statusMessage = "There are no changes to save.";
      return;
    }

    this._savingDetails = true;
    try {
      if (slugChanged) {
        const saved = await ProfileOnboardingService.updateSlug(slug);
        this._savedSlug = saved;
        this._slugDraft = saved;
        this._slugNeedsChoosing = false;
        this._editingSlug = false;
        this.profileUrl = this.#slugUrl(saved);
        window.dispatchEvent(
          new CustomEvent<ProfileAddressChangedDetail>(PROFILE_ADDRESS_CHANGED_EVENT, {
            detail: { slug: saved, url: this.profileUrl },
          })
        );
      }
      for (const field of changed) {
        this.#applyDetails(await field.save(trimmed[field.key]));
      }
      this._drafts = { ...this._saved };
      this._statusMessage = "Saved.";
      this._showProfileLink = true;
    } catch (error) {
      this._detailsError = this.#errorText(error, "Couldn't save your profile details. Please try again.");
    } finally {
      this._savingDetails = false;
    }
  }

  #renderPhoto(): TemplateResult {
    const inputId = `${this.#id}-photo`;
    const hintId = `${this.#id}-photo-hint`;

    return html`
      <div class="dc-profile-details-editor__photo">
        <img
          class="dc-profile-details-editor__avatar"
          src=${this._avatarUrl}
          alt="Your profile photo"
          width="96"
          height="96"
        />
        <div class="dc-profile-details-editor__photo-controls">
          <div class="dc-profile-details-editor__photo-actions">
            <input
              id=${inputId}
              class="sr-only"
              type="file"
              accept="image/gif,image/jpeg,image/png,image/webp"
              aria-describedby=${hintId}
              aria-busy=${this._savingPhoto ? "true" : "false"}
              @change=${this.#onPhotoChange}
            />
            <label class="btn" for=${inputId}>${iconUpload}<span>Upload photo</span></label>
            ${this._hasCustomAvatar
              ? html`<button class="link-action dc-profile-details-editor__use-github-photo" type="button" @click=${this.#useGitHubPhoto}>
                  Use GitHub photo
                </button>`
              : ""}
          </div>
          <p id=${hintId} class="dc-profile-details-editor__hint">
            GIF, JPEG, PNG, or WEBP, up to ${MAX_AVATAR_MB}MB.
            ${this._hasCustomAvatar ? "" : "You're using your GitHub photo."}
          </p>
          <p class="dc-profile-details-editor__status" role="status" aria-live="polite">${this._photoStatus}</p>
          ${this._photoError
            ? html`<p class="dc-profile-details-editor__error" role="alert">${this._photoError}</p>`
            : ""}
        </div>
      </div>
    `;
  }

  #renderField(field: FieldConfig): TemplateResult {
    const id = this.#fieldId(field.key);
    const draft = this._drafts[field.key];
    const invalid = field.key === "displayName" && this._nameInvalid;
    const describedBy = `${id}-hint ${id}-count${invalid ? ` ${id}-error` : ""}`;
    const onInput = (event: Event) => this.#onInput(field.key, event);

    return html`
      <div class="dc-form-field">
        <label for=${id}>${field.label}</label>
        ${field.multiline
          ? html`<textarea
              id=${id}
              rows="4"
              maxlength=${field.maxLength}
              ?required=${field.required}
              aria-invalid=${invalid ? "true" : "false"}
              aria-describedby=${describedBy}
              .value=${draft}
              @input=${onInput}
            ></textarea>`
          : html`<input
              id=${id}
              type="text"
              maxlength=${field.maxLength}
              ?required=${field.required}
              aria-invalid=${invalid ? "true" : "false"}
              aria-describedby=${describedBy}
              .value=${draft}
              @input=${onInput}
            />`}
        ${invalid
          ? html`<p id="${id}-error" class="dc-profile-details-editor__error" role="alert">${EMPTY_NAME_MESSAGE}</p>`
          : ""}
        <div class="dc-profile-details-editor__field-footer">
          <p id="${id}-hint" class="dc-profile-details-editor__hint">${field.hint}</p>
          <p
            id="${id}-count"
            class="dc-profile-details-editor__count ${draft.length >= field.maxLength
              ? "dc-profile-details-editor__count--limit"
              : ""}"
          >
            ${draft.length}/${field.maxLength}
          </p>
        </div>
      </div>
    `;
  }

  #renderAddress(): TemplateResult {
    if (!this.#hasAddress) return html``;
    const inputId = `${this.#id}-address`;
    const hintId = `${inputId}-hint`;
    const errorId = `${inputId}-error`;

    return html`
      ${this._slugNeedsChoosing
        ? html`<p class="dc-profile-address-editor__notice">
            Another member already uses your GitHub name as their profile address, so for now yours is the one below.
            Please choose your own, or keep this one by saving. If you think that address should be yours, get in touch
            with us.
          </p>`
        : ""}
      <div class="dc-form-field">
        ${this.#isEditingSlug ? "" : this.#renderAddressSummary()}
        ${this.#isEditingSlug ? this.#renderAddressField(inputId, hintId, errorId) : ""}
      </div>
    `;
  }

  #renderAddressSummary(): TemplateResult {
    return html`
      <span class="dc-profile-address-editor__label">Profile address</span>
      <div class="dc-profile-address-editor__row">
        <span class="dc-profile-address-editor__current">${this.#slugUrl(this._savedSlug)}</span>
        <button
          id="${this.#id}-change-address"
          class="link-action"
          type="button"
          @click=${this.#startEditingSlug}
        >
          Change address
        </button>
      </div>
    `;
  }

  #renderAddressField(inputId: string, hintId: string, errorId: string): TemplateResult {
    return html`
        <label for=${inputId}>Profile address</label>
        <div class="dc-profile-address-editor__row">
          <span class="dc-profile-address-editor__prefix" aria-hidden="true">${this.addressBaseUrl}</span>
          <input
            id=${inputId}
            type="text"
            autocomplete="off"
            autocapitalize="none"
            spellcheck="false"
            maxlength=${MAX_SLUG_LENGTH}
            required
            aria-invalid=${this._slugInvalid ? "true" : "false"}
            aria-describedby=${hintId}${this._slugInvalid ? ` ${errorId}` : ""}
            .value=${this._slugDraft}
            @input=${this.#onSlugInput}
          />
        </div>
        ${this._slugInvalid
          ? html`<p id=${errorId} class="dc-profile-details-editor__error" role="alert">${INVALID_SLUG_MESSAGE}</p>`
          : ""}
        <p id=${hintId} class="dc-profile-details-editor__hint">
          The last part of your profile's link: letters, numbers and hyphens. It starts as your GitHub name, and links
          with your GitHub name always lead to your profile. An address you move away from is free for anyone to take.
        </p>
        ${this._slugNeedsChoosing
          ? ""
          : html`<button class="link-action" type="button" @click=${this.#cancelEditingSlug}>Cancel</button>`}
    `;
  }

  #renderForm(): TemplateResult {
    return html`
      <form class="dc-profile-details-editor__form" novalidate @submit=${this.#save}>
        ${this.#renderAddress()} ${FIELDS.map((field) => this.#renderField(field))}
        <div class="dc-profile-details-editor__actions">
          <button class="btn is-blue" type="submit" ?disabled=${this._savingDetails || this._nameInvalid || this._slugInvalid}>Save</button>
          <p class="dc-profile-details-editor__save-status" role="status" aria-live="polite">
            ${this._statusMessage}
            ${this._showProfileLink && this.profileUrl
              ? html`<a
                  class="dc-profile-details-editor__profile-link no-link-animation"
                  href=${this.profileUrl}
                  target="_blank"
                  rel="noopener noreferrer"
                  >View your profile</a
                >`
              : ""}
          </p>
        </div>
        ${this._detailsError
          ? html`<p class="dc-profile-details-editor__error" role="alert">${this._detailsError}</p>`
          : ""}
      </form>
    `;
  }

  render(): TemplateResult {
    return html`
      <div class="dc-profile-details-editor">
        ${this.#renderPhoto()} ${this.#renderForm()}
      </div>
    `;
  }
}

declare global {
  interface HTMLElementTagNameMap {
    [elementName]: ProfileDetailsEditorElement;
  }
}
