import { LitElement, html, type TemplateResult } from "lit";
import { customElement, property, state } from "lit/decorators.js";
import {
  ProfileOnboardingService,
  PROFILE_ADDRESS_CHANGED_EVENT,
  type ProfileAddressChangedDetail,
} from "../../services/profile-onboarding.service.js";

const elementName = "dc-profile-visibility-toggle";

let instanceCount = 0;

/**
 * A "Show my profile" switch on the Account page. Profiles start hidden, so only the owner
 * can see them until this is switched on. The switch moves as soon as it is clicked and
 * moves back if saving fails. The text explaining who can see the profile, and the profile
 * link below it, follow the switch so they never describe the old state.
 *
 * When the tenant has a profile directory (directory-url), a second switch, "List me in the community directory", lets
 * a member with a public profile stay out of the directory, the site search and the community activity feed. It is on by default and only changes
 * where people can find the profile: it stays public. A hidden profile is never listed, whatever this switch says.
 */
@customElement(elementName)
export class ProfileVisibilityToggleElement extends LitElement {
  /** The stored state when the page rendered. */
  @property({ type: Boolean, attribute: "profile-visible" })
  profileVisible = false;

  /** The member's public profile URL, shown below the switch. Nothing is shown when empty. */
  @property({ attribute: "profile-url" })
  profileUrl = "";

  /**
   * Whether the member wants to be listed in the profile directory, as stored when the page rendered. False unless the
   * attribute is there: Razor leaves a boolean attribute out when its value is false, so a default of true would show a
   * member who opted out as listed again after a reload.
   */
  @property({ type: Boolean, attribute: "listed-in-directory" })
  listedInDirectory = false;

  /** The tenant's profile directory page. Without it, the directory switch isn't shown. */
  @property({ attribute: "directory-url" })
  directoryUrl = "";

  @state()
  private _visible = false;

  @state()
  private _listed = false;

  @state()
  private _savingListing = false;

  @state()
  private _saving = false;

  @state()
  private _statusMessage = "";

  @state()
  private _errorMessage = "";

  readonly #inputId = `${elementName}-input-${++instanceCount}`;
  readonly #hintId = `${elementName}-hint-${instanceCount}`;
  readonly #listingInputId = `${elementName}-listing-input-${instanceCount}`;
  readonly #listingHintId = `${elementName}-listing-hint-${instanceCount}`;

  // Render in light DOM so the site's existing styles apply without duplication.
  protected createRenderRoot() {
    return this;
  }

