import { LitElement, html, type TemplateResult } from "lit";
import { customElement, property, state } from "lit/decorators.js";
import { ProfileOnboardingService } from "../../services/profile-onboarding.service.js";

const elementName = "dc-account-delete";

let instanceCount = 0;

/**
 * True when what the member typed is their GitHub username: compared without case, ignoring spaces around it and a
 * leading "@". The same rule as the server's (AccountDeletionService.ConfirmationMatches).
 */
export function confirmationMatches(typed: string, handle: string): boolean {
  const confirmation = typed.trim().replace(/^@/, "").trim();
  return confirmation !== "" && handle.trim() !== "" && confirmation.toLowerCase() === handle.trim().toLowerCase();
}

/**
 * The account page's "Delete account" form. The member types their GitHub username to confirm; the button is unavailable
 * (`aria-disabled`, so it stays focusable and a press explains why) until it matches. On success the member has been signed out by the server and is sent to the site's home page
 * (replacing the account page in the history, as it no longer exists for them). On failure the message says what
 * happened and nothing was deleted, so they can try again.
 *
 * What is removed is explained in the server-rendered panel around this element.
 */
@customElement(elementName)
export class AccountDeleteElement extends LitElement {
  /** The member's GitHub username, which they type to confirm. */
  @property()
  handle = "";

  /** Where to go once the account is deleted: the home page of this site. */
  @property({ attribute: "home-url" })
  homeUrl = "/";

  @state()
  private _typed = "";

  /** True once the member has left the field with something that doesn't match, until it matches. */
  @state()
  private _invalid = false;

  @state()
  private _deleting = false;

  @state()
  private _statusMessage = "";

  @state()
  private _errorMessage = "";

  /** Goes to a page without leaving this one in the history. Replaceable in tests. */
  navigate: (url: string) => void = (url) => window.location.replace(url);

  readonly #inputId = `${elementName}-input-${++instanceCount}`;
  readonly #hintId = `${elementName}-hint-${instanceCount}`;
  readonly #errorId = `${elementName}-error-${instanceCount}`;

  // Render in light DOM so the site's existing styles apply without duplication.
  protected createRenderRoot() {
    return this;
  }

  get #matches(): boolean {
    return confirmationMatches(this._typed, this.handle);
  }

  #onInput(event: Event) {
    this._typed = (event.target as HTMLInputElement).value;
    if (this.#matches) this._invalid = false;
    this._errorMessage = "";
  }

  #onBlur() {
    this._invalid = this._typed.trim() !== "" && !this.#matches;
  }

  async #onSubmit(event: Event) {
    event.preventDefault();
    if (this._deleting) return;
    if (!this.#matches) {
      this._invalid = true;
      this.querySelector<HTMLInputElement>(`#${this.#inputId}`)?.focus();
      return;
    }

    this._deleting = true;
    this._errorMessage = "";
    this._statusMessage = "Deleting your account…";

    try {
      await ProfileOnboardingService.deleteAccount(this._typed);
      this._statusMessage = "Your account has been deleted. Taking you to the home page…";
      this.navigate(this.homeUrl || "/");
    } catch (error) {
      this._deleting = false;
      this._statusMessage = "";
      this._errorMessage =
        error instanceof Error && error.message
          ? error.message
          : "We couldn't delete your account. Nothing was removed, so please try again.";
    }
  }

  render(): TemplateResult {
    const describedBy = `${this.#hintId}${this._invalid ? ` ${this.#errorId}` : ""}`;

    return html`
      <form class="dc-account-delete" novalidate @submit=${this.#onSubmit}>
        <div class="dc-form-field">
          <label for=${this.#inputId}>Type your GitHub username to confirm</label>
          <input
            id=${this.#inputId}
            type="text"
            autocomplete="off"
            autocapitalize="off"
            spellcheck="false"
            required
            aria-invalid=${this._invalid ? "true" : "false"}
            aria-describedby=${describedBy}
            .value=${this._typed}
            ?readonly=${this._deleting}
            @input=${this.#onInput}
            @blur=${this.#onBlur}
          />
        </div>
        <p id=${this.#hintId} class="dc-account-delete__hint">
          Your GitHub username is <strong>${this.handle}</strong>. The button works once it matches.
        </p>
        ${this._invalid
          ? html`<p id=${this.#errorId} class="dc-account-delete__error" role="alert">
              ${this._typed.trim() ? "That isn't your GitHub username." : "Your GitHub username is needed."} Type
              <strong>${this.handle}</strong> to confirm.
            </p>`
          : ""}
        <div class="dc-account-delete__actions">
          <button
            class="btn dc-account-delete__confirm"
            type="submit"
            aria-disabled=${!this.#matches || this._deleting ? "true" : "false"}
            aria-busy=${this._deleting ? "true" : "false"}
          >
            Delete my account
          </button>
          <p class="dc-account-delete__status" role="status" aria-live="polite">${this._statusMessage}</p>
        </div>
        ${this._errorMessage ? html`<p class="dc-account-delete__error" role="alert">${this._errorMessage}</p>` : ""}
      </form>
    `;
  }
}

declare global {
  interface HTMLElementTagNameMap {
    [elementName]: AccountDeleteElement;
  }
}
