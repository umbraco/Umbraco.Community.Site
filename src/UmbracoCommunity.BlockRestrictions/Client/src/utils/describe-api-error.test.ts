import { describeApiError } from "./describe-api-error.js";

describe("describeApiError", () => {
  it("uses a ProblemDetails title", () => {
    expect(describeApiError({ type: "x", status: 500, title: "Internal Server Error" })).toBe(
      "Internal Server Error",
    );
  });

  it("falls back to the detail, then the status", () => {
    expect(describeApiError({ detail: "Something broke" })).toBe("Something broke");
    expect(describeApiError({ status: 502 })).toBe("HTTP 502");
  });

  it("uses a plain-text body or an Error's message", () => {
    expect(describeApiError("No file uploaded.")).toBe("No file uploaded.");
    expect(describeApiError(new TypeError("Failed to fetch"))).toBe("Failed to fetch");
  });

  it("never returns an empty description", () => {
    expect(describeApiError({})).toBe("Unknown error");
    expect(describeApiError("")).toBe("Unknown error");
    expect(describeApiError(undefined)).toBe("Unknown error");
  });
});
