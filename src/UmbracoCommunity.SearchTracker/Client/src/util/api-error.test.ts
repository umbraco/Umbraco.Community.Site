import { describe, expect, it } from "vitest";
import { apiErrorMessage } from "./api-error.js";

describe("apiErrorMessage", () => {
  it("uses an Error's message", () => {
    expect(apiErrorMessage(new TypeError("Failed to fetch"))).toBe("Failed to fetch");
  });

  it("formats ProblemDetails with status, title and detail", () => {
    expect(apiErrorMessage({ status: 400, title: "Bad Request", detail: "term is required" })).toBe(
      "400 Bad Request: term is required",
    );
  });

  it("formats ProblemDetails without detail", () => {
    expect(apiErrorMessage({ status: 500, title: "Internal Server Error" })).toBe("500 Internal Server Error");
  });

  it("uses a plain text error body", () => {
    expect(apiErrorMessage("Nope")).toBe("Nope");
  });

  it("falls back for anything else", () => {
    expect(apiErrorMessage({})).toBe("Something went wrong.");
    expect(apiErrorMessage(undefined)).toBe("Something went wrong.");
  });
});
