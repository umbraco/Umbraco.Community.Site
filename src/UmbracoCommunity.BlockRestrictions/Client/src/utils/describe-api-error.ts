/**
 * Turns whatever the generated API client threw into a short description for a notification.
 *
 * With `throwOnError`, the client throws the response body rather than an `Error`: usually a
 * ProblemDetails object (from the server, or the backoffice's interceptors for 403/404/gateway
 * errors), sometimes plain text. A request that never reaches the server throws a `TypeError`.
 */
export function describeApiError(error: unknown): string {
  if (error instanceof Error) return error.message;
  if (typeof error === "string" && error) return error;
  if (error && typeof error === "object") {
    const { title, detail, status } = error as { title?: unknown; detail?: unknown; status?: unknown };
    if (typeof title === "string" && title) return title;
    if (typeof detail === "string" && detail) return detail;
    if (typeof status === "number") return `HTTP ${status}`;
  }
  return "Unknown error";
}
