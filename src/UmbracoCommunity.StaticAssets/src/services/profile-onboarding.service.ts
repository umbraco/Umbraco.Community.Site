import { ServiceBase } from "./service-base";
import { antiforgeryFetch } from "./antiforgery";

// Keep in sync with AvatarUploadService.MaxBytes, so the avatar editor fails fast client-side.
export const MAX_AVATAR_BYTES = 5_000_000;
export const MAX_AVATAR_MB = MAX_AVATAR_BYTES / 1_000_000;

// Keep in sync with ProfileText.MaxBioLength.
export const MAX_BIO_LENGTH = 280;

// Keep in sync with ProfileText.MaxHeadlineLength.
export const MAX_HEADLINE_LENGTH = 100;

// Keep in sync with ProfileText.MaxDisplayNameLength.
export const MAX_DISPLAY_NAME_LENGTH = 60;

// Keep in sync with the empty-name message in ProfileApiController.UpdateDisplayName.
export const EMPTY_NAME_MESSAGE = "Please enter your name. It can't be empty.";

/**
 * Dispatched on window after the signed-in member's avatar is uploaded or removed, so other
 * parts of the page (such as the header avatar) can show the new image straight away.
 */
export const PROFILE_AVATAR_CHANGED_EVENT = "dc-profile-avatar-changed";

export interface ProfileAvatarChangedDetail {
  avatarUrl: string;
}

function notifyAvatarChanged(avatarUrl: string): void {
  window.dispatchEvent(
    new CustomEvent<ProfileAvatarChangedDetail>(PROFILE_AVATAR_CHANGED_EVENT, { detail: { avatarUrl } })
  );
}

/**
 * Dispatched on window after the member's display name, headline or bio is saved, with the details as now shown on
 * their profile, so a preview of the profile on the page (the account page's header) can follow.
 */
export const PROFILE_DETAILS_CHANGED_EVENT = "dc-profile-details-changed";

// Keep in sync with ProfileSlug.MaxLength.
export const MAX_SLUG_LENGTH = 39;

// Keep in sync with ProfileSlug's pattern (GitHub's username rules).
const SLUG_PATTERN = /^[a-z\d](?:[a-z\d]|-(?=[a-z\d])){0,38}$/;

// Keep in sync with the invalid-address message in ProfileApiController.UpdateSlug.
export const INVALID_SLUG_MESSAGE = `Use letters, numbers and single hyphens, up to ${MAX_SLUG_LENGTH} characters, not starting or ending with a hyphen.`;

/** A profile address as the member typed it, trimmed and lower-cased (as the server stores it). */
export function normalizeSlug(value: string): string {
  return value.trim().toLowerCase();
}

/** True when a normalised address follows the rules, so it is worth sending. */
export function isValidSlug(slug: string): boolean {
  return SLUG_PATTERN.test(slug);
}

/**
 * Dispatched on window after the member changes their profile address, with the new address and full URL, so every
 * link to the profile on the page can follow.
 */
export const PROFILE_ADDRESS_CHANGED_EVENT = "dc-profile-address-changed";

export interface ProfileAddressChangedDetail {
  slug: string;
  url: string;
}

/** Dispatched on window after the member shows or hides their profile. */
export const PROFILE_VISIBILITY_CHANGED_EVENT = "dc-profile-visibility-changed";

export interface ProfileVisibilityChangedDetail {
  visible: boolean;
}

function notifyDetailsChanged(details: ProfileDetails): void {
  window.dispatchEvent(new CustomEvent<ProfileDetails>(PROFILE_DETAILS_CHANGED_EVENT, { detail: details }));
}

/**
 * The member's display name, headline and bio, as returned after any of them is saved: always the member's own text,
 * never a GitHub fallback. A null headline or bio is not shown on the profile.
 */
export interface ProfileDetails {
  displayName: string;
  headline: string | null;
  bio: string | null;
}

export class ProfileOnboardingService extends ServiceBase {
  private static readonly BASE_URL = "/api/profile";

