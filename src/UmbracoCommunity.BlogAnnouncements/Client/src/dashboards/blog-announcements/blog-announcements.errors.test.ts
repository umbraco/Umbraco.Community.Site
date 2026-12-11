import { describe, it, expect } from "vitest";
import { errorMessage } from "./blog-announcements.errors.js";

describe("errorMessage", () => {
  it("uses an Error's message", () => {
    expect(errorMessage(new TypeError("Failed to fetch"))).toBe("Failed to fetch");
  });

  it("joins a ProblemDetails title and detail", () => {
    expect(errorMessage({ title: "Delivery in progress", detail: "A delivery for this post is already in flight.", status: 409 }))
      .toBe("Delivery in progress: A delivery for this post is already in flight.");
  });

  it("uses a ProblemDetails title alone when there is no detail", () => {
    expect(errorMessage({ type: "NotFound", title: "Not Found", status: 404 })).toBe("Not Found");
  });

  it("caps a plain-text body at 200 characters", () => {
    expect(errorMessage("x".repeat(500))).toHaveLength(200);
  });

  it("falls back to a generic message", () => {
    expect(errorMessage({})).toBe("The request failed.");
  });
});
