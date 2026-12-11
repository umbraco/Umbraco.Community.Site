/**
 * The `detail` of a ProblemDetails error thrown by the generated API client (it throws the error body, which the
 * backoffice's interceptors normalise to ProblemDetails), or `undefined` when there is none.
 */
export function problemDetail(error: unknown): string | undefined {
  return error && typeof error === "object" && "detail" in error && typeof error.detail === "string"
    ? error.detail
    : undefined;
}

/** The HTTP status of a ProblemDetails error thrown by the generated API client, if it has one. */
export function problemStatus(error: unknown): number | undefined {
  return error && typeof error === "object" && "status" in error && typeof error.status === "number"
    ? error.status
    : undefined;
}

/** The `title` of a ProblemDetails error thrown by the generated API client, if it has one. */
export function problemTitle(error: unknown): string | undefined {
  return error && typeof error === "object" && "title" in error && typeof error.title === "string"
    ? error.title
    : undefined;
}
