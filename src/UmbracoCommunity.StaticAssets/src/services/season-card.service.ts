import { ServiceBase } from "./service-base";

/** One of a member's season cards, as the season card API returns it. */
export interface SeasonCard {
  animalName: string;
  reason: string;
  /** The sanitised drawing, already labelled for display (role="img", aria-label). */
  svg: string;
  /** The card's own public page. */
  shareUrl: string | null;
  /** A few personal sentences under the reason; null on cards made before there were stories. */
  story?: string | null;
}

/** The API's answer when a member makes a card: the new card and how many more they can make this season. */
export interface SeasonCardCreated {
  card: SeasonCard;
  cardsLeft: number;
}

const FALLBACK_ERROR = "We couldn't draw your card just now. Please try again later.";

/** Thrown when the member has already made all their cards for the season (HTTP 409). */
export class SeasonCardLimitError extends Error {
  constructor(message: string) {
    super(message);
    this.name = "SeasonCardLimitError";
  }
}

export class SeasonCardService extends ServiceBase {
  static readonly URL = "/api/profile/season-card";

  /**
   * Makes the signed-in member's next card for the open season. Throws a `SeasonCardLimitError` once they have made
   * all their cards, and an `Error` with the server's message for any other refusal; their cards are then unchanged.
   */
  static async create(): Promise<SeasonCardCreated> {
    const response = await ServiceBase.post(this.URL, {});
    if (!response.ok) {
      const message = await this.errorMessage(response);
      throw response.status === 409 ? new SeasonCardLimitError(message) : new Error(message);
    }
    return response.json();
  }

  /** The `error` of a refusal's JSON body, or a generic message when there is none. */
  static async errorMessage(response: Response): Promise<string> {
    try {
      const body = await response.json();
      if (body && typeof body.error === "string" && body.error) {
        return body.error;
      }
    } catch {
      // Fall through to the generic message when the body isn't the expected JSON shape.
    }
    return FALLBACK_ERROR;
  }
}