  // The member changed their profile address (the address field in dc-profile-details-editor): link to the new one.
  readonly #onAddressChanged = (event: Event) => {
    this.profileUrl = (event as CustomEvent<ProfileAddressChangedDetail>).detail.url;
  };

  connectedCallback() {
    super.connectedCallback();
    window.addEventListener(PROFILE_ADDRESS_CHANGED_EVENT, this.#onAddressChanged);
    this._visible = this.profileVisible;
    this._listed = this.listedInDirectory;
  }
  disconnectedCallback() {
    super.disconnectedCallback();
    window.removeEventListener(PROFILE_ADDRESS_CHANGED_EVENT, this.#onAddressChanged);
  }


  async #onChange(event: Event) {
    const input = event.target as HTMLInputElement;

    // Ignore further clicks while a save is in flight. The input is not disabled, so a
    // keyboard user keeps focus on it.
    if (this._saving) {
      input.checked = this._visible;
      return;
    }

    const previous = this._visible;
    const next = input.checked;

    this._visible = next;
    this._saving = true;
    this._errorMessage = "";
    this._statusMessage = "";

    try {
      await ProfileOnboardingService.setProfileVisible(next);
      this._statusMessage = next ? "Your profile is now visible." : "Your profile is now hidden.";
    } catch (error) {
      this._visible = previous;
      input.checked = previous;
      this._errorMessage =
        error instanceof Error && error.message
          ? error.message
          : "Couldn't save this change. Please try again.";
    } finally {
      this._saving = false;
    }
  }

  async #onListingChange(event: Event) {
    const input = event.target as HTMLInputElement;
    if (this._savingListing) {
      input.checked = this._listed;
      return;
    }

    const previous = this._listed;
    const next = input.checked;

    this._listed = next;
    this._savingListing = true;
    this._errorMessage = "";
    this._statusMessage = "";

    try {
      await ProfileOnboardingService.setListedInDirectory(next);
      this._statusMessage = next
        ? "Your profile is now listed in the community directory, site search and activity feed."
        : "Your profile is no longer listed in the community directory, site search or activity feed.";
    } catch (error) {
      this._listed = previous;
      input.checked = previous;
      this._errorMessage =
        error instanceof Error && error.message
          ? error.message
          : "Couldn't save this change. Please try again.";
    } finally {
      this._savingListing = false;
    }
  }

  #renderListing(): TemplateResult | string {
    if (!this.directoryUrl) return "";

    const hint = !this._visible
      ? "Your profile is hidden, so it isn't in the directory either. This choice applies once you show your profile."
      : this._listed
        ? html`People can find you in the <a href=${this.directoryUrl}>community directory</a>, the site search and the activity feed.`
        : "You're not in the community directory, the site search or the activity feed. Your profile is still public: anyone with the link can see it.";

    return html`
      <label class="dc-profile-visibility-toggle__label dc-profile-visibility-toggle__label--listing" for=${this.#listingInputId}>
        <input
          id=${this.#listingInputId}
          class="dc-profile-visibility-toggle__input"
          type="checkbox"
          role="switch"
          data-directory-listing
          aria-describedby=${this.#listingHintId}
          .checked=${this._listed}
          aria-busy=${this._savingListing ? "true" : "false"}
          @change=${this.#onListingChange}
        />
        <span class="dc-profile-visibility-toggle__track" aria-hidden="true"></span>
        <span class="dc-profile-visibility-toggle__text">List me in the community directory</span>
      </label>
      <p id=${this.#listingHintId} class="dc-profile-visibility-toggle__hint">${hint}</p>
    `;
  }

  render(): TemplateResult {
    return html`
      <div class="dc-profile-visibility-toggle">
        <label class="dc-profile-visibility-toggle__label" for=${this.#inputId}>
          <input
            id=${this.#inputId}
            class="dc-profile-visibility-toggle__input"
            type="checkbox"
            role="switch"
            aria-describedby=${this.#hintId}
            .checked=${this._visible}
            aria-busy=${this._saving ? "true" : "false"}
            @change=${this.#onChange}
          />
          <span class="dc-profile-visibility-toggle__track" aria-hidden="true"></span>
          <span class="dc-profile-visibility-toggle__text">Show my profile</span>
        </label>
        <p id=${this.#hintId} class="dc-profile-visibility-toggle__hint">
          ${this._visible
            ? "Your profile is public. This is where the rest of the community finds you."
            : "Your profile is hidden. Only you can see this page; the rest of the community can't find you until you turn on Show my profile. Turning it on makes it public, so anyone in the world can see it, not just you."}
        </p>
        ${this.profileUrl
          ? html`<p class="dc-profile-visibility-toggle__url-label">
                ${this._visible ? "Your public profile link:" : "Only you can see this link for now:"}
              </p>
              <a
                class="account-page__profile-url no-link-animation"
                href=${this.profileUrl}
                target="_blank"
                rel="noopener noreferrer"
                >${this.profileUrl}</a
              >`
          : ""}
        ${this.#renderListing()}
        <p class="dc-profile-visibility-toggle__status" role="status" aria-live="polite">${this._statusMessage}</p>
        ${this._errorMessage
          ? html`<p class="dc-profile-visibility-toggle__error" role="alert">${this._errorMessage}</p>`
          : ""}
      </div>
    `;
  }
}

declare global {
  interface HTMLElementTagNameMap {
    [elementName]: ProfileVisibilityToggleElement;
  }
}
