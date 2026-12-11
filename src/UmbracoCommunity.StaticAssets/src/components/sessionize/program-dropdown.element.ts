import { LitElement, css, html, nothing } from "lit";
import { customElement, property, state } from "lit/decorators.js";

export interface ProgramDropdownOption {
  value: string;
  label: string;
  prefix?: string;
  suffix?: string;
}

export interface ProgramDropdownChangeDetail {
  selected: string[];
}

const elementName = "dc-program-dropdown";

let idCounter = 0;

@customElement(elementName)
export class ProgramDropdownElement extends LitElement {
  @property({ type: String }) heading = "";
  @property({ type: String, attribute: "trigger-text" }) triggerText = "";
  @property({ type: Boolean }) multiple = false;
  @property({ type: Boolean, reflect: true }) inline = false;
  @property({ type: Boolean, reflect: true }) active = false;
  @property({ type: String }) align: "start" | "end" = "start";
  @property({ type: String, attribute: "all-label" }) allLabel = "";
  @property({ type: String, attribute: "clear-label" }) clearLabel = "Clear";
  @property({ type: Array }) options: ProgramDropdownOption[] = [];
  @property({ type: Array }) selected: string[] = [];

  @state() private _open = false;

  #id = `dc-program-dropdown-${++idCounter}`;

  disconnectedCallback() {
    super.disconnectedCallback();
    document.removeEventListener("pointerdown", this.#onOutside, true);
  }

  #onOutside = (e: Event) => {
    if (!e.composedPath().includes(this)) this.#close(false);
  };

