import { ServiceBase } from "./service-base";

// Keep in sync with ProfileDisplay.MaxPinnedItems.
export const MAX_PINNED_ITEMS = 3;

// Keep in sync with ProfileDisplay.MaxPinReasonLength.
export const MAX_PIN_REASON_LENGTH = 200;

// Keep in sync with ProfileHighlights.PackageHighlightReleases: a package's first and major releases, without routine ones.
export const PACKAGE_HIGHLIGHT_RELEASES = "packages-highlights";

// Keep in sync with ProfileHighlights.SectionKeys: every key a member can tick, in the order the server stores them.
export const HIGHLIGHT_SECTION_KEYS = [
  "blog",
  "forum",
  "packages",
  "pullrequests",
  "issues",
  "meetups",
  "videos",
  "social",
  "other",
  PACKAGE_HIGHLIGHT_RELEASES,
];

// Keep in sync with ProfileHighlights.MaxHighlightedItems.
export const MAX_HIGHLIGHTED_ITEMS = 500;

/** A preview card for an item: our stored copy of its page's picture, its title and description. */
export interface ProfileDisplayCard {
  imageUrl: string;
  title: string;
  description?: string | null;
}

/**
 * An item in one of the member's activity sections. Besides its id, title and date it carries what the profile's timeline
 * draws for it (built server side from the same timeline entry the profile page renders); those fields are optional
 * so an older response still works.
 */
export interface ProfileDisplayItem {
  id: string;
  title: string;
  date: string | null;
  /** The activity section it comes from. */
  group?: string;
  /** The kind icon (see svg/profile-kind-icons.ts). */
  iconKey?: string;
  url?: string | null;
  /** The short line of context after the date. */
  meta?: string | null;
  description?: string | null;
  /** A routine package release, which the timeline's highlights leave out. */
  isRoutineRelease?: boolean;
  /** What the timeline's highlights leave out: routine package releases and GitHub issues. */
  isOutsideHighlights?: boolean;
  /** A package's first or major release. */
  isHighlightRelease?: boolean;
  /** Its preview card when one is ready; null for a plain line. */
  card?: ProfileDisplayCard | null;
  /** The month it is listed under, as yyyy-MM; null when it has no date. */
  monthKey?: string | null;
  /** The month heading, e.g. "Mar 2026". */
  monthLabel?: string | null;
  /** Its place on the whole timeline across every section, from 0 (the newest). */
  order?: number;
}

// Mirrors ProfileTimeline.IconKey, for an item that comes without its icon.
const sectionIcons: Record<string, string> = {
  blog: "blog",
  videos: "video",
  packages: "package",
  meetups: "meetup",
  forum: "forum",
  social: "social",
  pullrequests: "pullrequest",
  issues: "issue",
};

/** The icon for an item: its own, otherwise its section's. */
export const itemIconKey = (item: ProfileDisplayItem, sectionKey: string): string =>
  item.iconKey ?? sectionIcons[item.group ?? sectionKey] ?? "other";

/** One activity section of the member's profile, with every item in it (hidden ones too). */
export interface ProfileDisplaySection {
  key: string;
  label: string;
  items: ProfileDisplayItem[];
}

export interface ProfilePin {
  id: string;
  reason: string | null;
  /** The title kept with the pin, so it can be shown once the item is no longer in the member's recent activity. */
  title?: string | null;
}

/** What the member has chosen their profile's activity sections show. Pins are in display order. */
export interface ProfileDisplayChoices {
  hiddenSections: string[];
  hiddenItemIds: string[];
  pins: ProfilePin[];
}

/**
 * What the member's timeline highlights are made of (see ProfileHighlights): the ticked section keys (null for the
 * default; empty for none, leaving only the items added one by one) and the single items added.
 */
export interface ProfileHighlightChoices {
  sections: string[] | null;
  itemIds: string[];
}

/** The highlight choices as stored, with the keys the default highlights amount to. */
export interface ProfileHighlights extends ProfileHighlightChoices {
  defaultSections: string[];
}

export interface ProfileDisplay {
  sections: ProfileDisplaySection[];
  choices: ProfileDisplayChoices;
  /** Missing from an older response; treat as the default. */
  highlights?: ProfileHighlights | null;
  /** True while the member's older activity is still being fetched: the sections then hold only the usual items. */
  isLoadingOlderActivity?: boolean;
}

/**
 * True when the item is in the member's highlights, as on the profile (ProfileHighlights.IsHighlight): added one by
 * one, or in a ticked section (Packages = every release, PACKAGE_HIGHLIGHT_RELEASES = first and major releases only),
 * or, with the default, not left out by the default rule.
 */
export const isHighlight = (item: ProfileDisplayItem, sectionKey: string, highlights: ProfileHighlightChoices): boolean => {
  if (highlights.itemIds.includes(item.id)) return true;
  if (highlights.sections === null) return !item.isOutsideHighlights;
  if (highlights.sections.includes(item.group ?? sectionKey)) return true;
  return !!item.isHighlightRelease && highlights.sections.includes(PACKAGE_HIGHLIGHT_RELEASES);
};

/** The window event that says the member's highlight choices changed, with the choices as stored. */
export const PROFILE_HIGHLIGHTS_CHANGED_EVENT = "dc-profile-highlights-changed";

/** Tells the page what the highlights are made of now (see PROFILE_HIGHLIGHTS_CHANGED_EVENT). */
const announceHighlights = (highlights: ProfileHighlights) => {
  window.dispatchEvent(new CustomEvent<ProfileHighlights>(PROFILE_HIGHLIGHTS_CHANGED_EVENT, { detail: highlights }));
};

export class ProfileDisplayService extends ServiceBase {
  private static readonly BASE_URL = "/api/profile/display";
  private static readonly HIGHLIGHTS_URL = "/api/profile/highlights";

  /** The member's activity sections and their stored choices. */
  static async load(): Promise<ProfileDisplay> {
    const response = await ServiceBase.get(this.BASE_URL);
    if (!response.ok) throw new Error(await this.#errorMessage(response));
    return response.json();
  }

  /** Replaces the member's choices and returns them as stored. */
  static async save(choices: ProfileDisplayChoices): Promise<ProfileDisplayChoices> {
    // The server keeps each pinned item's title itself; only the id and reason are sent.
    const response = await ServiceBase.put(this.BASE_URL, {
      ...choices,
      pins: choices.pins.map(({ id, reason }) => ({ id, reason })),
    });
    if (!response.ok) throw new Error(await this.#errorMessage(response));
    return response.json();
  }

  /** Replaces what the member's highlights are made of, returns it as stored and tells the page (see PROFILE_HIGHLIGHTS_CHANGED_EVENT). */
  static async saveHighlights(choices: ProfileHighlightChoices): Promise<ProfileHighlights> {
    const response = await ServiceBase.put(this.HIGHLIGHTS_URL, { sections: choices.sections, itemIds: choices.itemIds });
    if (!response.ok) throw new Error(await this.#errorMessage(response));
    const stored: ProfileHighlights = await response.json();
    announceHighlights(stored);
    return stored;
  }

  static async #errorMessage(response: Response): Promise<string> {
    try {
      const body = await response.json();
      if (body && typeof body.error === "string" && body.error) {
        return body.error;
      }
    } catch {
      // Fall through to statusText when the body isn't the expected JSON shape.
    }
    return response.statusText;
  }
}
