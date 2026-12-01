import type { ProblemDetails } from "../../api/types.gen.js";

/**
 * Turns whatever the generated client threw into a message for the error banner or toast: a network failure
 * (an Error), a ProblemDetails body (the API's own for 400/409, or the backoffice's error interceptor's for
 * other statuses), or a plain-text body.
 */
export function errorMessage(error: unknown): string {
  if (error instanceof Error) return error.message;
  if (typeof error === "object" && error !== null) {
    const { title, detail } = error as ProblemDetails;
    if (typeof title === "string" && title !== "") {
      return typeof detail === "string" && detail !== "" ? `${title}: ${detail}` : title;
    }
  }
  // Cap the raw body: error responses can be full HTML/stack-trace pages.
  if (typeof error === "string" && error !== "") return error.slice(0, 200);
  return "The request failed.";
}
