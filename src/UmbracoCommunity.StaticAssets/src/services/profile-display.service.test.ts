import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { ANTIFORGERY_TOKEN_URL, resetAntiforgeryToken } from "./antiforgery";
import {
  isHighlight,
  PACKAGE_HIGHLIGHT_RELEASES,
  PROFILE_HIGHLIGHTS_CHANGED_EVENT,
  ProfileDisplayService,
  type ProfileDisplayItem,
} from "./profile-display.service";

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
}

// Answers the antiforgery token request itself and returns a fresh response for the API call.
function mockApi(apiResponse: () => Response) {
  const fetchMock = vi.fn((input: RequestInfo | URL, _init?: RequestInit) =>
    Promise.resolve(
      String(input) === ANTIFORGERY_TOKEN_URL
        ? json({ token: "test-token", headerName: "RequestVerificationToken" })
        : apiResponse()
    )
  );
  global.fetch = fetchMock as typeof fetch;
  return fetchMock;
}

describe("ProfileDisplayService", () => {
  beforeEach(() => {
    resetAntiforgeryToken();
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("saves the choices with a PUT that carries the antiforgery token", async () => {
    const choices = { hiddenSections: ["blog"], hiddenItemIds: ["b1"], pins: [{ id: "v1", reason: "Proud" }] };
    const fetchMock = mockApi(() => json(choices));

    const result = await ProfileDisplayService.save(choices);

    expect(result).toEqual(choices);
    const [url, init] = fetchMock.mock.calls.find(([input]) => String(input) === "/api/profile/display")!;
    expect(url).toBe("/api/profile/display");
    expect(init?.method).toBe("put");
    expect(JSON.parse(init?.body as string)).toEqual(choices);
    expect(new Headers(init?.headers).get("RequestVerificationToken")).toBe("test-token");
  });

  it("sends only the id and reason of each pin", async () => {
    const choices = { hiddenSections: [], hiddenItemIds: [], pins: [{ id: "b1", reason: null, title: "An old post" }] };
    const fetchMock = mockApi(() => json(choices));

    await ProfileDisplayService.save(choices);

    const [, init] = fetchMock.mock.calls.find(([input]) => String(input) === "/api/profile/display")!;
    expect(JSON.parse(init?.body as string).pins).toEqual([{ id: "b1", reason: null }]);
  });

  it("reports the server's error message", async () => {
    mockApi(() => json({ error: "You can pin up to 3 items." }, 400));

    await expect(ProfileDisplayService.save({ hiddenSections: [], hiddenItemIds: [], pins: [] })).rejects.toThrow(
      "You can pin up to 3 items."
    );
  });

  it("saves the highlight choices with a PUT and tells the page", async () => {
    const stored = { sections: ["blog"], itemIds: ["p1"], defaultSections: ["blog", PACKAGE_HIGHLIGHT_RELEASES] };
    const fetchMock = mockApi(() => json(stored));
    const listener = vi.fn();
    window.addEventListener(PROFILE_HIGHLIGHTS_CHANGED_EVENT, listener);

    const result = await ProfileDisplayService.saveHighlights({ sections: ["blog"], itemIds: ["p1"] });

    window.removeEventListener(PROFILE_HIGHLIGHTS_CHANGED_EVENT, listener);
    expect(result).toEqual(stored);
    const [, init] = fetchMock.mock.calls.find(([input]) => String(input) === "/api/profile/highlights")!;
    expect(init?.method).toBe("put");
    expect(JSON.parse(init?.body as string)).toEqual({ sections: ["blog"], itemIds: ["p1"] });
    expect(new Headers(init?.headers).get("RequestVerificationToken")).toBe("test-token");
    expect((listener.mock.calls[0][0] as CustomEvent).detail).toEqual(stored);
  });

  it("sends null sections to go back to the default highlights", async () => {
    const fetchMock = mockApi(() => json({ sections: null, itemIds: [], defaultSections: [] }));

    await ProfileDisplayService.saveHighlights({ sections: null, itemIds: [] });

    const [, init] = fetchMock.mock.calls.find(([input]) => String(input) === "/api/profile/highlights")!;
    expect(JSON.parse(init?.body as string)).toEqual({ sections: null, itemIds: [] });
  });
});

describe("isHighlight", () => {
  const item = (id: string, group: string, extra: Partial<ProfileDisplayItem> = {}): ProfileDisplayItem => ({
    id,
    title: id,
    date: null,
    group,
    ...extra,
  });
  const blog = item("b1", "blog");
  const issue = item("i1", "issues", { isOutsideHighlights: true });
  const routine = item("p1", "packages", { isOutsideHighlights: true, isRoutineRelease: true });
  const major = item("p2", "packages", { isHighlightRelease: true });

  it("follows the default rule with no sections chosen", () => {
    const defaults = { sections: null, itemIds: [] };
    expect([blog, issue, routine, major].filter((i) => isHighlight(i, i.group!, defaults)).map((i) => i.id)).toEqual([
      "b1",
      "p2",
    ]);
  });

  it("takes only the ticked sections, with packages in two steps", () => {
    const highlights = { sections: ["issues", PACKAGE_HIGHLIGHT_RELEASES], itemIds: [] };
    expect([blog, issue, routine, major].filter((i) => isHighlight(i, i.group!, highlights)).map((i) => i.id)).toEqual([
      "i1",
      "p2",
    ]);
    expect(isHighlight(routine, "packages", { sections: ["packages"], itemIds: [] })).toBe(true);
  });

  it("adds single items, even with no section ticked", () => {
    expect(isHighlight(routine, "packages", { sections: [], itemIds: ["p1"] })).toBe(true);
    expect(isHighlight(blog, "blog", { sections: [], itemIds: ["p1"] })).toBe(false);
  });
});

