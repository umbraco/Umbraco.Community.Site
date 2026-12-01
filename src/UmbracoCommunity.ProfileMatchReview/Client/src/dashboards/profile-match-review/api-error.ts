import { isProblemDetailsLike } from "@umbraco-cms/backoffice/resources";

// The generated client throws the error body rather than an Error. The backoffice's response interceptors (bound by
// configureClient in the entry point) turn every failed response into ProblemDetails carrying the status code.

/** The HTTP status of a failed API call, or undefined when the request never got a response. */
export function apiErrorStatus(error: unknown): number | undefined {
  return isProblemDetailsLike(error) ? error.status : undefined;
}

/** A short message for a failed API call, shown in the dashboard's error states and notifications. */
export function apiErrorMessage(error: unknown): string {
  if (isProblemDetailsLike(error)) {
    const summary = `${error.status} ${error.title}`;
    return error.detail ? `${summary}: ${error.detail.slice(0, 200)}` : summary;
  }
  if (error instanceof Error) return error.message;
  if (typeof error === "string") return error.slice(0, 200);
  return String(error);
}
