import { apiErrorMessage, isForbidden } from "./api-errors.js";

describe("apiErrorMessage", () => {
  it("uses an Error's message", () => {
    expect(apiErrorMessage(new TypeError("Failed to fetch"))).toBe("Failed to fetch");
  });

  it("uses a string as is", () => {
    expect(apiErrorMessage("boom")).toBe("boom");
  });

  it("formats ProblemDetails as status, title and detail", () => {
    expect(apiErrorMessage({ status: 400, title: "Bad Request", detail: "Path is required." })).toBe(
      "400 Bad Request: Path is required.",
    );
  });

  it("leaves out an empty title (HTTP/2 has no status text)", () => {
    expect(apiErrorMessage({ status: 409, title: "", detail: "Duplicate." })).toBe("409: Duplicate.");
  });

  it("formats ProblemDetails without a detail", () => {
    expect(apiErrorMessage({ status: 404, title: "Not Found" })).toBe("404 Not Found");
  });

  it("falls back to a generic message", () => {
    expect(apiErrorMessage({})).toBe("Request failed.");
    expect(apiErrorMessage(undefined)).toBe("Request failed.");
  });
});

describe("isForbidden", () => {
  it("is true for a 403 ProblemDetails", () => {
    expect(isForbidden({ status: 403, title: "Forbidden", type: "Unauthorized" })).toBe(true);
  });

  it("is false for other statuses and non-objects", () => {
    expect(isForbidden({ status: 409, title: "Conflict" })).toBe(false);
    expect(isForbidden("403")).toBe(false);
    expect(isForbidden(undefined)).toBe(false);
  });
});
