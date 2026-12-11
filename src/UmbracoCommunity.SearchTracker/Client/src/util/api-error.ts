/**
 * Turns what the generated API client throws into a message for the dashboard's error banner.
 *
 * With `throwOnError`, the client throws the parsed error body rather than an `Error`. After the backoffice's
 * default interceptors that is a ProblemDetails object (`status`, `title`, optional `detail`); a network failure
 * still throws an `Error`.
 */
export function apiErrorMessage(error: unknown): string {
  if (error instanceof Error) return error.message;
  if (typeof error === "string" && error.trim()) return error;
  if (error && typeof error === "object") {
    const { status, title, detail } = error as { status?: unknown; title?: unknown; detail?: unknown };
    const head = [status, title].filter((part) => typeof part === "number" || (typeof part === "string" && part)).join(" ");
    if (head || detail) {
      return typeof detail === "string" && detail ? (head ? `${head}: ${detail}` : detail) : head;
    }
  }
  return "Something went wrong.";
}
