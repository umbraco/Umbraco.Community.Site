// The generated client throws the (ProblemDetails-shaped) error body rather than an Error,
// so this turns whatever was thrown into the "status title: detail" text the dashboard shows.
export function apiErrorMessage(error: unknown): string {
  if (error instanceof Error) return error.message;
  if (typeof error === "string") return error;
  if (error && typeof error === "object") {
    const { status, title, detail } = error as { status?: unknown; title?: unknown; detail?: unknown };
    const head = [status, title].filter((part) => part !== undefined && part !== null && part !== "").join(" ");
    const tail = typeof detail === "string" && detail ? detail : "";
    if (head && tail) return `${head}: ${tail}`;
    if (head || tail) return head || tail;
  }
  return "Request failed.";
}

// The backoffice replaces every 403 body with its own generic permissions message, so the
// server's explanation never arrives. Callers check this and say what access was missing.
export function isForbidden(error: unknown): boolean {
  return !!error && typeof error === "object" && (error as { status?: unknown }).status === 403;
}
