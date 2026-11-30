import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { AccountDeleteElement, confirmationMatches } from "./dc-account-delete.element";
import { ProfileOnboardingService } from "../../services/profile-onboarding.service";

if (!customElements.get("dc-account-delete")) {
  customElements.define("dc-account-delete", AccountDeleteElement);
}

async function mount(handle = "octocat", homeUrl = "/home/"): Promise<{ element: AccountDeleteElement; navigate: ReturnType<typeof vi.fn> }> {
  const element = new AccountDeleteElement();
  element.handle = handle;
  element.homeUrl = homeUrl;
  const navigate = vi.fn();
  element.navigate = navigate;
  document.body.appendChild(element);
  await element.updateComplete;
  return { element, navigate };
}

function input(element: AccountDeleteElement): HTMLInputElement {
  return element.querySelector<HTMLInputElement>("input")!;
}

function button(element: AccountDeleteElement): HTMLButtonElement {
  return element.querySelector<HTMLButtonElement>("button[type=submit]")!;
}

async function type(element: AccountDeleteElement, value: string) {
  const field = input(element);
  field.value = value;
  field.dispatchEvent(new Event("input"));
  await element.updateComplete;
}

async function submit(element: AccountDeleteElement) {
  element.querySelector("form")!.dispatchEvent(new Event("submit", { cancelable: true }));
  // Let the awaited service call settle, then the re-render.
  await new Promise((resolve) => setTimeout(resolve, 0));
  await element.updateComplete;
}

describe("confirmationMatches", () => {
  it("matches the handle without case, spaces around it or a leading @", () => {
    expect(confirmationMatches("octocat", "octocat")).toBe(true);
    expect(confirmationMatches("  OctoCat ", "octocat")).toBe(true);
    expect(confirmationMatches("@octocat", "octocat")).toBe(true);
  });

  it("refuses anything else", () => {
    expect(confirmationMatches("", "octocat")).toBe(false);
    expect(confirmationMatches("octocat2", "octocat")).toBe(false);
    expect(confirmationMatches("octo", "octocat")).toBe(false);
    expect(confirmationMatches("octocat", "")).toBe(false);
  });
});

describe("AccountDeleteElement", () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  afterEach(() => {
    document.body.innerHTML = "";
  });

  it("renders a labelled field, a hint naming the username and a live status", async () => {
    const { element } = await mount();
    const field = input(element);

    expect(element.querySelector(`label[for="${field.id}"]`)?.textContent).toContain("Type your GitHub username to confirm");
    const hint = element.querySelector(`#${field.getAttribute("aria-describedby")}`);
    expect(hint?.textContent).toContain("octocat");
    expect(field.getAttribute("aria-invalid")).toBe("false");
    expect(element.querySelector('[role="status"]')?.getAttribute("aria-live")).toBe("polite");
  });

  it("keeps the button unavailable until the username matches, case-insensitively", async () => {
    const { element } = await mount();
    expect(button(element).getAttribute("aria-disabled")).toBe("true");

    await type(element, "octo");
    expect(button(element).getAttribute("aria-disabled")).toBe("true");

    await type(element, "OctoCat");
    expect(button(element).getAttribute("aria-disabled")).toBe("false");
  });

  it("marks the field invalid when left with a username that doesn't match", async () => {
    const { element } = await mount();
    await type(element, "someone-else");
    input(element).dispatchEvent(new Event("blur"));
    await element.updateComplete;

    const field = input(element);
    expect(field.getAttribute("aria-invalid")).toBe("true");
    const describedBy = field.getAttribute("aria-describedby")!.split(" ");
    const error = element.querySelector(`#${describedBy[1]}`);
    expect(error?.textContent).toContain("That isn't your GitHub username");
  });

  it("does not delete anything when submitted without a match", async () => {
    const spy = vi.spyOn(ProfileOnboardingService, "deleteAccount").mockResolvedValue();
    const { element, navigate } = await mount();
    await type(element, "nope");

    await submit(element);

    expect(spy).not.toHaveBeenCalled();
    expect(navigate).not.toHaveBeenCalled();
    expect(input(element).getAttribute("aria-invalid")).toBe("true");
  });

  it("deletes the account and goes to the home page", async () => {
    const spy = vi.spyOn(ProfileOnboardingService, "deleteAccount").mockResolvedValue();
    const { element, navigate } = await mount("octocat", "/community/");
    await type(element, "@OctoCat");

    await submit(element);

    expect(spy).toHaveBeenCalledWith("@OctoCat");
    expect(element.querySelector('[role="status"]')?.textContent).toContain("Your account has been deleted");
    expect(navigate).toHaveBeenCalledWith("/community/");
  });

  it("shows the server's message and stays put when deleting fails", async () => {
    vi.spyOn(ProfileOnboardingService, "deleteAccount").mockRejectedValue(new Error("Nothing was removed."));
    const { element, navigate } = await mount();
    await type(element, "octocat");

    await submit(element);

    expect(navigate).not.toHaveBeenCalled();
    expect(element.querySelector('[role="alert"]')?.textContent).toContain("Nothing was removed.");
    expect(element.querySelector('[role="status"]')?.textContent?.trim()).toBe("");
    expect(button(element).getAttribute("aria-disabled")).toBe("false");
  });

  it("sends only one request while a deletion is under way", async () => {
    let finish: () => void = () => {};
    const spy = vi
      .spyOn(ProfileOnboardingService, "deleteAccount")
      .mockImplementation(() => new Promise<void>((resolve) => (finish = resolve)));
    const { element } = await mount();
    await type(element, "octocat");

    await submit(element);
    await submit(element);
    finish();

    expect(spy).toHaveBeenCalledTimes(1);
  });
});