  /** Saves the member's own bio. An empty bio clears it, so no bio is shown. */
  static async updateBio(bio: string): Promise<ProfileDetails> {
    const response = await ServiceBase.put(`${this.BASE_URL}/bio`, { bio: bio.trim() || null });
    if (!response.ok) throw new Error(await this.#errorMessage(response));
    const details: ProfileDetails = await response.json();
    notifyDetailsChanged(details);
    return details;
  }

  /** Saves the member's own headline. An empty headline clears it, so no headline is shown. */
  static async updateHeadline(headline: string): Promise<ProfileDetails> {
    const response = await ServiceBase.put(`${this.BASE_URL}/headline`, { headline: headline.trim() || null });
    if (!response.ok) throw new Error(await this.#errorMessage(response));
    const details: ProfileDetails = await response.json();
    notifyDetailsChanged(details);
    return details;
  }

  /**
   * Saves the member's own display name. A name is required: an empty one is refused here, without a request, and
   * by the server.
   */
  static async updateDisplayName(displayName: string): Promise<ProfileDetails> {
    const name = displayName.trim();
    if (!name) throw new Error(EMPTY_NAME_MESSAGE);
    const response = await ServiceBase.put(`${this.BASE_URL}/display-name`, { displayName: name });
    if (!response.ok) throw new Error(await this.#errorMessage(response));
    const details: ProfileDetails = await response.json();
    notifyDetailsChanged(details);
    return details;
  }

  /**
   * Changes the address of the member's public profile and returns it as stored. An address that breaks the rules is
   * refused here, without a request, and by the server; one another member uses is refused by the server.
   */
  static async updateSlug(slug: string): Promise<string> {
    const normalized = normalizeSlug(slug);
    if (!isValidSlug(normalized)) throw new Error(INVALID_SLUG_MESSAGE);
    const response = await ServiceBase.put(`${this.BASE_URL}/slug`, { slug: normalized });
    if (!response.ok) throw new Error(await this.#errorMessage(response));
    const result: { slug: string } = await response.json();
    return result.slug;
  }

  /** Shows or hides the current member's profile. */
  static async setProfileVisible(visible: boolean): Promise<void> {
    const response = await ServiceBase.put(`${this.BASE_URL}/visibility`, { visible });
    if (!response.ok) throw new Error(await this.#errorMessage(response));
    window.dispatchEvent(
      new CustomEvent<ProfileVisibilityChangedDetail>(PROFILE_VISIBILITY_CHANGED_EVENT, { detail: { visible } })
    );
  }

  /** Lists the current member's profile in the profile directory or keeps it out; the profile stays as public as it is. */
  static async setListedInDirectory(listed: boolean): Promise<void> {
    const response = await ServiceBase.put(`${this.BASE_URL}/directory-listing`, { listed });
    if (!response.ok) throw new Error(await this.#errorMessage(response));
  }

  static async uploadAvatar(file: File): Promise<{ avatarUrl: string; hasCustomAvatar: boolean }> {
    const formData = new FormData();
    formData.append("file", file);
    // Not ServiceBase.put — that always JSON-encodes the body. A multipart file upload
    // needs FormData with no explicit Content-Type (the browser sets the boundary).
    // antiforgeryFetch still adds the antiforgery token header.
    const response = await antiforgeryFetch(`${this.BASE_URL}/avatar`, {
      method: "put",
      body: formData,
    });
    if (!response.ok) throw new Error(await this.#errorMessage(response));
    const result: { avatarUrl: string; hasCustomAvatar: boolean } = await response.json();
    notifyAvatarChanged(result.avatarUrl);
    return result;
  }

  static async removeAvatar(): Promise<{ avatarUrl: string; hasCustomAvatar: boolean }> {
    const response = await ServiceBase.delete(`${this.BASE_URL}/avatar`);
    if (!response.ok) throw new Error(await this.#errorMessage(response));
    const result: { avatarUrl: string; hasCustomAvatar: boolean } = await response.json();
    notifyAvatarChanged(result.avatarUrl);
    return result;
  }

  /**
   * Deletes the signed-in member's account and signs them out. `confirmation` is the GitHub username they typed; the
   * server checks it again. Rejects with the server's message when it refuses or fails (nothing is deleted then).
   */
  static async deleteAccount(confirmation: string): Promise<void> {
    const response = await ServiceBase.delete(`${this.BASE_URL}/account`, { confirmation: confirmation.trim() });
    if (!response.ok) throw new Error(await this.#errorMessage(response));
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
