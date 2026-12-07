import { describe, expect, it } from "vitest";
import { authorInitials, joinAuthorNames } from "./author-names.js";

describe("joinAuthorNames", () => {
  it("returns an empty string without names", () => {
    expect(joinAuthorNames([])).toBe("");
  });

  it("returns a single name as it is", () => {
    expect(joinAuthorNames(["Jane"])).toBe("Jane");
  });

  it("joins two names with an ampersand", () => {
    expect(joinAuthorNames(["Jane", "Joe"])).toBe("Jane & Joe");
  });

  it("joins three or more names with commas and a final ampersand", () => {
    expect(joinAuthorNames(["Jane", "Joe", "Kim"])).toBe("Jane, Joe & Kim");
  });
});

describe("authorInitials", () => {
  it.each([
    ["Bernadet Goey", "BG"],
    ["Dutch Umbraco Alliance", "DA"],
    ["kim", "K"],
    ["  Jane   (JD) Doe ", "JD"],
  ])("turns %s into %s", (name, expected) => {
    expect(authorInitials(name)).toBe(expected);
  });
});
