import { LitElement, html, nothing, type TemplateResult } from "lit";
import { customElement, state } from "lit/decorators.js";
import { classMap } from "lit/directives/class-map.js";
import {
  HIGHLIGHT_SECTION_KEYS,
  isHighlight,
  itemIconKey,
  MAX_HIGHLIGHTED_ITEMS,
  MAX_PIN_REASON_LENGTH,
  MAX_PINNED_ITEMS,
  PACKAGE_HIGHLIGHT_RELEASES,
  ProfileDisplayService,
  type ProfileDisplayChoices,
  type ProfileHighlightChoices,
  type ProfileDisplayItem,
  type ProfileDisplaySection,
  type ProfilePin,
} from "../../services/profile-display.service.js";
import { iconEye, iconEyeOff, iconMinus, iconPin, iconPlus, iconX } from "../../svg/lucide-icons.js";
import { profileKindIcon } from "../../svg/profile-kind-icons.js";
import { moveItem, renderMoveButtons, SortableDragController } from "../sortable/sortable-list.js";
import { formatTimelineMonth, renderProfileTimelineEntry } from "./profile-timeline-entry.js";

const elementName = "dc-profile-display-editor";

/** How many timeline entries a page shows. Matches ProfileTimeline.PageSize. */
export const TIMELINE_PAGE_SIZE = 30;

const emptyChoices = (): ProfileDisplayChoices => ({
  hiddenSections: [],
  hiddenItemIds: [],
  pins: [],
});

const defaultHighlights = (): ProfileHighlightChoices => ({ sections: null, itemIds: [] });

/** A box the member can tick for their highlights: a section, or a package's first and major releases. */
interface HighlightOption {
  key: string;
  label: string;
}

/** An item with the section it is in. */
interface TimelineItem {
  item: ProfileDisplayItem;
  section: ProfileDisplaySection;
}

/** A month heading with its items, as the profile's timeline groups them. */
interface TimelineMonth {
  key: string;
  label: string;
  items: TimelineItem[];
}

let instanceCount = 0;

const typeFilter = (scope: HTMLElement) => scope.querySelector<HTMLSelectElement>("[data-timeline-type]");

/**
 * Lets the member choose what the activity sections of their profile show: switch whole sections off, hide single
 * items, and pin up to three items to the Featured block with a short note on why, in an order they choose (drag the
 * handle, or use the up and down buttons). The items are listed as the profile's timeline shows them
 * (newest first, by month, with the same icons, cards and meta lines), filtered by type and a page at a time, with the
 * same numbered pager. They are the member's full history, older activity included (see ProfileHistory), so anything
 * in it can be hidden, pinned or added to the highlights.
 * The member can also choose what the timeline's Highlights view is made of: tick sections (or go back to the default),
 * and add single items with "Add to highlights" (see ProfileHighlights). The Highlights view here follows the choices
 * straight away.
 * Every change shows straight away and is saved in the background, in the order it was made; if saving fails, the
 * editor goes back to what was last saved.
 */
@customElement(elementName)
export class ProfileDisplayEditorElement extends LitElement {
  @state()
  private _sections: ProfileDisplaySection[] = [];

  @state()
  private _choices: ProfileDisplayChoices = emptyChoices();

  @state()
  private _loading = true;

  @state()
  private _saving = false;

  @state()
  private _statusMessage = "";

  @state()
  private _errorMessage = "";

  /** Reason text as typed, per pinned item, until it is saved. */
  @state()
  private _reasonDrafts: Record<string, string> = {};

  /** The timeline's type filter: a section key, or "" for the highlights. */
  @state()
  private _type = "";

  /** The timeline page shown, from 1. */
  @state()
  private _page = 1;

  /** True while the member's older activity is still being fetched: only the usual items are listed. */
  @state()
  private _loadingOlderActivity = false;

  /** What the highlights are made of. */
  @state()
  private _highlights: ProfileHighlightChoices = defaultHighlights();

  /** The keys the default highlights amount to, as the server says. */
  #defaultHighlightSections: string[] = [];

  /** The choices as the server last stored them. */
  #stored: ProfileDisplayChoices = emptyChoices();
  #saveQueue: Promise<void> = Promise.resolve();
  #pendingSaves = 0;

  /** The highlight choices as the server last stored them, saved one after another like the other choices. */
  #storedHighlights: ProfileHighlightChoices = defaultHighlights();
  #highlightsQueue: Promise<void> = Promise.resolve();
  #pendingHighlightSaves = 0;

  readonly #idPrefix = `${elementName}-${++instanceCount}`;