  #toggle() {
    this._open ? this.#close(false) : this.#openPanel();
  }

  #openPanel() {
    this._open = true;
    document.addEventListener("pointerdown", this.#onOutside, true);
    this.updateComplete.then(() => {
      const target = this.renderRoot.querySelector<HTMLElement>(
        "input:checked, input"
      );
      target?.focus();
    });
  }

  #close(returnFocus: boolean) {
    if (!this._open) return;
    this._open = false;
    document.removeEventListener("pointerdown", this.#onOutside, true);
    if (returnFocus) {
      this.renderRoot.querySelector<HTMLElement>(".trigger")?.focus();
    }
  }

  #onKeydown(e: KeyboardEvent) {
    if (e.key === "Escape" && this._open) {
      e.stopPropagation();
      this.#close(true);
    }
  }

  #onFocusout(e: FocusEvent) {
    const next = e.relatedTarget as Node | null;
    if (this._open && next && !this.contains(next) && !this.renderRoot.contains(next)) {
      this.#close(false);
    }
  }

  #emit(selected: string[]) {
    this.selected = selected;
    this.dispatchEvent(
      new CustomEvent<ProgramDropdownChangeDetail>("dropdown-change", {
        detail: { selected },
        bubbles: true,
        composed: true,
      })
    );
  }

  #onToggleOption(value: string, checked: boolean) {
    if (this.multiple) {
      this.#emit(
        checked
          ? [...this.selected.filter((v) => v !== value), value]
          : this.selected.filter((v) => v !== value)
      );
    } else {
      this.#emit(value === "" ? [] : [value]);
      this.#close(true);
    }
  }

  #isSelected(value: string) {
    return value === ""
      ? this.selected.length === 0
      : this.selected.includes(value);
  }

  #renderOption(option: ProgramDropdownOption, name: string) {
    const checked = this.#isSelected(option.value);
    return html`
      <li>
        <label class="option ${checked ? "is-selected" : ""}">
          <input
            type=${this.multiple ? "checkbox" : "radio"}
            name=${name}
            .checked=${checked}
            @change=${(e: Event) =>
              this.#onToggleOption(
                option.value,
                (e.target as HTMLInputElement).checked
              )}
          />
          <span class="mark" aria-hidden="true"></span>
          ${option.prefix
            ? html`<span class="prefix">${option.prefix}</span>`
            : nothing}
          <span class="label">${option.label}</span>
          ${option.suffix
            ? html`<span class="suffix">${option.suffix}</span>`
            : nothing}
        </label>
      </li>
    `;
  }

  render() {
    const count = this.multiple ? this.selected.length : 0;
    const allOption: ProgramDropdownOption | null =
      !this.multiple && this.allLabel ? { value: "", label: this.allLabel } : null;
    const name = `${this.#id}-group`;

    return html`
      <button
        type="button"
        class="trigger ${count > 0 ? "has-value" : ""}"
        aria-expanded=${this._open}
        aria-controls="${this.#id}-panel"
        @click=${() => this.#toggle()}
      >
        <slot name="icon"></slot>
        <span class="trigger-text">${this.triggerText}</span>
        ${count > 0
          ? html`<span class="count" aria-label="${count} selected">${count}</span>`
          : nothing}
        <svg class="chevron" viewBox="0 0 12 8" width="10" height="7" aria-hidden="true">
          <path d="M1 1.5 6 6.5l5-5" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" />
        </svg>
      </button>
      ${this._open
        ? html`
            <div
              id="${this.#id}-panel"
              class="panel align-${this.align}"
              role="group"
              aria-label=${this.heading}
              @keydown=${(e: KeyboardEvent) => this.#onKeydown(e)}
              @focusout=${(e: FocusEvent) => this.#onFocusout(e)}
            >
              ${this.heading
                ? html`<p class="heading" aria-hidden="true">${this.heading}</p>`
                : nothing}
              <ul class="options">
                ${allOption ? this.#renderOption(allOption, name) : nothing}
                ${this.options.map((o) => this.#renderOption(o, name))}
              </ul>
              ${this.multiple
                ? html`
                    <div class="footer">
                      <button
                        type="button"
                        class="link"
                        ?disabled=${count === 0}
                        @click=${() => this.#emit([])}
                      >
                        ${this.clearLabel}
                      </button>
                      <button type="button" class="done" @click=${() => this.#close(true)}>
                        Done
                      </button>
                    </div>
                  `
                : nothing}
            </div>
          `
        : nothing}
    `;
  }

  static styles = css`
    :host {
      position: relative;
      display: inline-block;
    }

    .trigger {
      display: inline-flex;
      align-items: center;
      gap: 0.5rem;
      min-height: 2.5rem;
      padding: 0.4rem 0.9rem;
      border: 1px solid color-mix(in srgb, currentColor 35%, transparent);
      border-radius: var(--radius-pill, 999px);
      background: transparent;
      color: inherit;
      font: inherit;
      font-size: 0.9rem;
      font-weight: 500;
      white-space: nowrap;
      cursor: pointer;
      transition: background-color 0.15s ease, border-color 0.15s ease;
    }

    .trigger:hover,
    .trigger[aria-expanded="true"] {
      background: color-mix(in srgb, currentColor 12%, transparent);
      border-color: color-mix(in srgb, currentColor 70%, transparent);
    }

    :host(:not([inline])[active]) .trigger {
      background: var(--color-white, #fff);
      border-color: var(--color-white, #fff);
      color: var(--color-blue, #283a97);
    }

    :host(:not([inline])) .trigger.has-value {
      border-color: var(--color-white, #fff);
    }

    :host(:not([inline])) .count {
      background: var(--color-white, #fff);
    }

    .trigger:focus-visible,
    .option:has(input:focus-visible),
    .link:focus-visible,
    .done:focus-visible {
      outline: 2px solid var(--color-pink, #f5c1bc);
      outline-offset: 2px;
    }

    .count {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      min-width: 1.25rem;
      height: 1.25rem;
      padding: 0 0.3rem;
      border-radius: var(--radius-pill, 999px);
      background: var(--color-pink, #f5c1bc);
      color: var(--color-blue, #283a97);
      font-size: 0.75rem;
      font-weight: 700;
      line-height: 1;
    }

    .chevron {
      flex-shrink: 0;
      transition: transform 0.15s ease;
    }

    .trigger[aria-expanded="true"] .chevron {
      transform: rotate(180deg);
    }

    ::slotted(svg) {
      flex-shrink: 0;
      width: 1.1rem;
      height: 1.1rem;
    }

    .panel {
      position: absolute;
      top: calc(100% + 0.5rem);
      z-index: 60;
      min-width: 15rem;
      max-width: min(22rem, 90vw);
      padding: 1rem;
      border-radius: var(--radius-card, 16px);
      background: var(--color-white, #fff);
      color: var(--color-dark, #1b264f);
      box-shadow: 0 12px 32px rgba(10, 20, 60, 0.28);
      text-align: left;
    }

    :host([inline]) {
      display: block;
    }

    :host([inline]) .trigger {
      display: flex;
      width: 100%;
      justify-content: space-between;
      border-color: rgba(27, 38, 79, 0.25);
      color: var(--color-dark, #1b264f);
    }

    :host([inline]) .trigger:hover,
    :host([inline]) .trigger[aria-expanded="true"] {
      background: rgba(27, 38, 79, 0.06);
      border-color: var(--color-blue, #283a97);
    }

    :host([inline]) .panel {
      position: static;
      max-width: none;
      margin-top: 0.5rem;
      border: 1px solid rgba(27, 38, 79, 0.15);
      box-shadow: none;
    }

    .align-start {
      left: 0;
    }

    .align-end {
      right: 0;
    }

    .heading {
      margin: 0 0 0.5rem;
      font-size: 0.7rem;
      font-weight: 700;
      letter-spacing: 0.08em;
      text-transform: uppercase;
      color: var(--color-grey-dark, #6b7280);
    }

    .options {
      list-style: none;
      margin: 0;
      padding: 0;
      max-height: 18rem;
      overflow-y: auto;
    }

    .option {
      display: flex;
      align-items: center;
      gap: 0.6rem;
      padding: 0.55rem 0.5rem;
      border-radius: 8px;
      cursor: pointer;
      font-size: 0.95rem;
    }

    .option:hover {
      background: var(--color-grey-light, #f2f2f4);
    }

    .option.is-selected {
      font-weight: 600;
    }

    .option input {
      position: absolute;
      opacity: 0;
      pointer-events: none;
    }

    .mark {
      flex-shrink: 0;
      width: 1.1rem;
      height: 1.1rem;
      border: 1.5px solid var(--color-grey-dark, #6b7280);
      border-radius: 4px;
      display: inline-flex;
      align-items: center;
      justify-content: center;
    }

    .option:has(input[type="radio"]) .mark {
      border: 0;
      border-radius: 0;
    }

    .option:has(input:checked) .mark {
      background: var(--color-blue, #283a97);
      border-color: var(--color-blue, #283a97);
    }

    .option:has(input[type="radio"]:checked) .mark {
      background: none;
    }

    .option:has(input:checked) .mark::after {
      content: "";
      width: 0.3rem;
      height: 0.6rem;
      margin-top: -0.15rem;
      border: solid var(--color-white, #fff);
      border-width: 0 2px 2px 0;
      transform: rotate(45deg);
    }

    .option:has(input[type="radio"]:checked) .mark::after {
      border-color: var(--color-blue, #283a97);
    }

    .option:has(input[type="radio"]:not(:checked)) .mark::after {
      content: none;
    }

    .prefix {
      min-width: 2.4rem;
      font-weight: 700;
      font-size: 0.8rem;
      color: var(--color-blue, #283a97);
    }

    .label {
      flex: 1;
    }

    .suffix {
      font-size: 0.8rem;
      color: var(--color-grey-dark, #6b7280);
      white-space: nowrap;
    }

    .footer {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 1rem;
      margin-top: 0.75rem;
      padding-top: 0.75rem;
      border-top: 1px solid var(--color-grey-light, #e5e7eb);
    }

    .link {
      padding: 0.25rem;
      border: 0;
      background: none;
      color: var(--color-blue, #283a97);
      font: inherit;
      font-size: 0.9rem;
      font-weight: 600;
      text-decoration: underline;
      cursor: pointer;
    }

    .link:disabled {
      opacity: 0.4;
      cursor: default;
      text-decoration: none;
    }

    .done {
      padding: 0.5rem 1.25rem;
      border: 0;
      border-radius: var(--radius-pill, 999px);
      background: var(--color-blue, #283a97);
      color: var(--color-white, #fff);
      font: inherit;
      font-size: 0.9rem;
      font-weight: 600;
      cursor: pointer;
    }
  `;
}

declare global {
  interface HTMLElementTagNameMap {
    [elementName]: ProgramDropdownElement;
  }
}
