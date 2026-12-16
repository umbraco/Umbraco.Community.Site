import { LitElement, css, html, nothing, PropertyValues } from "lit";
import { customElement, state } from "lit/decorators.js";
import { when } from "lit/directives/when.js";
import {
  SessionizeService,
  SessionizeSchedule,
  SessionizeSession,
  SessionizeSpeaker,
  SessionizeTimeSlot,
  SessionizeRoom,
  SessionizeCategory,
  SessionizeCategoryItem,
} from "../../services/sessionize.service.js";
import { DcDialogHandler } from "../dialog/dialog.handler.js";
import { SessionizeSessionDialogElement } from "./sessionize-session-dialog.element.js";
import "./program-dropdown.element.js";
import type { ProgramDropdownChangeDetail } from "./program-dropdown.element.js";
import { iconCalendar, iconClock } from "../../svg/index.js";

interface CategoryDropdown {
  id: number;
  title: string;
  items: { id: number; name: string }[];
}

interface SelectedFilter {
  id: number;
  name: string;
  categoryTitle: string;
}

const elementName = "dc-sessionize-program";

// Category item ID for "Available with free ticket" in Sessionize
const FREE_TICKET_CATEGORY_ITEM_ID = 453362;

// Default timezone (Copenhagen for CodeGarden)
const DEFAULT_TIMEZONE = "Europe/Copenhagen";

// Available timezones for the dropdown with UTC offsets (ordered low to high)
const TIMEZONE_OPTIONS = [
  { value: "America/Los_Angeles", code: "LAX", city: "Los Angeles", offset: "UTC-7" },
  { value: "America/Denver", code: "DEN", city: "Denver", offset: "UTC-6" },
  { value: "America/Chicago", code: "CHI", city: "Chicago", offset: "UTC-5" },
  { value: "America/New_York", code: "NYC", city: "New York", offset: "UTC-4" },
  { value: "UTC", code: "UTC", city: "UTC", offset: "UTC" },
  { value: "Europe/London", code: "LON", city: "London", offset: "UTC+1" },
  { value: "Europe/Copenhagen", code: "CPH", city: "Copenhagen", offset: "UTC+2" },
  { value: "Europe/Paris", code: "PAR", city: "Paris", offset: "UTC+2" },
  { value: "Europe/Berlin", code: "BER", city: "Berlin", offset: "UTC+2" },
  { value: "Asia/Singapore", code: "SIN", city: "Singapore", offset: "UTC+8" },
  { value: "Asia/Tokyo", code: "TYO", city: "Tokyo", offset: "UTC+9" },
  { value: "Australia/Sydney", code: "SYD", city: "Sydney", offset: "UTC+10" },
];

@customElement(elementName)
export class SessionizeProgramElement extends LitElement {
  @state()
  private _schedule: SessionizeSchedule[] = [];

  @state()
  private _categories: SessionizeCategory[] = [];

  @state()
  private _categoryDropdowns: CategoryDropdown[] = [];

  @state()
  private _selectedFilters: SelectedFilter[] = [];

  @state()
  private _selectedDayIndex = 0;

  @state()
  private _selectedTimezone = DEFAULT_TIMEZONE;

  @state()
  private _freeTicketOnly = false;

  @state()
  private _loading = true;

  @state()
  private _error: string | null = null;

  @state()
  private _statusMessage = "";

  @state()
  private _sheetOpen = false;

  // Cached/computed values - updated in willUpdate when dependencies change
  #filteredSessionsByRoom = new Map<number, SessionizeSession[]>();
  #filteredSessionIds = new Set<string>();
  #daySessionTotal = 0;
  #activeRooms: SessionizeRoom[] = [];

  #dialogHandler = new DcDialogHandler();

  #stuckFrame = 0;