  readonly #drag = new SortableDragController<string>(this, (id, targetId, after) => void this.#moveTo(id, targetId, after));

  // Render in light DOM so the site's existing styles apply without duplication.
  protected createRenderRoot() {
    return this;
  }

  connectedCallback() {
    super.connectedCallback();
    void this.#load();
  }

  async #load() {
    this._loading = true;
    try {
      const display = await ProfileDisplayService.load();
      this._sections = display.sections;
      this._choices = display.choices;
      this._loadingOlderActivity = display.isLoadingOlderActivity === true;
      this.#stored = this._choices;
      // An older response has no highlights: the default.
      this._highlights = display.highlights
        ? { sections: display.highlights.sections, itemIds: display.highlights.itemIds }
        : defaultHighlights();
      this.#storedHighlights = this._highlights;
      this.#defaultHighlightSections = display.highlights?.defaultSections ?? [];
    } catch (error) {
      this._errorMessage = error instanceof Error && error.message ? error.message : "Couldn't load your activity.";
    } finally {
      this._loading = false;
    }
  }

  #findItem(id: string): TimelineItem | undefined {
    for (const section of this._sections) {
      const item = section.items.find((i) => i.id === id);
      if (item) return { item, section };
    }
    return undefined;
  }

  #isPinned(id: string): boolean {
    return this._choices.pins.some((p) => p.id === id);
  }

  /** Applies a change straight away, then saves the latest choices once earlier saves have finished. */
  #update(change: (choices: ProfileDisplayChoices) => ProfileDisplayChoices, successMessage: string): Promise<void> {
    this._choices = change(this._choices);
    this._statusMessage = "";
    this._errorMessage = "";
    this.#pendingSaves++;
    this._saving = true;
    this.#saveQueue = this.#saveQueue.then(() => this.#persist(successMessage));
    return this.#saveQueue;
  }

  async #persist(successMessage: string) {
    try {
      const stored = await ProfileDisplayService.save(this._choices);
      this.#stored = stored;
      // Later changes are still waiting to be saved; keep showing them.
      if (this.#pendingSaves === 1) {
        this._choices = stored;
      }
      this._statusMessage = successMessage;
    } catch (error) {
      this._choices = this.#stored;
      this._reasonDrafts = {};
      this._statusMessage = "";
      this._errorMessage =
        error instanceof Error && error.message ? error.message : "Couldn't save this change. Please try again.";
    } finally {
      this.#pendingSaves--;
      this._saving = this.#pendingSaves > 0;
    }
  }

  /** Applies a highlights change straight away, then saves it once earlier highlight saves have finished. */
  #updateHighlights(change: (highlights: ProfileHighlightChoices) => ProfileHighlightChoices, successMessage: string): Promise<void> {
    this._highlights = change(this._highlights);
    this._statusMessage = "";
    this._errorMessage = "";
    this.#pendingHighlightSaves++;
    this._saving = true;
    this.#highlightsQueue = this.#highlightsQueue.then(() => this.#persistHighlights(successMessage));
    return this.#highlightsQueue;
  }

  async #persistHighlights(successMessage: string) {
    try {
      const stored = await ProfileDisplayService.saveHighlights(this._highlights);
      this.#storedHighlights = { sections: stored.sections, itemIds: stored.itemIds };
      if (stored.defaultSections?.length) this.#defaultHighlightSections = stored.defaultSections;
      // Later changes are still waiting to be saved; keep showing them.
      if (this.#pendingHighlightSaves === 1) {
        this._highlights = this.#storedHighlights;
      }
      this._statusMessage = successMessage;
    } catch (error) {
      this._highlights = this.#storedHighlights;
      this._statusMessage = "";
      this._errorMessage =
        error instanceof Error && error.message ? error.message : "Couldn't save this change. Please try again.";
    } finally {
      this.#pendingHighlightSaves--;
      this._saving = this.#pendingSaves + this.#pendingHighlightSaves > 0;
    }
  }

  /** The keys ticked now: the member's own, or the default's. */
  #tickedHighlightSections(): string[] {
    return this._highlights.sections ?? this.#defaultHighlightSections;
  }

  /** The boxes for the highlights: the shown sections the member has items in, with packages in two steps. */
  #highlightOptions(): HighlightOption[] {
    const options: HighlightOption[] = [];
    for (const section of this._sections) {
      if (section.items.length === 0 || this._choices.hiddenSections.includes(section.key)) continue;
      if (section.key === "packages") {
        options.push({ key: PACKAGE_HIGHLIGHT_RELEASES, label: "New packages and major releases" });
        options.push({ key: section.key, label: "Every package release" });
      } else {
        options.push({ key: section.key, label: section.label });
      }
    }
    return options;
  }

  #setHighlightSection(option: HighlightOption, ticked: boolean) {
    const current = this.#tickedHighlightSections().filter((key) => key !== option.key);
    const next = ticked ? [...current, option.key] : current;
    // In the server's order. Keys for sections the member has no items in yet stay as they were, so those sections are
    // in (or out of) the highlights once they have items.
    const sections = HIGHLIGHT_SECTION_KEYS.filter((key) => next.includes(key));
    void this.#updateHighlights(
      (h) => ({ ...h, sections }),
      ticked
        ? `${option.label} are now in your highlights.`
        : `${option.label} are no longer in your highlights.`
    );
  }

  #resetHighlights() {
    if (this._highlights.sections === null) return;
    void this.#updateHighlights((h) => ({ ...h, sections: null }), "Your highlights are back to the default.");
  }

  async #setItemHighlighted(item: ProfileDisplayItem, highlighted: boolean) {
    if (highlighted && this._highlights.itemIds.length >= MAX_HIGHLIGHTED_ITEMS) return;
    // Removing an item can take it out of the Highlights view; keep focus on the item that takes its place.
    const rows = [...this.querySelectorAll<HTMLElement>("[data-item-id]")];
    const index = rows.findIndex((row) => row.dataset.itemId === item.id);

    const saved = this.#updateHighlights(
      (h) => ({
        ...h,
        itemIds: highlighted ? [...h.itemIds.filter((id) => id !== item.id), item.id] : h.itemIds.filter((id) => id !== item.id),
      }),
      highlighted ? `“${item.title}” is added to your highlights.` : `“${item.title}” is removed from your highlights.`
    );

    await this.updateComplete;
    this.#focusItemOrNext(item.id, index);
    await saved;
  }

  /** Focuses the item's highlight button, or, when it has left the list, the first button of the item now in its place. */
  #focusItemOrNext(id: string, index: number) {
    const rows = [...this.querySelectorAll<HTMLElement>("[data-item-id]")];
    const row = rows.find((r) => r.dataset.itemId === id);
    const target =
      row?.querySelector<HTMLButtonElement>('[data-action="highlight"], [data-action="unhighlight"]') ??
      (rows[index] ?? rows.at(-1))?.querySelector<HTMLButtonElement>("button") ??
      typeFilter(this);
    target?.focus();
  }

  #setSectionShown(section: ProfileDisplaySection, shown: boolean) {
    // The type filter can't stay on a section that is no longer listed.
    if (!shown && this._type === section.key) {
      this._type = "";
      this._page = 1;
    }
    void this.#update(
      (c) => ({
        ...c,
        hiddenSections: shown
          ? c.hiddenSections.filter((key) => key !== section.key)
          : [...c.hiddenSections.filter((key) => key !== section.key), section.key],
      }),
      shown
        ? `Showing ${section.label.toLowerCase()} on your profile.`
        : `No longer showing ${section.label.toLowerCase()} on your profile.`
    );
  }

  #setItemHidden(item: ProfileDisplayItem, hidden: boolean) {
    void this.#update(
      (c) => ({
        ...c,
        hiddenItemIds: hidden
          ? [...c.hiddenItemIds.filter((id) => id !== item.id), item.id]
          : c.hiddenItemIds.filter((id) => id !== item.id),
        // A hidden item can't stay pinned.
        pins: hidden ? c.pins.filter((p) => p.id !== item.id) : c.pins,
      }),
      hidden ? `“${item.title}” is hidden from your profile.` : `“${item.title}” is shown on your profile.`
    );
  }

  #pin(item: ProfileDisplayItem) {
    if (this._choices.pins.length >= MAX_PINNED_ITEMS || this.#isPinned(item.id)) return;
    void this.#update((c) => ({ ...c, pins: [...c.pins, { id: item.id, reason: null }] }), `“${item.title}” is pinned.`);
  }

  #unpin(pin: ProfilePin, title: string) {
    this._reasonDrafts = Object.fromEntries(Object.entries(this._reasonDrafts).filter(([id]) => id !== pin.id));
    void this.#update((c) => ({ ...c, pins: c.pins.filter((p) => p.id !== pin.id) }), `“${title}” is unpinned.`);
  }

  #pinTitle(pin: ProfilePin): string {
    return this.#findItem(pin.id)?.item.title ?? pin.title ?? "An item that's no longer in your recent activity";
  }

  /** Moves a pin to just before (or after) another, keeping keyboard focus on it when `focus` says which button had it. */
  async #moveTo(id: string, targetId: string, after: boolean, focus?: "up" | "down") {
    const pins = moveItem(this._choices.pins, (p) => p.id, id, targetId, after);
    if (!pins) return;

    const pin = pins.find((p) => p.id === id)!;
    const saved = this.#update(
      (c) => ({ ...c, pins: moveItem(c.pins, (p) => p.id, id, targetId, after) ?? c.pins }),
      `“${this.#pinTitle(pin)}” moved to position ${pins.indexOf(pin) + 1} of ${pins.length}.`
    );

    if (focus) {
      await this.updateComplete;
      this.#focusMoveButton(id, focus);
    }
    await saved;
  }

  #move(pin: ProfilePin, step: -1 | 1) {
    const pins = this._choices.pins;
    const neighbour = pins[pins.findIndex((p) => p.id === pin.id) + step];
    if (neighbour) void this.#moveTo(pin.id, neighbour.id, step === 1, step === -1 ? "up" : "down");
  }

  #focusMoveButton(pinId: string, preferred: "up" | "down") {
    const row = [...this.querySelectorAll<HTMLElement>("[data-pin-id]")].find((el) => el.dataset.pinId === pinId);
    const button =
      row?.querySelector<HTMLButtonElement>(`[data-action="${preferred}"]:not(:disabled)`) ??
      row?.querySelector<HTMLButtonElement>(`[data-action="up"]:not(:disabled), [data-action="down"]:not(:disabled)`);
    button?.focus();
  }

  #onReasonInput(pin: ProfilePin, event: Event) {
    this._reasonDrafts = { ...this._reasonDrafts, [pin.id]: (event.target as HTMLInputElement).value };
  }

  #onReasonChange(pin: ProfilePin, title: string, event: Event) {
    const reason = (event.target as HTMLInputElement).value.trim() || null;
    if (reason === pin.reason) return;
    void this.#update(
      (c) => ({ ...c, pins: c.pins.map((p) => (p.id === pin.id ? { ...p, reason } : p)) }),
      `Saved why you're proud of “${title}”.`
    );
  }

  /** Every item in a shown section, in timeline order (newest first). */
  #timelineItems(): TimelineItem[] {
    const items: TimelineItem[] = [];
    for (const section of this._sections) {
      if (this._choices.hiddenSections.includes(section.key)) continue;
      for (const item of section.items) items.push({ item, section });
    }
    // Items from an older response have no order; they keep the order they came in.
    return items
      .map((entry, index) => ({ entry, index }))
      .sort((a, b) => (a.entry.item.order ?? a.index) - (b.entry.item.order ?? b.index) || a.index - b.index)
      .map(({ entry }) => entry);
  }

  /** The type filter's options: the shown sections that have items. */
  #types(items: TimelineItem[]): ProfileDisplaySection[] {
    const keys = new Set(items.map((i) => i.section.key));
    return this._sections.filter((s) => keys.has(s.key));
  }

  /**
   * The items the type filter picks, as on the profile (ProfileTimeline.IsShown): one section's, or the highlights as
   * the member chose them (by default leaving out routine package releases and GitHub issues), unless there is no
   * filter to pick the rest with.
   */
  #filtered(items: TimelineItem[], hasTypeFilter: boolean): TimelineItem[] {
    if (this._type) return items.filter((i) => i.section.key === this._type);
    return hasTypeFilter ? items.filter((i) => isHighlight(i.item, i.section.key, this._highlights)) : items;
  }

  #byMonth(items: TimelineItem[]): TimelineMonth[] {
    const months: TimelineMonth[] = [];
    for (const entry of items) {
      const key = entry.item.monthKey ?? (entry.item.date ? entry.item.date.slice(0, 7) : "undated");
      const last = months.at(-1);
      if (last?.key === key) {
        last.items.push(entry);
      } else {
        const label = entry.item.monthLabel ?? (formatTimelineMonth(entry.item.date) || "No date");
        months.push({ key, label, items: [entry] });
      }
    }
    return months;
  }

  #onTypeChange(event: Event) {
    this._type = (event.target as HTMLSelectElement).value;
    this._page = 1;
  }

  /** Shows timeline page `page` of `pageCount`, moves focus to the timeline's heading and says which page it is. */
  async #goToPage(page: number, pageCount: number) {
    this._page = page;
    this._statusMessage = `Page ${page} of ${pageCount}.`;
    await this.updateComplete;
    this.querySelector<HTMLElement>("[data-timeline-heading]")?.focus();
  }

  /**
   * The numbered pager, as the public profile renders it (CommunityProfilePage.cshtml): Previous, the first and last
   * page and those next to the current one, Next. Buttons here, as the pages are switched in place.
   */
  #renderPager(page: number, pageCount: number): TemplateResult | typeof nothing {
    if (pageCount <= 1) return nothing;
    const numbers = [...new Set([1, page - 1, page, page + 1, pageCount])].filter((n) => n >= 1 && n <= pageCount).sort((a, b) => a - b);
    const go = (n: number) => () => void this.#goToPage(n, pageCount);
    return html`
      <nav class="community-profile__pager" aria-label="Timeline pages">
        <ul class="community-profile__pager-list">
          <li>
            ${page > 1
              ? html`<button class="community-profile__pager-link" type="button" data-page=${page - 1} @click=${go(page - 1)}>Previous</button>`
              : nothing}
          </li>
          ${numbers.map(
            (n, i) => html`
              ${i > 0 && n - numbers[i - 1] > 1
                ? html`<li aria-hidden="true"><span class="community-profile__pager-gap">…</span></li>`
                : nothing}
              <li>
                ${n === page
                  ? html`<span class="community-profile__pager-link is-current" aria-current="page">${n}</span>`
                  : html`<button class="community-profile__pager-link" type="button" data-page=${n} aria-label="Page ${n}" @click=${go(n)}>
                      ${n}
                    </button>`}
              </li>
            `
          )}
          <li>
            ${page < pageCount
              ? html`<button class="community-profile__pager-link" type="button" data-page=${page + 1} @click=${go(page + 1)}>Next</button>`
              : nothing}
          </li>
        </ul>
      </nav>
    `;
  }

  #renderPins(): TemplateResult {
    const pins = this._choices.pins;
    return html`
      <h3 class="dc-profile-display-editor__heading">Featured</h3>
      <p class="dc-profile-display-editor__hint">
        Pinned items show at the top of your profile, in this order. ${pins.length} of ${MAX_PINNED_ITEMS} pinned.
        ${pins.length > 1 ? "Drag an item by its handle, or use the up and down buttons, to change the order." : nothing}
      </p>
      ${pins.length === 0
        ? html`<p class="dc-profile-display-editor__empty">Nothing pinned yet. Use Pin on an item in your activity below.</p>`
        : html`<ol class="dc-profile-display-editor__pins">
            ${pins.map((pin, index) => this.#renderPin(pin, index, pins.length))}
          </ol>`}
    `;
  }

  #renderPin(pin: ProfilePin, index: number, count: number): TemplateResult {
    const found = this.#findItem(pin.id);
    const title = this.#pinTitle(pin);
    const inputId = `${this.#idPrefix}-reason-${index}`;
    const countId = `${inputId}-count`;
    const draft = this._reasonDrafts[pin.id] ?? pin.reason ?? "";
    return html`
      <li
        class=${classMap({ ...this.#drag.rowClasses(pin.id), "dc-profile-display-editor__pin": true })}
        data-sortable-row
        data-pin-id=${pin.id}
        @dragover=${(event: DragEvent) => this.#drag.over(event, pin.id)}
        @drop=${(event: DragEvent) => this.#drag.drop(event, pin.id)}
      >
        ${count > 1 ? this.#drag.handle(pin.id) : nothing}
        <div class="dc-profile-display-editor__pin-main">
          <span class="dc-profile-display-editor__pin-title">
            ${found ? profileKindIcon(itemIconKey(found.item, found.section.key)) : nothing}
            <span>${title}</span>
          </span>
          <label class="dc-profile-display-editor__reason-label" for=${inputId}>Why you're proud of it (optional)</label>
          <input
            id=${inputId}
            class="dc-profile-display-editor__reason"
            type="text"
            maxlength=${MAX_PIN_REASON_LENGTH}
            aria-describedby=${countId}
            .value=${draft}
            @input=${(event: Event) => this.#onReasonInput(pin, event)}
            @change=${(event: Event) => this.#onReasonChange(pin, title, event)}
          />
          <span id=${countId} class="dc-profile-display-editor__count">${draft.length} / ${MAX_PIN_REASON_LENGTH}</span>
        </div>
        <div class="dc-profile-display-editor__pin-actions">
          ${count > 1
            ? renderMoveButtons({
                name: `“${title}”`,
                isFirst: index === 0,
                isLast: index === count - 1,
                onMove: (step) => this.#move(pin, step),
              })
            : nothing}
          <button
            class="dc-profile-display-editor__action"
            type="button"
            aria-label="Unpin “${title}”"
            @click=${() => this.#unpin(pin, title)}
          >
            ${iconX} Unpin
          </button>
        </div>
      </li>
    `;
  }

  #renderSwitch(id: string, label: string, checked: boolean, onChange: (checked: boolean) => void): TemplateResult {
    return html`
      <label class="dc-profile-display-editor__switch" for=${id}>
        <input
          id=${id}
          class="dc-profile-display-editor__switch-input"
          type="checkbox"
          role="switch"
          data-switch=${id.slice(this.#idPrefix.length + 1)}
          .checked=${checked}
          @change=${(event: Event) => onChange((event.target as HTMLInputElement).checked)}
        />
        <span class="dc-profile-display-editor__switch-track" aria-hidden="true"></span>
        <span>${label}</span>
      </label>
    `;
  }

  /** The switches for which sections show at all. Separate from the items themselves. */
  #renderSettings(): TemplateResult {
    return html`
      <div class="dc-profile-display-editor__settings">
        <fieldset class="dc-profile-display-editor__switches">
          <legend class="dc-profile-display-editor__heading">Sections</legend>
          <p class="dc-profile-display-editor__hint">Switch a section off to leave all of it off your profile.</p>
          <ul class="dc-profile-display-editor__switch-list">
            ${this._sections.map(
              (section, index) => html`<li>
                ${this.#renderSwitch(
                  `${this.#idPrefix}-section-${index}`,
                  section.label,
                  !this._choices.hiddenSections.includes(section.key),
                  (checked) => this.#setSectionShown(section, checked)
                )}
              </li>`
            )}
          </ul>
        </fieldset>
        ${this.#renderHighlightSettings()}
      </div>
    `;
  }

  /**
   * The boxes for what the Highlights view is made of. Only when there is a type filter on the profile (more than one
   * section with items): with one section, everything shows anyway.
   */
  #renderHighlightSettings(): TemplateResult | typeof nothing {
    const shownSections = this._sections.filter((s) => s.items.length > 0 && !this._choices.hiddenSections.includes(s.key));
    if (shownSections.length < 2) return nothing;

    const options = this.#highlightOptions();
    const ticked = this.#tickedHighlightSections();
    const isDefault = this._highlights.sections === null;
    const noneTicked = options.every((o) => !ticked.includes(o.key));
    const hintId = `${this.#idPrefix}-highlights-hint`;
    return html`
      <fieldset class="dc-profile-display-editor__switches dc-profile-display-editor__highlights" aria-describedby=${hintId}>
        <legend class="dc-profile-display-editor__heading">Highlights</legend>
        <p class="dc-profile-display-editor__hint" id=${hintId}>
          What your timeline shows before a visitor picks a type.
          ${isDefault
            ? "You're using the default: everything except issues and routine package releases."
            : noneTicked
              ? "Nothing is ticked, so only the items you add one by one are in your highlights."
              : "You've chosen your own."}
          Add a single item with “Add to highlights” in your activity below.
        </p>
        <ul class="dc-profile-display-editor__switch-list">
          ${options.map(
            (option) => html`<li>
              <label class="dc-profile-display-editor__check" for=${`${this.#idPrefix}-highlight-${option.key}`}>
                <input
                  id=${`${this.#idPrefix}-highlight-${option.key}`}
                  type="checkbox"
                  data-highlight-section=${option.key}
                  .checked=${ticked.includes(option.key)}
                  @change=${(event: Event) => this.#setHighlightSection(option, (event.target as HTMLInputElement).checked)}
                />
                <span>${option.label}</span>
              </label>
            </li>`
          )}
        </ul>
        <button
          class="dc-profile-display-editor__action"
          type="button"
          data-action="reset-highlights"
          aria-disabled=${isDefault ? "true" : "false"}
          @click=${this.#resetHighlights}
        >
          Reset to default
        </button>
      </fieldset>
    `;
  }

  #renderTimeline(): TemplateResult {
    const all = this.#timelineItems();
    const types = this.#types(all);
    const hasTypeFilter = types.length > 1;
    const matching = this.#filtered(all, hasTypeFilter);
    const pageCount = Math.max(1, Math.ceil(matching.length / TIMELINE_PAGE_SIZE));
    // A page past the end (after hiding items, say) shows the last one.
    const page = Math.min(Math.max(1, this._page), pageCount);
    const shown = matching.slice((page - 1) * TIMELINE_PAGE_SIZE, page * TIMELINE_PAGE_SIZE);
    const hiddenSections = this._sections.filter((s) => this._choices.hiddenSections.includes(s.key) && s.items.length > 0);
    // With the default highlights, say what they leave out, unless it was added one by one.
    const leftOut = all.filter((i) => !isHighlight(i.item, i.section.key, this._highlights));
    const hasRoutineReleases = !this._type && hasTypeFilter && leftOut.some((i) => i.item.isRoutineRelease);
    const hasIssues = !this._type && hasTypeFilter && leftOut.some((i) => i.section.key === "issues");
    const filterId = `${this.#idPrefix}-type`;

    return html`
      <h3 class="dc-profile-display-editor__heading" tabindex="-1" data-timeline-heading>Your activity</h3>
      <p class="dc-profile-display-editor__hint">
        Newest first, as your profile's timeline shows it. Hide what you'd rather leave off, and pin what you're proud of.
      </p>
      ${this._loadingOlderActivity
        ? html`<p class="dc-profile-display-editor__hint" data-older-loading>
            Your older activity is still being loaded. Reload the page in a minute to see all of it.
          </p>`
        : nothing}
      ${hiddenSections.length > 0
        ? html`<p class="dc-profile-display-editor__hint">
            Not listed, as the section is switched off: ${hiddenSections.map((s) => s.label).join(", ")}.
          </p>`
        : nothing}
      ${hasTypeFilter
        ? html`<div class="community-profile__timeline-filters">
            <div class="community-profile__timeline-filter">
              <label for=${filterId}>Type</label>
              <select id=${filterId} data-timeline-type .value=${this._type} @change=${this.#onTypeChange}>
                <option value="" ?selected=${this._type === ""}>Highlights</option>
                ${types.map((t) => html`<option value=${t.key} ?selected=${this._type === t.key}>${t.label}</option>`)}
              </select>
            </div>
            ${!this._type && this._highlights.sections !== null && matching.length < all.length
              ? html`<p class="dc-profile-display-editor__hint dc-profile-display-editor__filter-hint">
                  Highlights show what you chose above. Choose a type to see the rest.
                </p>`
              : nothing}
            ${this._highlights.sections === null && (hasRoutineReleases || hasIssues)
              ? html`<p class="dc-profile-display-editor__hint dc-profile-display-editor__filter-hint">
                  ${hasRoutineReleases && hasIssues
                    ? "Highlights leave out routine package releases and issues. Choose Packages or Issues to see them."
                    : hasRoutineReleases
                      ? "Highlights leave out routine package releases. Choose Packages to see them."
                      : "Highlights leave out issues. Choose Issues to see them."}
                </p>`
              : nothing}
          </div>`
        : nothing}
      ${matching.length === 0
        ? html`<p class="community-profile__timeline-empty">
            ${all.length === 0 ? "Nothing in your activity yet." : "Nothing here for this filter."}
          </p>`
        : nothing}
      <div class="dc-profile-display-editor__timeline">
        ${this.#byMonth(shown).map((month) => this.#renderMonth(month, hasTypeFilter))}
      </div>
      ${this.#renderPager(page, pageCount)}
    `;
  }

  #renderMonth(month: TimelineMonth, hasTypeFilter: boolean): TemplateResult {
    const headingId = `${this.#idPrefix}-month-${month.key}`;
    return html`
      <section class="community-profile__timeline-month" aria-labelledby=${headingId}>
        <h4 class="community-profile__timeline-month-title" id=${headingId}>${month.label}</h4>
        <ol class="community-profile__timeline-list">
          ${month.items.map((entry) => this.#renderItem(entry, hasTypeFilter))}
        </ol>
      </section>
    `;
  }

  #renderItem({ item, section }: TimelineItem, hasTypeFilter: boolean): TemplateResult {
    const hidden = this._choices.hiddenItemIds.includes(item.id);
    const pinned = this.#isPinned(item.id);
    const canPin = !hidden && this._choices.pins.length < MAX_PINNED_ITEMS;
    // Single items can be added to the highlights when the rule leaves them out (and taken off again); an item in a
    // ticked section is in them already. Not when there is no type filter: then everything shows.
    const added = this._highlights.itemIds.includes(item.id);
    const inHighlightsAnyway = isHighlight(item, section.key, { ...this._highlights, itemIds: [] });
    const highlightAction = !hasTypeFilter
      ? nothing
      : added
        ? html`<button
            class="dc-profile-display-editor__action"
            type="button"
            data-action="unhighlight"
            aria-label="Remove “${item.title}” from highlights"
            @click=${() => void this.#setItemHighlighted(item, false)}
          >
            ${iconMinus} Remove from highlights
          </button>`
        : !inHighlightsAnyway && !hidden
          ? html`<button
              class="dc-profile-display-editor__action"
              type="button"
              data-action="highlight"
              ?disabled=${this._highlights.itemIds.length >= MAX_HIGHLIGHTED_ITEMS}
              aria-label="Add “${item.title}” to highlights"
              @click=${() => void this.#setItemHighlighted(item, true)}
            >
              ${iconPlus} Add to highlights
            </button>`
          : nothing;

    const controls = html`
      <div class="dc-profile-display-editor__entry-controls">
        ${hidden || pinned || (added && hasTypeFilter)
          ? html`<span class="dc-profile-display-editor__badges">
              ${hidden ? html`<span class="dc-profile-display-editor__badge dc-profile-display-editor__badge--hidden">Hidden</span>` : nothing}
              ${pinned ? html`<span class="dc-profile-display-editor__badge dc-profile-display-editor__badge--pinned">Pinned</span>` : nothing}
              ${added && hasTypeFilter
                ? html`<span class="dc-profile-display-editor__badge dc-profile-display-editor__badge--highlighted">In highlights</span>`
                : nothing}
            </span>`
          : nothing}
        <div class="dc-profile-display-editor__actions">
          <button
            class="dc-profile-display-editor__action"
            type="button"
            data-action="hide"
            aria-label="${hidden ? "Show" : "Hide"} “${item.title}”"
            @click=${() => this.#setItemHidden(item, !hidden)}
          >
            ${hidden ? iconEye : iconEyeOff} ${hidden ? "Show" : "Hide"}
          </button>
          <button
            class="dc-profile-display-editor__action"
            type="button"
            data-action=${pinned ? "unpin" : "pin"}
            ?disabled=${!pinned && !canPin}
            aria-label="${pinned ? "Unpin" : "Pin"} “${item.title}”"
            @click=${() => (pinned ? this.#unpin({ id: item.id, reason: null }, item.title) : this.#pin(item))}
          >
            ${pinned ? iconX : iconPin} ${pinned ? "Unpin" : "Pin"}
          </button>
          ${highlightAction}
        </div>
      </div>
    `;

    return renderProfileTimelineEntry(
      {
        title: item.title,
        iconKey: itemIconKey(item, section.key),
        typeLabel: section.label,
        url: item.url,
        date: item.date,
        meta: item.meta,
        card: item.card ?? null,
      },
      {
        itemId: item.id,
        classes: {
          "dc-profile-display-editor__entry": true,
          "dc-profile-display-editor__entry--hidden": hidden,
          "dc-profile-display-editor__entry--pinned": pinned,
        },
        extra: controls,
      }
    );
  }

  /**
   * The member has no activity at all yet: we find it by their GitHub account, and found none. Links to the account
   * page's Feeds & links and Add activity panels (in-page hashes, which <dc-account-nav> opens).
   */
  #renderNoActivity(): TemplateResult {
    return html`
      <div class="profile-no-activity" data-no-activity>
        <h3 class="profile-no-activity__title">We haven't found any activity for you yet</h3>
        <p class="profile-no-activity__text">
          We look for your community activity through your GitHub account, and haven't found any so far. Add your blog,
          YouTube channel, forum profile or social accounts under Feeds &amp; links, and we'll use them to look for your
          activity. You can also add something you've done yourself.
        </p>
        <p class="profile-no-activity__actions">
          <a class="btn" href="#feeds">Add your links</a>
          <a class="btn is-transparent" href="#add-activity">Add activity</a>
        </p>
      </div>
    `;
  }

  render(): TemplateResult {
    if (this._loading) {
      return html`<p role="status">Loading your activity…</p>`;
    }

    // With nothing found at all there's nothing to hide, pin or highlight: say so and point to what the member can do.
    const hasActivity = this._sections.some((s) => s.items.length > 0);

    return html`
      <div class="dc-profile-display-editor" aria-busy=${this._saving ? "true" : "false"}>
        ${hasActivity
          ? html`${this.#renderPins()} ${this.#renderSettings()} ${this.#renderTimeline()}`
          : this._errorMessage
            ? nothing
            : this.#renderNoActivity()}
        <p class="dc-profile-display-editor__status" role="status" aria-live="polite">${this._statusMessage}</p>
        ${this._errorMessage
          ? html`<p class="dc-profile-display-editor__error" role="alert">${this._errorMessage}</p>`
          : nothing}
      </div>
    `;
  }
}

declare global {
  interface HTMLElementTagNameMap {
    [elementName]: ProfileDisplayEditorElement;
  }
}
