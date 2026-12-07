import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { FeedSubmissionElement } from "./dc-feed-submission.element";
import { FeedSubmissionService } from "../../services/feed-submission.service";

if (!customElements.get("dc-feed-submission")) {
  customElements.define("dc-feed-submission", FeedSubmissionElement);
}

async function mount(): Promise<FeedSubmissionElement> {
  const element = new FeedSubmissionElement();
  document.body.appendChild(element);
  await element.updateComplete;
  return element;
}

async function submitForm(element: FeedSubmissionElement, feedUrl: string) {
  const form = element.querySelector<HTMLFormElement>(".dc-feed-submission__form")!;
  const urlInput = form.querySelector<HTMLInputElement>('input[name="feedUrl"]')!;
  urlInput.value = feedUrl;
  form.dispatchEvent(new Event("submit", { cancelable: true, bubbles: true }));
  await element.updateComplete;
}

describe("FeedSubmissionElement", () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  afterEach(() => {
    document.body.innerHTML = "";
  });

  it("renders the form initially", async () => {
    const element = await mount();
    expect(element.querySelector(".dc-feed-submission__form")).not.toBeNull();
    expect(element.querySelector('input[name="feedUrl"]')).not.toBeNull();
    expect(element.querySelector('input[name="githubUsername"]')).not.toBeNull();
  });

  it("has a honeypot field that is hidden from the visual and tab flow", async () => {
    const element = await mount();
    const honeypot = element.querySelector<HTMLInputElement>('input[name="company_website"]');
    expect(honeypot).not.toBeNull();
    expect(honeypot!.getAttribute("tabindex")).toBe("-1");

    const wrapper = element.querySelector(".dc-feed-submission__honeypot");
    expect(wrapper?.getAttribute("aria-hidden")).toBe("true");
    // Must not be removed from layout via display/visibility (naive bots skip those).
    const styles = getComputedStyle(wrapper as Element);
    expect(styles.display).not.toBe("none");
    expect(styles.visibility).not.toBe("hidden");
  });

  it("calls the preview service on submit and renders cards", async () => {
    const posts = [
      {
        id: "1",
        type: "blogPost",
        title: "Hello world",
        url: "https://example.com/post",
        content: "<p>Some content</p>",
        coverImageUrl: "https://example.com/cover.png",
        publishedAt: "2026-01-01T00:00:00Z",
        author: { name: "Jane Doe", avatarUrl: "https://example.com/avatar.png" },
      },
    ];
    const spy = vi
      .spyOn(FeedSubmissionService, "preview")
      .mockResolvedValue({ posts, status: "none" });

    const element = await mount();
    await submitForm(element, "https://example.com/rss.xml");

    expect(spy).toHaveBeenCalledWith(
      "https://example.com/rss.xml",
      undefined,
      undefined,
      ""
    );

    const cards = element.querySelectorAll(".dc-community-blogs__card");
    expect(cards).toHaveLength(1);
    expect(element.querySelector(".dc-community-blogs__title")?.textContent).toContain(
      "Hello world"
    );
  });

  it("shows every author of a post, with an avatar each", async () => {
    const posts = [
      {
        id: "1",
        type: "blogPost",
        title: "Written together",
        url: "https://example.com/post",
        publishedAt: "2026-01-01T00:00:00Z",
        author: { name: "Jane Doe", avatarUrl: "https://example.com/jane.png" },
        authors: [
          { name: "Jane Doe", avatarUrl: "https://example.com/jane.png" },
          { name: "Joe Bloggs", avatarUrl: null as unknown as string },
          { name: "Kim Lee" },
        ],
      },
    ];
    vi.spyOn(FeedSubmissionService, "preview").mockResolvedValue({ posts, status: "none" });

    const element = await mount();
    await submitForm(element, "https://example.com/rss.xml");

    expect(element.querySelector(".dc-community-blogs__author")?.textContent).toContain(
      "by Jane Doe, Joe Bloggs & Kim Lee"
    );
    const avatars = [...element.querySelectorAll<HTMLElement>(".dc-community-blogs__avatar")];
    expect(avatars).toHaveLength(3);
    expect(avatars[0].getAttribute("src")).toBe("https://example.com/jane.png");
    expect(avatars[0].getAttribute("alt")).toBe("");
    expect(avatars[1].textContent).toBe("JB");
    expect(avatars[1].getAttribute("aria-hidden")).toBe("true");
    expect(avatars[2].textContent).toBe("KL");
  });

  it("shows at most three avatars and a +N bubble for the rest", async () => {
    const posts = [
      {
        id: "1",
        type: "blogPost",
        title: "Written by many",
        url: "https://example.com/post",
        publishedAt: "2026-01-01T00:00:00Z",
        authors: ["Ann A", "Ben B", "Cat C", "Dan D", "Eve E"].map((name) => ({ name })),
      },
    ];
    vi.spyOn(FeedSubmissionService, "preview").mockResolvedValue({ posts, status: "none" });

    const element = await mount();
    await submitForm(element, "https://example.com/rss.xml");

    const avatars = [...element.querySelectorAll(".dc-community-blogs__avatar")].map((a) => a.textContent);
    expect(avatars).toEqual(["AA", "BB", "CC", "+2"]);
  });

  it("falls back to the single author when the API sends no author list", async () => {
    const posts = [
      {
        id: "1",
        type: "blogPost",
        title: "Solo",
        url: "https://example.com/post",
        publishedAt: "2026-01-01T00:00:00Z",
        author: { name: "Jane Doe" },
      },
    ];
    vi.spyOn(FeedSubmissionService, "preview").mockResolvedValue({ posts, status: "none" });

    const element = await mount();
    await submitForm(element, "https://example.com/rss.xml");

    expect(element.querySelector(".dc-community-blogs__author")?.textContent).toContain("by Jane Doe");
    const avatars = element.querySelectorAll(".dc-community-blogs__avatar");
    expect(avatars).toHaveLength(1);
    expect(avatars[0].getAttribute("src")).toBe("/img/community-blogs/placeholder-avatar.svg");
  });

  it("shows the shared blog a post comes from after the authors", async () => {
    const posts = [
      {
        id: "1",
        type: "blogPost",
        title: "Joint post",
        url: "https://24days.in/umbraco-cms/2026/post/",
        publishedAt: "2026-12-05T00:00:00Z",
        author: { name: "Jane Doe" },
        source: { id: "24days", name: "24 Days In Umbraco", url: "https://24days.in/umbraco-cms/" },
      },
      {
        id: "2",
        type: "blogPost",
        title: "Personal post",
        url: "https://example.com/post",
        publishedAt: "2026-12-04T00:00:00Z",
        author: { name: "Jane Doe" },
        source: null,
      },
    ];
    vi.spyOn(FeedSubmissionService, "preview").mockResolvedValue({ posts, status: "none" });

    const element = await mount();
    await submitForm(element, "https://example.com/rss.xml");

    const metas = element.querySelectorAll(".dc-community-blogs__meta");
    expect(metas).toHaveLength(2);
    const source = metas[0].querySelector(".dc-community-blogs__source");
    expect(source?.textContent?.trim()).toBe("Written for 24 Days In Umbraco");
    // No link inside the preview card, which is a link itself.
    expect(source?.querySelector("a")).toBeNull();
    expect(metas[1].querySelector(".dc-community-blogs__source")).toBeNull();
  });

  it("hides the submit button and shows a prominent message when the feed is already listed", async () => {
    vi.spyOn(FeedSubmissionService, "preview").mockResolvedValue({ posts: [], status: "listed" });

    const element = await mount();
    await submitForm(element, "https://example.com/rss.xml");

    const callout = element.querySelector(".dc-feed-submission__status--success");
    expect(callout?.textContent).toContain("You're all set");
    expect(callout?.textContent).toContain("already set up");
    const buttons = [...element.querySelectorAll(".dc-feed-submission__actions button")];
    expect(buttons.some((button) => button.textContent?.includes("Submit for inclusion"))).toBe(
      false
    );
  });

  it("shows an update button and a note when the feed has a pending submission", async () => {
    vi.spyOn(FeedSubmissionService, "preview").mockResolvedValue({ posts: [], status: "pending" });

    const element = await mount();
    await submitForm(element, "https://example.com/rss.xml");

    expect(
      element.querySelector(".dc-feed-submission__status--callout")?.textContent
    ).toContain("pending submission");
    const buttons = [...element.querySelectorAll(".dc-feed-submission__actions button")];
    expect(buttons.some((button) => button.textContent?.includes("Update my submission"))).toBe(
      true
    );
  });

  it("shows the error state when preview rejects", async () => {
    vi.spyOn(FeedSubmissionService, "preview").mockRejectedValue(
      new Error("Feed could not be reached")
    );

    const element = await mount();
    await submitForm(element, "https://example.com/broken.xml");

    const error = element.querySelector(".dc-feed-submission__status--error");
    expect(error).not.toBeNull();
    expect(error?.textContent).toContain("Feed could not be reached");
  });
});
