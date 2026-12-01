import { vi } from "vitest";
import { client } from "../api/client.gen.js";
import { onInit } from "./entrypoint.js";

vi.mock("@umbraco-cms/backoffice/auth", () => ({ UMB_AUTH_CONTEXT: "UMB_AUTH_CONTEXT" }));

describe("entry point onInit", () => {
  it("configures the generated API client with the backoffice auth context", async () => {
    const configureClient = vi.fn();
    const host = { getContext: vi.fn().mockResolvedValue({ configureClient }) };

    await onInit(host as never, {} as never);

    expect(host.getContext).toHaveBeenCalledWith("UMB_AUTH_CONTEXT");
    expect(configureClient).toHaveBeenCalledWith(client);
  });

  it("warns and leaves the client alone without an auth context", async () => {
    const warn = vi.spyOn(console, "warn").mockImplementation(() => {});
    const host = { getContext: vi.fn().mockResolvedValue(undefined) };

    await expect(onInit(host as never, {} as never)).resolves.toBeUndefined();

    expect(warn).toHaveBeenCalled();
    warn.mockRestore();
  });
});