  #updateStuck = () => {
    cancelAnimationFrame(this.#stuckFrame);
    this.#stuckFrame = requestAnimationFrame(() => {
      const bar = this.renderRoot.querySelector<HTMLElement>(".filter-bar");
      if (!bar) return;
      const header = document.querySelector<HTMLElement>("header.header");
      const barTop = (header ? header.getBoundingClientRect().bottom : 0) + 8;
      this.style.setProperty("--program-bar-top", `${Math.max(0, barTop)}px`);
      this.style.setProperty("--program-rooms-top", `${Math.max(0, barTop) + bar.offsetHeight + 8}px`);
      const top = parseFloat(getComputedStyle(bar).top) || 0;
      bar.classList.toggle("is-stuck", bar.getBoundingClientRect().top <= top + 1 && window.scrollY > 0);
    });
  };

  connectedCallback() {
    super.connectedCallback();
    this.#loadSchedule();

    // Listen for browser back/forward navigation
    window.addEventListener("popstate", this.#onPopState);
    window.addEventListener("scroll", this.#updateStuck, { passive: true });
    window.addEventListener("resize", this.#updateStuck, { passive: true });
  }

  disconnectedCallback() {
    super.disconnectedCallback();
    window.removeEventListener("popstate", this.#onPopState);
    window.removeEventListener("scroll", this.#updateStuck);
    window.removeEventListener("resize", this.#updateStuck);
    cancelAnimationFrame(this.#stuckFrame);
  }

  #onPopState = () => {
    // Check if there's a session ID in the URL after navigation
    const sessionId = this.#getSessionIdFromUrl();
    if (sessionId) {
      const session = this.#findSessionById(sessionId);
      if (session) {
        this.#openSessionDialogWithoutUrlUpdate(session);
      }
    }
  };

  protected updated(): void {
    this.#updateStuck();
  }

  protected willUpdate(changedProperties: PropertyValues): void {
    // Recompute filtered sessions when schedule, day, or filters change
    if (
      changedProperties.has("_schedule") ||
      changedProperties.has("_selectedDayIndex") ||
      changedProperties.has("_selectedFilters") ||
      changedProperties.has("_freeTicketOnly")
    ) {
      this.#updateFilteredSessions();
    }
  }

  #updateFilteredSessions(): void {
    const selectedDay = this._schedule[this._selectedDayIndex];
    if (!selectedDay) {
      this.#filteredSessionsByRoom.clear();
      this.#filteredSessionIds.clear();
      this.#activeRooms = [];
      return;
    }

    // Build map of filtered sessions by room ID and set of filtered session IDs
    const newMap = new Map<number, SessionizeSession[]>();
    const newIds = new Set<string>();
    let total = 0;

    for (const room of selectedDay.rooms) {
      const sessions: SessionizeSession[] = [];
      for (const slot of selectedDay.timeSlots) {
        const slotRoom = slot.rooms.find((r) => r.id === room.id);
        if (slotRoom?.session) total++;
        if (slotRoom?.session && this.#sessionMatchesFilter(slotRoom.session)) {
          sessions.push(slotRoom.session);
          newIds.add(slotRoom.session.id);
        }
      }
      newMap.set(room.id, sessions);
    }
    this.#daySessionTotal = total;

    this.#filteredSessionsByRoom = newMap;
    this.#filteredSessionIds = newIds;

    // Build list of rooms that have at least one matching session
    this.#activeRooms = selectedDay.rooms.filter(
      (room) => (newMap.get(room.id)?.length ?? 0) > 0
    );
  }

  async #loadSchedule() {
    try {
      this._loading = true;
      this._error = null;
      this._statusMessage = "Loading program schedule...";

      // Fetch schedule and categories in parallel
      const [schedule, categories] = await Promise.all([
        SessionizeService.getSchedule(),
        SessionizeService.getCategories(),
      ]);

      this._schedule = schedule;
      this._categories = categories;
      this._categoryDropdowns = this.#buildCategoryDropdowns(categories, schedule);

      // Default to today if it's a conference day, otherwise Wednesday, then Sessionize default, then first day
      const today = new Date();
      const todayDateStr = today.toISOString().split("T")[0]; // YYYY-MM-DD

      const todayIndex = schedule.findIndex((day) => {
        const dayDateStr = day.date.split("T")[0];
        return dayDateStr === todayDateStr;
      });

      if (todayIndex >= 0) {
        this._selectedDayIndex = todayIndex;
      } else {
        const wednesdayIndex = schedule.findIndex((day) => {
          const date = new Date(day.date);
          return date.getDay() === 3; // 3 = Wednesday
        });
        if (wednesdayIndex >= 0) {
          this._selectedDayIndex = wednesdayIndex;
        } else {
          const defaultIndex = schedule.findIndex((day) => day.isDefault);
          if (defaultIndex >= 0) {
            this._selectedDayIndex = defaultIndex;
          }
        }
      }

      // Count total sessions across all days
      const totalSessions = schedule.reduce((total, day) =>
        total + day.timeSlots.reduce((slotTotal, slot) =>
          slotTotal + slot.rooms.filter(r => r.session).length, 0), 0);
      const dayCount = schedule.length;
      this._statusMessage = `Program loaded: ${totalSessions} session${totalSessions !== 1 ? "s" : ""} across ${dayCount} day${dayCount !== 1 ? "s" : ""}`;
    } catch (error) {
      this._error =
        error instanceof Error ? error.message : "Failed to load program";
      this._statusMessage = `Error: ${this._error}`;
      console.error("Error loading program:", error);
    } finally {
      this._loading = false;

      // Check for session ID in URL after loading completes
      this.#openSessionFromUrl();
    }
  }

  #getSessionIdFromUrl(): string | null {
    const params = new URLSearchParams(window.location.search);
    return params.get("session");
  }

  #updateUrlWithSession(sessionId: string) {
    const url = new URL(window.location.href);
    url.searchParams.set("session", sessionId);
    window.history.pushState({ sessionId }, "", url.toString());
  }

  #clearSessionFromUrl() {
    const url = new URL(window.location.href);
    if (url.searchParams.has("session")) {
      url.searchParams.delete("session");
      window.history.pushState({}, "", url.toString());
    }
  }

  #findSessionById(sessionId: string): SessionizeSession | null {
    for (const day of this._schedule) {
      for (const slot of day.timeSlots) {
        for (const room of slot.rooms) {
          if (room.session?.id === sessionId) {
            return room.session;
          }
        }
      }
    }
    return null;
  }

  #openSessionFromUrl() {
    const sessionId = this.#getSessionIdFromUrl();
    if (sessionId) {
      const session = this.#findSessionById(sessionId);
      if (session) {
        // Scroll the program component into view first
        this.scrollIntoView({ behavior: "smooth", block: "start" });

        // Use a small delay to ensure scrolling completes and UI is ready
        setTimeout(() => {
          this.#openSessionDialogWithoutUrlUpdate(session);
        }, 300);
      }
    }
  }

  #buildCategoryDropdowns(categories: SessionizeCategory[], schedule: SessionizeSchedule[]): CategoryDropdown[] {
    const dropdowns: CategoryDropdown[] = [];

    // Collect all category item IDs that are actually used in sessions
    const usedCategoryItemIds = new Set<number>();
    for (const day of schedule) {
      for (const slot of day.timeSlots) {
        for (const room of slot.rooms) {
          if (room.session?.categoryItems) {
            for (const itemId of room.session.categoryItems) {
              usedCategoryItemIds.add(itemId);
            }
          }
        }
      }
    }

    // Only include specific categories as filter dropdowns
    const allowedCategories: Record<string, string> = {
      "audience filter": "Audience",
      "tags": "Topic",
      "track": "Track",
      "level": "Level",
    };

    for (const category of categories) {
      const lowerTitle = category.title.toLowerCase();
      const displayTitle = allowedCategories[lowerTitle];

      if (!displayTitle || category.items.length === 0) continue;

      // Only include items that are actually used in sessions and aren't boolean-like values
      const usedItems = category.items.filter((item) => {
        if (!usedCategoryItemIds.has(item.id)) return false;
        const lower = item.name.toLowerCase().trim();
        return !["yes", "no", "true", "false"].includes(lower);
      });

      if (usedItems.length > 0) {
        dropdowns.push({
          id: category.id,
          title: displayTitle,
          items: usedItems.map((item) => ({
            id: item.id,
            name: item.name,
          })),
        });
      }
    }

    return dropdowns;
  }

  #addFilter(categoryId: number, itemId: number, itemName: string, categoryTitle: string) {
    // Don't add if already selected
    if (this._selectedFilters.some((f) => f.id === itemId)) {
      return;
    }

    this._selectedFilters = [
      ...this._selectedFilters,
      { id: itemId, name: itemName, categoryTitle },
    ];

    // Announce filter addition (defer to after willUpdate recalculates filtered sessions)
    setTimeout(() => {
      this._statusMessage = `Filter added: ${itemName}. ${this.#filteredSessionIds.size} sessions shown.`;
    }, 0);
  }

  #removeFilter(filterId: number) {
    const filter = this._selectedFilters.find((f) => f.id === filterId);
    this._selectedFilters = this._selectedFilters.filter((f) => f.id !== filterId);

    // Announce filter removal
    if (filter) {
      // Use setTimeout to announce after the filtered count updates
      setTimeout(() => {
        this._statusMessage = `Filter removed: ${filter.name}. ${this.#filteredSessionIds.size} sessions shown.`;
      }, 0);
    }
  }

  #clearAllFilters() {
    this._selectedFilters = [];
    this._freeTicketOnly = false;

    // Announce filters cleared
    setTimeout(() => {
      this._statusMessage = `All filters cleared. ${this.#filteredSessionIds.size} sessions shown.`;
    }, 0);
  }

  #sessionMatchesFilter(session: SessionizeSession): boolean {
    // Free ticket toggle: if active, only show sessions with the free ticket category item
    if (this._freeTicketOnly && !session.categoryItems.includes(FREE_TICKET_CATEGORY_ITEM_ID)) {
      return false;
    }

    // No dropdown filters selected = show everything (subject to free ticket toggle above)
    if (this._selectedFilters.length === 0) {
      return true;
    }

    // Group filters by category: OR within a category, AND across categories
    const filtersByCategory = new Map<string, SelectedFilter[]>();
    for (const filter of this._selectedFilters) {
      const group = filtersByCategory.get(filter.categoryTitle) || [];
      group.push(filter);
      filtersByCategory.set(filter.categoryTitle, group);
    }

    return Array.from(filtersByCategory.values()).every((group) =>
      group.some((filter) => session.categoryItems.includes(filter.id))
    );
  }

  #isAvailableWithFreeTicket(session: SessionizeSession): boolean {
    return session.categoryItems.includes(FREE_TICKET_CATEGORY_ITEM_ID);
  }

  #getSessionAudienceLabel(session: SessionizeSession): "Business" | "Technical" | null {
    const audienceCategory = this._categories.find(
      (c) => c.title.toLowerCase() === "audience filter"
    );
    if (!audienceCategory) return null;

    const businessItem = audienceCategory.items.find(
      (i) => i.name.toLowerCase() === "business"
    );
    const technicalItem = audienceCategory.items.find(
      (i) => i.name.toLowerCase() === "technical"
    );

    const hasBusiness = businessItem && session.categoryItems.includes(businessItem.id);
    const hasTechnical = technicalItem && session.categoryItems.includes(technicalItem.id);

    // Both or neither = all audiences, don't show a label
    if (hasBusiness === hasTechnical) return null;

    return hasBusiness ? "Business" : "Technical";
  }

  #getSessionTopics(session: SessionizeSession): string[] {
    const topics = this._categories.find((c) => c.title.toLowerCase() === "tags");
    if (!topics) return [];
    const selected = new Set(this._selectedFilters.map((f) => f.id));
    return topics.items.filter((i) => selected.has(i.id) && session.categoryItems.includes(i.id)).map((i) => i.name);
  }

  #renderBadges(session: SessionizeSession, audienceLabel: string | null, isFreeTicket: boolean) {
    const topics = this.#getSessionTopics(session);
    return html`
      <div class="session-badges">
        ${when(audienceLabel, () => html`<span class="audience-badge is-${audienceLabel!.toLowerCase()}">${audienceLabel!.toLowerCase()}</span>`)}
        ${when(isFreeTicket, () => html`<span class="free-ticket-badge">livestreamed</span>`)}
        ${topics.map((t) => html`<span class="topic-badge">${t}</span>`)}
      </div>
    `;
  }

  #formatDate(dateString: string): string {
    try {
      const date = new Date(dateString);
      return date.toLocaleDateString("en-GB", {
        weekday: "long",
        day: "numeric",
        month: "long",
      });
    } catch {
      return dateString;
    }
  }

  #parseDateTime(timeString: string, dateString?: string): Date | null {
    try {
      let date: Date;
      let dateTimeStr: string;

      // Check if timeString is already a full ISO date or just a time
      if (timeString.includes("T") || timeString.includes("-")) {
        // Full ISO datetime string - ensure it's treated as UTC
        dateTimeStr = timeString;
      } else if (dateString) {
        // Just a time string (e.g., "09:00:00"), combine with the day's date
        // Extract just the date part (YYYY-MM-DD) in case dateString has a time component
        const datePart = dateString.split("T")[0];
        dateTimeStr = `${datePart}T${timeString}`;
      } else {
        // Fallback: try to parse as-is
        dateTimeStr = timeString;
      }

      // Ensure UTC interpretation by adding Z if no timezone indicator present
      if (!dateTimeStr.endsWith("Z") && !dateTimeStr.includes("+") && !dateTimeStr.includes("-", 10)) {
        dateTimeStr += "Z";
      }

      date = new Date(dateTimeStr);

      if (isNaN(date.getTime())) {
        return null;
      }

      return date;
    } catch {
      return null;
    }
  }

  #getDayOffset(date: Date, originalDateString: string): number {
    // Get the date in the selected timezone
    const localDateStr = date.toLocaleDateString("en-CA", {
      timeZone: this._selectedTimezone,
    }); // YYYY-MM-DD format

    // Get the original UTC date (just the date part)
    const originalDate = originalDateString.split("T")[0];

    // Compare dates
    const localDate = new Date(localDateStr);
    const origDate = new Date(originalDate);

    // Calculate difference in days
    const diffTime = localDate.getTime() - origDate.getTime();
    const diffDays = Math.round(diffTime / (1000 * 60 * 60 * 24));

    return diffDays;
  }

  #getTimezoneOffsetFromCopenhagen(reference: Date = new Date()): number {
    const wallClock = (timeZone: string) => {
      const parts = new Intl.DateTimeFormat("en-GB", {
        timeZone, hourCycle: "h23", year: "numeric", month: "2-digit", day: "2-digit",
        hour: "2-digit", minute: "2-digit",
      }).formatToParts(reference);
      const get = (type: string) => Number(parts.find((p) => p.type === type)?.value);
      return Date.UTC(get("year"), get("month") - 1, get("day"), get("hour"), get("minute"));
    };

    return (wallClock(this._selectedTimezone) - wallClock(DEFAULT_TIMEZONE)) / 3600000;
  }

  #formatTime(timeString: string, dateString?: string): string {
    const date = this.#parseDateTime(timeString, dateString);

    if (!date) {
      // If invalid, just return the time portion
      return timeString.substring(0, 5); // "09:00:00" -> "09:00"
    }

    return date.toLocaleTimeString("en-GB", {
      hour: "2-digit",
      minute: "2-digit",
      timeZone: this._selectedTimezone,
    });
  }

  #formatTimeWithDayOffset(
    timeString: string,
    dateString: string
  ): { time: string; dayOffset: number } {
    const date = this.#parseDateTime(timeString, dateString);

    if (!date) {
      return { time: timeString.substring(0, 5), dayOffset: 0 };
    }

    const time = date.toLocaleTimeString("en-GB", {
      hour: "2-digit",
      minute: "2-digit",
      timeZone: this._selectedTimezone,
    });

    const dayOffset = this.#getDayOffset(date, dateString);

    return { time, dayOffset };
  }

  #timezoneOption() {
    return TIMEZONE_OPTIONS.find((tz) => tz.value === this._selectedTimezone);
  }

  #hasActiveFilters(): boolean {
    return this._selectedFilters.length > 0 || this._freeTicketOnly;
  }

  #activeFilterCount(): number {
    return this._selectedFilters.length + (this._freeTicketOnly ? 1 : 0);
  }

  #announceCount(prefix: string) {
    setTimeout(() => {
      this._statusMessage = `${prefix} ${this.#filteredSessionIds.size} sessions shown.`;
    }, 0);
  }

  #onCategoryChange(dropdown: CategoryDropdown, selected: string[]) {
    const ids = selected.map(Number);
    const dropdownItemIds = new Set(dropdown.items.map((i) => i.id));
    const kept = this._selectedFilters.filter((f) => !dropdownItemIds.has(f.id));
    const added = dropdown.items
      .filter((i) => ids.includes(i.id))
      .map((i) => ({ id: i.id, name: i.name, categoryTitle: dropdown.title }));
    this._selectedFilters = [...kept, ...added];
    this.#announceCount("Filters updated.");
  }

  #setStreamed(streamed: boolean) {
    if (this._freeTicketOnly === streamed) return;
    this._freeTicketOnly = streamed;
    this.#announceCount(streamed ? "Showing livestreamed sessions only." : "Showing all sessions.");
  }

  #selectedIdsFor(dropdown: CategoryDropdown): string[] {
    const ids = new Set(dropdown.items.map((i) => i.id));
    return this._selectedFilters.filter((f) => ids.has(f.id)).map((f) => String(f.id));
  }

  #isSingleSelect(dropdown: CategoryDropdown): boolean {
    return dropdown.title === "Audience";
  }

  #dropdownTriggerText(dropdown: CategoryDropdown): string {
    const selected = this.#selectedIdsFor(dropdown);
    if (this.#isSingleSelect(dropdown)) {
      const item = dropdown.items.find((i) => String(i.id) === selected[0]);
      return `${dropdown.title}: ${item?.name ?? "All"}`;
    }
    return dropdown.title === "Topic" ? "Topics" : dropdown.title;
  }

  #renderCategoryDropdown(dropdown: CategoryDropdown, inline = false) {
    const single = this.#isSingleSelect(dropdown);
    const heading = single ? dropdown.title : dropdown.title === "Topic" ? "Topics" : dropdown.title;
    return html`
      <dc-program-dropdown
        heading=${heading}
        trigger-text=${this.#dropdownTriggerText(dropdown)}
        all-label=${single ? `All ${dropdown.title.toLowerCase()}s` : ""}
        clear-label=${`Clear ${heading.toLowerCase()}`}
        ?multiple=${!single}
        ?inline=${inline}
        .options=${dropdown.items.map((i) => ({ value: String(i.id), label: i.name }))}
        .selected=${this.#selectedIdsFor(dropdown)}
        @dropdown-change=${(e: CustomEvent<ProgramDropdownChangeDetail>) =>
          this.#onCategoryChange(dropdown, e.detail.selected)}
      ></dc-program-dropdown>
    `;
  }

  #renderDayDropdown(inline = false) {
    if (this._schedule.length <= 1) return nothing;
    const day = this._schedule[this._selectedDayIndex];
    return html`
      <dc-program-dropdown
        heading="Day"
        trigger-text=${day ? this.#formatDate(day.date) : "Day"}
        ?inline=${inline}
        active
        .options=${this._schedule.map((d, i) => ({ value: String(i), label: this.#formatDate(d.date) }))}
        .selected=${[String(this._selectedDayIndex)]}
        @dropdown-change=${(e: CustomEvent<ProgramDropdownChangeDetail>) => {
          const next = e.detail.selected[0];
          if (next !== undefined) this.#selectDay(Number(next));
        }}
      >
        <span slot="icon" class="ico">${iconCalendar}</span>
      </dc-program-dropdown>
    `;
  }

  #renderTimezoneDropdown(inline = false) {
    const tz = this.#timezoneOption();
    return html`
      <dc-program-dropdown
        heading="Timezone"
        align="end"
        trigger-text=${tz ? `${tz.code} · ${tz.offset}` : this._selectedTimezone}
        ?inline=${inline}
        .options=${TIMEZONE_OPTIONS.map((o) => ({
          value: o.value,
          label: o.city,
          prefix: o.code,
          suffix: o.offset,
        }))}
        .selected=${[this._selectedTimezone]}
        @dropdown-change=${(e: CustomEvent<ProgramDropdownChangeDetail>) => {
          const next = e.detail.selected[0];
          if (next) this._selectedTimezone = next;
        }}
      >
        <span slot="icon" class="ico">${iconClock}</span>
      </dc-program-dropdown>
    `;
  }

  #renderStreamedToggle() {
    return html`
      <div class="segmented" role="group" aria-label="Attendance">
        <button
          type="button"
          class=${this._freeTicketOnly ? "" : "is-on"}
          aria-pressed=${!this._freeTicketOnly}
          @click=${() => this.#setStreamed(false)}
        >In person</button>
        <button
          type="button"
          class=${this._freeTicketOnly ? "is-on" : ""}
          aria-pressed=${this._freeTicketOnly}
          @click=${() => this.#setStreamed(true)}
        >Livestreamed</button>
      </div>
    `;
  }

  #renderCounter() {
    return html`<span class="session-count">${this.#filteredSessionIds.size} of ${this.#daySessionTotal} sessions</span>`;
  }

  #renderFilterBar() {
    const active = this.#hasActiveFilters();
    const activeCount = this.#activeFilterCount();
    return html`
      <div class="filter-bar" role="group" aria-label="Program filters">
        <div class="bar-row">
          ${this.#renderDayDropdown()}
          <span class="bar-desktop">
            ${this.#renderStreamedToggle()}
            <span class="bar-label">Filter:</span>
            ${this._categoryDropdowns.map((d) => this.#renderCategoryDropdown(d))}
            ${when(
              active,
              () => html`<button type="button" class="clear-link" @click=${() => this.#clearAllFilters()}>Clear filters</button>`
            )}
          </span>
          <button
            type="button"
            class="filters-button"
            aria-haspopup="dialog"
            @click=${() => (this._sheetOpen = true)}
          >
            Filters${activeCount > 0 ? html` <span class="badge">${activeCount}</span>` : nothing}
          </button>
          <span class="bar-end">
            ${this.#renderCounter()}
            <span class="bar-desktop">${this.#renderTimezoneDropdown()}</span>
          </span>
        </div>
      </div>
      ${this._sheetOpen ? this.#renderFilterSheet() : nothing}
    `;
  }

  #onSheetKeydown(e: KeyboardEvent) {
    if (e.key === "Escape") this._sheetOpen = false;
  }

  #renderFilterSheet() {
    return html`
      <div class="sheet-backdrop" @click=${() => (this._sheetOpen = false)}></div>
      <div
        class="sheet"
        role="dialog"
        aria-modal="true"
        aria-label="Filter the program"
        @keydown=${(e: KeyboardEvent) => this.#onSheetKeydown(e)}
      >
        <div class="sheet-head">
          <h2>Filters</h2>
          <button type="button" class="sheet-close" aria-label="Close filters" @click=${() => (this._sheetOpen = false)}>&times;</button>
        </div>
        <div class="sheet-body">
          ${this.#renderStreamedToggle()}
          ${this._categoryDropdowns.map((d) => this.#renderCategoryDropdown(d, true))}
          ${this.#renderTimezoneDropdown(true)}
        </div>
        <div class="sheet-foot">
          <button type="button" class="clear-link" ?disabled=${!this.#hasActiveFilters()} @click=${() => this.#clearAllFilters()}>Clear all</button>
          <button type="button" class="sheet-done" @click=${() => (this._sheetOpen = false)}>
            Show ${this.#filteredSessionIds.size} sessions
          </button>
        </div>
      </div>
    `;
  }

  #openSessionDialog(session: SessionizeSession) {
    this.#updateUrlWithSession(session.id);
    this.#openSessionDialogWithoutUrlUpdate(session);
  }

  #openSessionDialogWithoutUrlUpdate(session: SessionizeSession) {
    const dialog = new SessionizeSessionDialogElement();
    dialog.session = session;
    dialog.timezone = this._selectedTimezone;
    dialog.categories = this._categories;
    dialog.schedule = this._schedule;
    dialog.addEventListener("filter-select", ((e: CustomEvent) => {
      const { id, name } = e.detail;
      this.#addFilterFromHashtag(id, name);
    }) as EventListener);

    // Clear URL when dialog closes
    const clearUrl = () => {
      this.#clearSessionFromUrl();
      document.removeEventListener("dialog-close", clearUrl);
    };
    document.addEventListener("dialog-close", clearUrl, { once: true });

    this.#dialogHandler.open(dialog);
  }

  #addFilterFromHashtag(itemId: number, itemName: string) {
    // Don't add if already selected
    if (this._selectedFilters.some((f) => f.id === itemId)) {
      return;
    }

    // Find the category title for this item
    let categoryTitle = "";
    for (const category of this._categories) {
      if (category.items.some((i) => i.id === itemId)) {
        categoryTitle = category.title;
        break;
      }
    }

    this._selectedFilters = [
      ...this._selectedFilters,
      { id: itemId, name: itemName, categoryTitle },
    ];
  }

  #selectDay(index: number) {
    this._selectedDayIndex = index;
  }

  #renderLoading() {
    return html`
      <div class="loading">
        <div class="spinner"></div>
        <p>Loading program...</p>
      </div>
    `;
  }

  #renderError() {
    return html`
      <div class="error">
        <p>${this._error}</p>
        <button @click=${this.#loadSchedule}>Try again</button>
      </div>
    `;
  }

  #renderTabs() {
    if (this._schedule.length <= 1) return nothing;

    return html`
      <div class="program-tabs" role="tablist">
        ${this._schedule.map(
          (day, index) => html`
            <button
              role="tab"
              class="program-tab ${index === this._selectedDayIndex ? "active" : ""}"
              aria-selected=${index === this._selectedDayIndex}
              @click=${() => this.#selectDay(index)}
            >
              ${this.#formatDate(day.date)}
            </button>
          `
        )}
      </div>
    `;
  }

  #renderDayOffsetBadge(dayOffset: number) {
    if (dayOffset === 0) return nothing;

    const label = dayOffset > 0 ? `+${dayOffset}` : `${dayOffset}`;
    const title =
      dayOffset > 0
        ? `${dayOffset} day${dayOffset > 1 ? "s" : ""} later in selected timezone`
        : `${Math.abs(dayOffset)} day${Math.abs(dayOffset) > 1 ? "s" : ""} earlier in selected timezone`;

    return html`<span class="day-offset-badge" title=${title}>${label}</span>`;
  }

  #getAllSessionsForDay(day: SessionizeSchedule): SessionizeSession[] {
    const sessions: SessionizeSession[] = [];
    for (const slot of day.timeSlots) {
      for (const room of slot.rooms) {
        if (room.session) {
          sessions.push(room.session);
        }
      }
    }
    return sessions;
  }

  #getSessionsForRoom(roomId: number): SessionizeSession[] {
    return this.#filteredSessionsByRoom.get(roomId) ?? [];
  }

  #getRoomsWithSessions(): SessionizeRoom[] {
    return this.#activeRooms;
  }

  #getTimeRange(day: SessionizeSchedule): { startHour: number; endHour: number } {
    const sessions = this.#getAllSessionsForDay(day);
    if (sessions.length === 0) {
      return { startHour: 8, endHour: 18 };
    }

    let minTime = Infinity;
    let maxTime = -Infinity;

    for (const session of sessions) {
      if (session.startsAt) {
        const date = this.#parseDateTime(session.startsAt);
        if (date) {
          const hours = this.#getHoursInTimezone(date);
          minTime = Math.min(minTime, hours);
        }
      }
      if (session.endsAt) {
        const date = this.#parseDateTime(session.endsAt);
        if (date) {
          let hours = this.#getHoursInTimezone(date);
          const start = session.startsAt ? this.#parseDateTime(session.startsAt) : null;
          if (start && hours <= this.#getHoursInTimezone(start)) hours += 24;
          maxTime = Math.max(maxTime, hours);
        }
      }
    }

    // Round to full hours with padding
    const startHour = Math.floor(minTime);
    const endHour = Math.ceil(maxTime);

    return { startHour, endHour };
  }

  #getHoursInTimezone(date: Date): number {
    const timeStr = date.toLocaleTimeString("en-GB", {
      hour: "2-digit",
      minute: "2-digit",
      hour12: false,
      timeZone: this._selectedTimezone,
    });
    const [hours, minutes] = timeStr.split(":").map(Number);
    return hours + minutes / 60;
  }

  #getSessionPositionVariable(
    session: SessionizeSession,
    startHour: number,
    hours: { hour: number; height: number }[],
    totalHeight: number
  ): { top: number; height: number } | null {
    if (!session.startsAt || !session.endsAt) {
      return null;
    }

    const startDate = this.#parseDateTime(session.startsAt);
    const endDate = this.#parseDateTime(session.endsAt);

    if (!startDate || !endDate) {
      return null;
    }

    const sessionStartHours = this.#getHoursInTimezone(startDate);
    let sessionEndHours = this.#getHoursInTimezone(endDate);
    if (sessionEndHours <= sessionStartHours) sessionEndHours += 24;

    // Calculate pixel position by summing up heights for each hour
    let topPixels = 0;
    let heightPixels = 0;

    for (const { hour, height } of hours) {
      const hourEnd = hour + 1;

      // Calculate top position (before session starts)
      if (hourEnd <= sessionStartHours) {
        topPixels += height;
      } else if (hour < sessionStartHours) {
        // Partial hour at the start
        topPixels += height * (sessionStartHours - hour);
      }

      // Calculate height (session duration)
      if (hour >= sessionStartHours && hourEnd <= sessionEndHours) {
        // Full hour within session
        heightPixels += height;
      } else if (hour < sessionStartHours && hourEnd > sessionStartHours && hourEnd <= sessionEndHours) {
        // Session starts mid-hour
        heightPixels += height * (hourEnd - sessionStartHours);
      } else if (hour >= sessionStartHours && hour < sessionEndHours && hourEnd > sessionEndHours) {
        // Session ends mid-hour
        heightPixels += height * (sessionEndHours - hour);
      } else if (hour < sessionStartHours && hourEnd > sessionEndHours) {
        // Session entirely within this hour
        heightPixels += height * (sessionEndHours - sessionStartHours);
      }
    }

    return {
      top: totalHeight > 0 ? (topPixels / totalHeight) * 100 : 0,
      height: totalHeight > 0 ? (heightPixels / totalHeight) * 100 : 0,
    };
  }

  #formatSessionTime(dateString: string): string {
    const date = this.#parseDateTime(dateString);
    if (!date) return "";

    return date.toLocaleTimeString("en-GB", {
      hour: "2-digit",
      minute: "2-digit",
      timeZone: this._selectedTimezone,
    });
  }

  #renderScheduleGrid() {
    const selectedDay = this._schedule[this._selectedDayIndex];
    if (!selectedDay) {
      return html`<div class="empty-state">No schedule available.</div>`;
    }

    // Only show rooms that have sessions matching current filters (pre-computed in willUpdate)
    const rooms = this.#getRoomsWithSessions();
    if (rooms.length === 0) {
      return html`<div class="empty-state">No sessions match the current filters.</div>`;
    }

    const { startHour, endHour } = this.#getTimeRange(selectedDay);
    const hourHeight = 260; // pixels per hour
    const earlyHourHeight = 110;
    const offset = Math.floor(this.#getTimezoneOffsetFromCopenhagen(new Date(`${selectedDay.date.split("T")[0]}T12:00:00Z`)));
    const earlyHourCutoff = 9 + offset;
    const lateHourCutoff = 18 + offset;
    const isQuietHour = (h: number) => (((h - earlyHourCutoff) % 24) + 24) % 24 >= lateHourCutoff - earlyHourCutoff;

    // Generate hour markers with their heights
    const hours: { hour: number; height: number }[] = [];
    let totalHeight = 0;

    for (let h = startHour; h <= endHour; h++) {
      const height = isQuietHour(h) ? earlyHourHeight : hourHeight;
      hours.push({ hour: h, height });
      totalHeight += height;
    }

    return html`
      <div class="schedule-timeline">
        <div class="timeline-header">
          <div class="timeline-time-column"></div>
          <div class="timeline-rooms-header">
            ${rooms.map(
              (room) => html`<div class="timeline-room-header">${room.name}</div>`
            )}
          </div>
        </div>
        <div class="timeline-body" style="height: ${totalHeight}px;">
          <div class="timeline-time-column">
            ${hours.map(
              ({ hour, height }) => {
                const displayHour = hour >= 24 ? hour - 24 : (hour < 0 ? hour + 24 : hour);
                return html`
                  <div class="timeline-hour ${isQuietHour(hour) ? "early-hour" : ""}" style="height: ${height}px;">
                    <span class="timeline-hour-label">${displayHour.toString().padStart(2, "0")}:00</span>
                  </div>
                `;
              }
            )}
          </div>
          <div class="timeline-rooms">
            ${rooms.map((room) => this.#renderTimelineRoom(room, startHour, hours, totalHeight))}
          </div>
        </div>
      </div>
    `;
  }

  #renderTimelineRoom(
    room: SessionizeRoom,
    startHour: number,
    hours: { hour: number; height: number }[],
    totalHeight: number
  ) {
    // Sessions are pre-filtered in willUpdate
    const sessions = this.#getSessionsForRoom(room.id);

    return html`
      <div class="timeline-room-column">
        ${sessions.map((session, index) => {
          const position = this.#getSessionPositionVariable(session, startHour, hours, totalHeight);
          if (!position) return nothing;

          const speakerNames = session.speakers?.map((s) => s.fullName).join(", ") || "";
          const isBreakOrActivity = session.isServiceSession || session.categoryItems.length === 0;
          const startTime = session.startsAt ? this.#formatSessionTime(session.startsAt) : "";
          const endTime = session.endsAt ? this.#formatSessionTime(session.endsAt) : "";

          // Calculate duration in minutes for short break detection
          let durationMinutes = 0;
          if (session.startsAt && session.endsAt) {
            const start = this.#parseDateTime(session.startsAt);
            const end = this.#parseDateTime(session.endsAt);
            if (start && end) {
              durationMinutes = (end.getTime() - start.getTime()) / (1000 * 60);
            }
          }
          const isShortBreak = isBreakOrActivity && durationMinutes <= 15;
          const isShortSession = !isShortBreak && durationMinutes <= 30;
          const audienceLabel = isBreakOrActivity ? null : this.#getSessionAudienceLabel(session);
          const isFreeTicket = !isBreakOrActivity && this.#isAvailableWithFreeTicket(session);

          let top = position.top;
          let height = position.height;
          const isShort = (s: SessionizeSession | undefined) => {
            const a = s?.startsAt ? this.#parseDateTime(s.startsAt) : null;
            const b = s?.endsAt ? this.#parseDateTime(s.endsAt) : null;
            return !!a && !!b && b.getTime() - a.getTime() <= 30 * 60 * 1000;
          };
          const previous = sessions[index - 1];
          const next = sessions[index + 1];
          if (isShortSession && previous && isShort(previous)) {
            const p = this.#getSessionPositionVariable(previous, startHour, hours, totalHeight);
            const gap = p ? position.top - (p.top + p.height) : 0;
            if (gap > 0 && gap < position.height * 0.35) {
              top -= gap * 0.2;
              height += gap * 0.2;
            }
          }
          if (isShortSession && next && isShort(next)) {
            const n = this.#getSessionPositionVariable(next, startHour, hours, totalHeight);
            const gap = n ? n.top - (position.top + position.height) : 0;
            if (gap > 0 && gap < position.height * 0.35) height += gap * 0.2;
          }

          return html`
            <div
              class="timeline-session ${isBreakOrActivity ? "service-session" : ""} ${audienceLabel === "Business" ? "is-business" : ""} ${isShortBreak ? "short-break" : ""} ${isShortSession ? "short-session" : ""} ${isFreeTicket ? "free-ticket" : ""}"
              style="top: ${top}%; height: ${height}%;"
              @click=${() => this.#openSessionDialog(session)}
              role="button"
              tabindex="0"
              @keydown=${(e: KeyboardEvent) => {
                if (e.key === "Enter" || e.key === " ") {
                  e.preventDefault();
                  this.#openSessionDialog(session);
                }
              }}
            >
              ${isShortBreak
                ? html`<span class="session-title-inline" title=${session.title}>${session.title}</span><span class="session-time-inline">${startTime} - ${endTime}</span>`
                : html`
                    ${when(isBreakOrActivity, () => html`<span class="session-kind">Activity</span>`)}
                    <h4 class="session-title" title=${session.title}>${session.title}</h4>
                    ${when(
                      speakerNames,
                      () => html`<p class="session-speakers" title=${speakerNames}>${speakerNames}</p>`
                    )}
                    <div class="session-footer">
                      <p class="session-time">${durationMinutes ? `${durationMinutes} min` : `${startTime} - ${endTime}`}</p>
                      ${this.#renderBadges(session, audienceLabel, isFreeTicket)}
                    </div>
                  `
              }
            </div>
          `;
        })}
      </div>
    `;
  }

  #renderMobileSchedule() {
    const selectedDay = this._schedule[this._selectedDayIndex];
    if (!selectedDay) {
      return html`<div class="empty-state">No schedule available.</div>`;
    }

    return html`
      <div class="schedule-mobile">
        ${selectedDay.timeSlots.map((slot) => {
          const { time, dayOffset } = this.#formatTimeWithDayOffset(slot.slotStart, selectedDay.date);
          return html`
            <div class="mobile-time-slot ${dayOffset !== 0 ? "different-day" : ""}">
              <div class="mobile-time">
                ${time}
                ${this.#renderDayOffsetBadge(dayOffset)}
              </div>
              <div class="mobile-sessions">
                ${slot.rooms
                  .filter((room) => room.session && this.#filteredSessionIds.has(room.session.id))
                  .map((room) => {
                    const isBreakOrActivity = room.session?.isServiceSession || room.session?.categoryItems.length === 0;
                    const audienceLabel = isBreakOrActivity ? null : this.#getSessionAudienceLabel(room.session!);
                    const isFreeTicket = !isBreakOrActivity && this.#isAvailableWithFreeTicket(room.session!);
                    return html`
                      <div
                        class="mobile-session-card ${isBreakOrActivity ? "service-session" : ""} ${isFreeTicket ? "free-ticket" : ""}"
                        @click=${() => room.session && this.#openSessionDialog(room.session)}
                        role="button"
                        tabindex="0"
                        @keydown=${(e: KeyboardEvent) => {
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
                            room.session && this.#openSessionDialog(room.session);
                          }
                        }}
                      >
                        <span class="mobile-room-badge">${room.name}</span>
                        <h4 class="session-title">${room.session?.title}</h4>
                        ${when(
                          room.session?.speakers?.length,
                          () => html`
                            <p class="session-speakers">
                              ${room.session!.speakers.map((s) => s.fullName).join(", ")}
                            </p>
                          `
                        )}
                        <div class="session-footer">
                          ${when(
                            room.session?.startsAt && room.session?.endsAt,
                            () => html`
                              <p class="session-time">
                                ${this.#formatSessionTime(room.session!.startsAt!)} - ${this.#formatSessionTime(room.session!.endsAt!)}
                              </p>
                            `
                          )}
                          ${this.#renderBadges(room.session!, audienceLabel, isFreeTicket)}
                        </div>
                      </div>
                    `;
                  })}
              </div>
            </div>
          `;
        })}
      </div>
    `;
  }

  #renderStatusAnnouncer() {
    return html`
      <div
        class="sr-only"
        role="status"
        aria-live="polite"
        aria-atomic="true"
      >${this._statusMessage}</div>
    `;
  }

  render() {
    return html`
      ${this.#renderStatusAnnouncer()}
      ${this._loading
        ? this.#renderLoading()
        : this._error
          ? this.#renderError()
          : !this._schedule.length
            ? html`<div class="empty-state">No program available.</div>`
            : html`
                <div class="program-container">
                  ${this.#renderFilterBar()}
                  ${this.#renderTabs()}
                  <div class="schedule-desktop">${this.#renderScheduleGrid()}</div>
                  <div class="schedule-mobile-view">${this.#renderMobileSchedule()}</div>
                </div>
              `}
    `;
  }

  static styles = css`
    :host {
      display: block;
    }

    /* Screen reader only - visually hidden but accessible */
    .sr-only {
      position: absolute;
      width: 1px;
      height: 1px;
      padding: 0;
      margin: -1px;
      overflow: hidden;
      clip: rect(0, 0, 0, 0);
      white-space: nowrap;
      border: 0;
    }

    .program-container {
      margin-top: var(--unit-md, 2rem);
    }

    /* Tabs (scroll away) */
    .program-tabs {
      display: flex;
      gap: var(--unit-xs, 0.5rem);
      justify-content: center;
      margin-bottom: var(--unit-md, 1.5rem);
      overflow-x: auto;
      scrollbar-width: none;
    }

    .program-tabs::-webkit-scrollbar {
      display: none;
    }

    .program-tab {
      flex: 0 0 auto;
      padding: 0.6rem 1.75rem;
      background: rgba(40, 58, 151, 0.08);
      border: 0;
      border-radius: var(--radius-pill, 999px);
      cursor: pointer;
      font: inherit;
      font-size: 1.05rem;
      font-weight: 500;
      white-space: nowrap;
      color: var(--color-dark, #1b264f);
      transition: background-color 0.2s ease, color 0.2s ease;
    }

    .program-tab:hover {
      background: rgba(40, 58, 151, 0.16);
    }

    .program-tab.active {
      font-weight: 600;
      background: var(--color-blue, #283a97);
      color: var(--color-white, #fff);
    }

    .program-tab:focus-visible {
      outline: 2px solid var(--color-pink, #f5c1bc);
      outline-offset: 2px;
    }

    /* Sticky filter bar */
    .filter-bar {
      position: sticky;
      top: var(--program-bar-top, 5rem);
      z-index: 40;
      margin-bottom: var(--unit-md, 1.5rem);
      padding: 0.6rem 1rem;
      border: 1px solid transparent;
      border-radius: var(--radius-pill, 999px);
      --bar-fg: var(--color-white, #fff);
      --bar-bg: var(--program-bar-bg, var(--color-blue, #3544b1));
      background: var(--bar-bg);
      color: var(--bar-fg);
      transition: background-color 0.2s ease, color 0.2s ease, box-shadow 0.2s ease;
    }

    .filter-bar.is-stuck {
      border-color: transparent;
      box-shadow: 0 6px 20px rgba(10, 20, 60, 0.25);
    }

    .bar-row {
      display: flex;
      align-items: center;
      gap: 0.75rem;
    }

    .bar-desktop {
      display: none;
      align-items: center;
      gap: 0.75rem;
    }

    .bar-end {
      display: flex;
      align-items: center;
      gap: 0.75rem;
      margin-left: auto;
    }

    .bar-label {
      font-size: 0.9rem;
      opacity: 0.8;
    }

    .session-count {
      font-size: 0.85rem;
      white-space: nowrap;
      opacity: 0.9;
    }

    .ico svg {
      width: 1.1rem;
      height: 1.1rem;
      display: block;
    }

    .segmented {
      display: inline-flex;
      padding: 0.2rem;
      border: 1px solid color-mix(in srgb, var(--bar-fg, currentColor) 35%, transparent);
      border-radius: var(--radius-pill, 999px);
    }

    .segmented button {
      padding: 0.35rem 0.9rem;
      border: 0;
      border-radius: var(--radius-pill, 999px);
      background: transparent;
      color: inherit;
      font: inherit;
      font-size: 0.9rem;
      font-weight: 500;
      cursor: pointer;
    }

    .segmented button.is-on {
      background: var(--bar-fg, var(--color-white, #fff));
      color: var(--bar-bg, var(--color-dark, #1b264f));
    }

    .segmented button:focus-visible,
    .clear-link:focus-visible,
    .filters-button:focus-visible,
    .sheet-close:focus-visible,
    .sheet-done:focus-visible {
      outline: 2px solid var(--color-pink, #f5c1bc);
      outline-offset: 2px;
    }

    .clear-link {
      padding: 0;
      border: 0;
      background: none;
      color: inherit;
      font: inherit;
      font-size: 0.9rem;
      text-decoration: underline;
      cursor: pointer;
    }

    .clear-link:disabled {
      opacity: 0.4;
      cursor: default;
    }

    .filters-button {
      display: inline-flex;
      align-items: center;
      gap: 0.4rem;
      min-height: 2.5rem;
      padding: 0.4rem 0.9rem;
      border: 1px solid color-mix(in srgb, var(--bar-fg, currentColor) 35%, transparent);
      border-radius: var(--radius-pill, 999px);
      background: transparent;
      color: inherit;
      font: inherit;
      font-size: 0.9rem;
      font-weight: 500;
      cursor: pointer;
    }

    .badge {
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
    }

    /* Mobile filter sheet */
    .sheet-backdrop {
      position: fixed;
      inset: 0;
      z-index: 90;
      background: rgba(10, 20, 60, 0.5);
    }

    .sheet {
      position: fixed;
      left: 0;
      right: 0;
      bottom: 0;
      z-index: 91;
      display: flex;
      flex-direction: column;
      max-height: 85dvh;
      border-radius: var(--radius-card, 20px) var(--radius-card, 20px) 0 0;
      background: var(--color-white, #fff);
      color: var(--color-dark, #1b264f);
    }

    .sheet-head,
    .sheet-foot {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 1rem;
      padding: 1rem 1.25rem;
    }

    .sheet-head h2 {
      margin: 0;
      font-size: 1.15rem;
    }

    .sheet-close {
      width: 2.5rem;
      height: 2.5rem;
      border: 0;
      background: none;
      color: inherit;
      font-size: 1.75rem;
      line-height: 1;
      cursor: pointer;
    }

    .sheet-body {
      display: flex;
      flex-direction: column;
      gap: 0.75rem;
      padding: 0 1.25rem 1rem;
      overflow-y: auto;
    }

    .sheet-body .segmented {
      align-self: flex-start;
      border-color: rgba(27, 38, 79, 0.25);
    }

    .sheet-body .segmented button.is-on {
      background: var(--color-dark, #1b264f);
      color: var(--color-white, #fff);
    }

    .sheet-foot {
      border-top: 1px solid rgba(27, 38, 79, 0.12);
    }

    .sheet-done {
      padding: 0.7rem 1.4rem;
      border: 0;
      border-radius: var(--radius-pill, 999px);
      background: var(--color-dark, #1b264f);
      color: var(--color-white, #fff);
      font: inherit;
      font-weight: 600;
      cursor: pointer;
    }

    @media (min-width: 1024px) {
      .bar-desktop {
        display: inline-flex;
      }

      .filters-button {
        display: none;
      }
    }

    @media (max-width: 1023px) {
      .filter-bar {
        top: var(--program-bar-top-mobile, 4rem);
        border-radius: var(--radius-card, 20px);
      }

      .program-tab {
        font-size: 1rem;
        padding: var(--unit-xs, 0.5rem) var(--unit-sm, 1rem);
      }
    }

    /* Desktop Grid */
    .schedule-desktop {
      display: none;
    }

    @media (min-width: 1024px) {
      .schedule-desktop {
        display: block;
      }

      .schedule-mobile-view {
        display: none;
      }
    }

    /* Timeline Layout */
    .schedule-timeline {
      border: 1px solid var(--color-grey-light, #e5e7eb);
      border-radius: var(--border-radius-lg, 8px);
      overflow: clip;
      background: var(--color-white, #fff);
    }

    .timeline-header {
      display: flex;
      background: var(--color-blue, #3544b1);
      color: var(--color-white, #fff);
      position: sticky;
      top: var(--program-rooms-top, 0);
      z-index: 10;
    }

    .timeline-time-column {
      width: 70px;
      flex-shrink: 0;
      box-sizing: border-box;
    }

    .timeline-header .timeline-time-column {
      border-right: 1px solid rgba(255, 255, 255, 0.2);
    }

    .timeline-body .timeline-time-column {
      background: var(--color-grey-light, #f9f9f9);
      border-right: 1px solid var(--color-grey-light, #e5e7eb);
    }

    .timeline-rooms-header {
      display: flex;
      flex: 1;
    }

    .timeline-room-header {
      flex: 1;
      padding: var(--unit, 1rem);
      font-weight: 600;
      text-align: center;
      border-right: 1px solid rgba(255, 255, 255, 0.2);
      min-width: 150px;
      box-sizing: border-box;
    }

    .timeline-room-header:last-child {
      border-right: none;
    }

    .timeline-body {
      display: flex;
      position: relative;
    }

    .timeline-hour {
      display: flex;
      align-items: flex-start;
      justify-content: center;
      padding-top: 0.25rem;
      border-bottom: 1px solid var(--color-grey-light, #e5e7eb);
      box-sizing: border-box;
    }

    .timeline-hour:last-child {
      border-bottom: none;
    }

    .timeline-hour-label {
      font-size: 0.8rem;
      font-weight: 600;
      color: var(--color-dark, #1b264f);
    }

    .timeline-rooms {
      display: flex;
      flex: 1;
      position: relative;
    }

    .timeline-room-column {
      flex: 1;
      position: relative;
      border-right: 1px solid var(--color-grey-light, #e5e7eb);
      min-width: 150px;
      box-sizing: border-box;
    }

    .timeline-room-column:last-child {
      border-right: none;
    }

    .timeline-session {
      position: absolute;
      left: 4px;
      right: 4px;
      min-height: 100px;
      padding: 0.5rem;
      background: var(--program-card-bg, #f7bdbb);
      border: 1px solid transparent;
      border-radius: 12px;
      cursor: pointer;
      overflow: hidden;
      transition: box-shadow 0.2s ease, transform 0.1s ease;
      box-sizing: border-box;
      display: flex;
      flex-direction: column;
      z-index: 1;
    }

    .timeline-session:hover {
      box-shadow: 0 4px 12px rgba(0, 0, 0, 0.15);
      z-index: 5;
    }

    .timeline-session.service-session {
      background: var(--program-activity-bg, #fdeceb);
      border-color: #f7bdbb;
    }

    .timeline-session.is-business {
      background: var(--program-business-bg, var(--color-blue, #283a97));
    }

    .timeline-session.is-business :is(.session-title, .session-speakers, .session-time),
    .timeline-session.is-business.short-session .session-speakers::after {
      color: var(--color-white, #fff);
    }

    .session-kind {
      display: block;
      margin-bottom: 0.15rem;
      font-size: 0.6rem;
      font-weight: 700;
      letter-spacing: 0.06em;
      text-transform: uppercase;
      color: var(--color-dark, #1b264f);
    }

    .timeline-session.short-session {
      min-height: 0;
      padding: 0.25rem 0.5rem 0.2rem;
    }

    .timeline-session.short-session .session-title {
      font-size: 0.73rem;
      margin-bottom: 0;
    }

    .timeline-session.short-session {
      flex-direction: row;
      flex-wrap: wrap;
      align-content: space-between;
      align-items: baseline;
      column-gap: 0.35rem;
    }

    .timeline-session.short-session .session-title {
      flex: 0 0 100%;
      margin-bottom: 0.15rem;
      overflow: visible;
      mask-image: none;
      -webkit-mask-image: none;
    }

    .timeline-session.short-session .session-speakers {
      flex: 0 1 auto;
      min-width: 0;
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
      font-size: 0.65rem;
      margin-bottom: 0;
    }

    .timeline-session.short-session .session-speakers::after {
      content: "·";
      margin-left: 0.35rem;
      color: var(--color-dark-grey, #707070);
    }

    .timeline-session.short-session .session-footer {
      flex: 0 1 auto;
      min-width: 0;
      margin-top: 0;
      display: flex;
      flex-direction: row;
      align-items: baseline;
    }

    .timeline-session.short-session .session-time {
      font-size: 0.65rem;
    }

    .timeline-session.short-break {
      min-height: 0;
      flex-direction: row;
      align-items: center;
      justify-content: center;
      gap: 0.5rem;
      text-align: center;
    }

    .session-title-inline {
      font-size: 0.8rem;
      font-weight: 600;
      color: var(--color-dark, #1b264f);
      white-space: nowrap;
    }

    .session-time-inline {
      font-size: 0.75rem;
      font-weight: 500;
      color: var(--color-grey-dark, #6b7280);
      white-space: nowrap;
    }

    .timeline-session .session-title {
      margin: 0 0 0.25rem;
      font-size: 0.85rem;
      font-weight: 600;
      color: var(--color-dark, #1b264f);
      line-height: 1.2;
      /* Allow title to grow and shrink based on available space */
      flex: 1 1 auto;
      overflow: hidden;
      /* Fade out overflow text */
      mask-image: linear-gradient(to bottom, black calc(100% - 0.5rem), transparent 100%);
      -webkit-mask-image: linear-gradient(to bottom, black calc(100% - 0.5rem), transparent 100%);
    }

    .timeline-session .session-speakers {
      margin: 0 0 0.25rem;
      font-size: 0.75rem;
      color: var(--color-blue, #3544b1);
      flex-shrink: 0;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .timeline-session .session-time {
      margin: 0;
      font-size: 0.7rem;
      font-weight: 500;
      color: var(--color-grey-dark, #6b7280);
    }

    .day-offset-badge {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      padding: 0.1rem 0.4rem;
      background: var(--color-orange, #f59e0b);
      color: var(--color-white, #fff);
      border-radius: var(--border-radius, 4px);
      font-size: 0.7rem;
      font-weight: 700;
      line-height: 1;
    }

    .session-title {
      margin: 0 0 var(--unit-xs, 0.5rem);
      font-size: 0.95rem;
      font-weight: 600;
      color: var(--color-dark, #1b264f);
      line-height: 1.3;
    }

    .session-speakers {
      margin: 0 0 var(--unit-xs, 0.5rem);
      font-size: 0.85rem;
      color: var(--color-blue, #3544b1);
    }

    .session-room {
      margin: 0;
      font-size: 0.8rem;
      color: var(--color-grey, #6b7280);
      display: none;
    }

    /* Mobile View */
    .schedule-mobile-view {
      display: block;
    }

    @media (min-width: 1024px) {
      .schedule-mobile-view {
        display: none;
      }
    }

    .schedule-mobile {
      display: flex;
      flex-direction: column;
      gap: var(--unit-md, 2rem);
    }

    .mobile-time-slot {
      border-left: 3px solid var(--color-blue, #3544b1);
      padding-left: var(--unit, 1rem);
    }

    .mobile-time-slot.different-day {
      border-left-color: var(--color-orange, #f59e0b);
    }

    .mobile-time {
      display: flex;
      align-items: center;
      gap: var(--unit-xs, 0.5rem);
      font-size: 1.1rem;
      font-weight: 700;
      color: var(--color-blue, #3544b1);
      margin-bottom: var(--unit-sm, 0.75rem);
    }

    .mobile-time-slot.different-day .mobile-time {
      color: var(--color-orange, #f59e0b);
    }

    .mobile-sessions {
      display: flex;
      flex-direction: column;
      gap: var(--unit-sm, 0.75rem);
    }

    .mobile-session-card {
      background: var(--color-white, #fff);
      border: 1px solid var(--color-grey-light, #e5e7eb);
      border-radius: var(--border-radius, 6px);
      padding: var(--unit, 1rem);
      cursor: pointer;
      transition: background-color 0.2s ease, box-shadow 0.2s ease;
    }

    .mobile-session-card:hover {
      background: var(--color-grey-light, #f5f5f5);
      box-shadow: 0 2px 8px rgba(0, 0, 0, 0.1);
    }

    .mobile-session-card.service-session {
      background: var(--color-grey-light, #f9f9f9);
      cursor: default;
    }

    .mobile-session-card.service-session:hover {
      box-shadow: none;
    }

    .mobile-room-badge {
      display: inline-block;
      padding: 0.2rem 0.5rem;
      background: var(--color-blue, #3544b1);
      color: var(--color-white, #fff);
      border-radius: var(--border-radius, 4px);
      font-size: 0.75rem;
      font-weight: 600;
      margin-bottom: var(--unit-xs, 0.5rem);
    }

    /* Session footer (time + audience badge) */

    .session-footer {
      display: flex;
      flex-direction: column;
      align-items: flex-start;
      margin-top: auto;
      gap: 0.25rem;
    }

    .session-footer > .session-time {
      margin: 0;
    }

    .timeline-session:not(.short-session):not(.short-break):is(:not(.service-session), :has(.session-speakers)) .session-footer {
      min-height: 2.75rem;
    }

    .session-badges {
      display: flex;
      gap: 0.25rem;
      align-items: center;
      flex-wrap: wrap;
    }

    .audience-badge,
    .free-ticket-badge,
    .topic-badge {
      padding: 0.1rem 0.5rem 0.2rem;
      border-radius: var(--radius-pill, 999px);
      font-size: 0.65rem;
      font-weight: 600;
      line-height: 1;
      white-space: nowrap;
      text-transform: lowercase;
    }

    .audience-badge {
      background: var(--color-dark, #1b264f);
      color: var(--color-white, #fff);
    }

    .free-ticket-badge,
    .topic-badge {
      border: 1px solid var(--color-dark, #1b264f);
      color: var(--color-dark, #1b264f);
      background: var(--color-white, #fff);
    }

    .topic-badge {
      background: transparent;
    }

    .timeline-session.is-business .topic-badge {
      border-color: var(--color-white, #fff);
      color: var(--color-white, #fff);
    }

    .timeline-session.short-session .session-badges {
      display: flex;
      flex-wrap: nowrap;
      overflow: hidden;
      margin: 0 0 0 0.35rem;
    }

    .timeline-session.short-session .session-badges .audience-badge,
    .timeline-session.short-session .session-badges .free-ticket-badge {
      display: none;
    }


    .mobile-session-card.free-ticket {
      border-left: 3px solid var(--color-green, #2bc47a);
    }

    .timeline-session.short-session .audience-badge,
    .timeline-session.short-session .free-ticket-badge {
      font-size: 0.55rem;
      padding: 0.07rem 0.3rem 0.13rem;
    }

    .mobile-session-card .session-title {
      font-size: 1rem;
    }

    .mobile-session-card .session-speakers {
      font-size: 0.9rem;
    }

    .mobile-session-card .session-time {
      margin: var(--unit-xs, 0.5rem) 0 0;
      font-size: 0.8rem;
      font-weight: 500;
      color: var(--color-grey-dark, #6b7280);
    }

    /* Loading & Error */
    .loading {
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      padding: var(--unit-xl, 3rem);
      color: var(--color-grey, #6b7280);
    }

    .spinner {
      width: 40px;
      height: 40px;
      border: 3px solid var(--color-grey-light, #e5e7eb);
      border-top-color: var(--color-blue, #3544b1);
      border-radius: 50%;
      animation: spin 0.8s linear infinite;
    }

    @keyframes spin {
      to {
        transform: rotate(360deg);
      }
    }

    .loading p {
      margin-top: var(--unit, 1rem);
    }

    .error {
      display: flex;
      flex-direction: column;
      align-items: center;
      padding: var(--unit-xl, 3rem);
      color: var(--color-red, #dc2626);
      text-align: center;
    }

    .error button {
      margin-top: var(--unit, 1rem);
      padding: var(--unit-xs, 0.5rem) var(--unit, 1rem);
      background: var(--color-blue, #3544b1);
      color: var(--color-white, #fff);
      border: none;
      border-radius: var(--border-radius, 6px);
      cursor: pointer;
      font-size: 0.875rem;
      transition: background-color 0.2s ease;
    }

    .error button:hover {
      background: var(--color-blue-dark, #2a3690);
    }

    .empty-state {
      text-align: center;
      padding: var(--unit-xl, 3rem);
      color: var(--color-grey, #6b7280);
    }

    /* Mobile styles */
    @media (max-width: 600px) {
      .program-container {
        margin-top: var(--unit, 1rem);
      }

      /* Mobile schedule */
      .mobile-time-slot {
        padding-left: var(--unit-sm, 0.75rem);
      }

      .mobile-time {
        font-size: 1rem;
        margin-bottom: var(--unit-xs, 0.5rem);
      }

      .mobile-sessions {
        gap: var(--unit-xs, 0.5rem);
      }

      .mobile-session-card {
        padding: var(--unit-sm, 0.75rem);
      }

      .mobile-room-badge {
        font-size: 0.7rem;
        padding: 0.15rem 0.4rem;
        margin-bottom: 0.35rem;
      }

      .mobile-session-card .session-title {
        font-size: 0.9rem;
        margin-bottom: 0.25rem;
      }

      .mobile-session-card .session-speakers {
        font-size: 0.8rem;
        margin-bottom: 0.25rem;
      }

      .mobile-session-card .session-time {
        font-size: 0.75rem;
        margin-top: 0.25rem;
      }

      .loading,
      .error,
      .empty-state {
        padding: var(--unit-md, 1.5rem);
      }
    }
  `;
}

declare global {
  interface HTMLElementTagNameMap {
    [elementName]: SessionizeProgramElement;
  }
}
