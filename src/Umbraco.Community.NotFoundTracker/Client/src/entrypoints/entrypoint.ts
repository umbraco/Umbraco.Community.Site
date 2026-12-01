import type { UmbEntryPointOnInit, UmbEntryPointOnUnload } from "@umbraco-cms/backoffice/extension-api";
import { UMB_AUTH_CONTEXT } from "@umbraco-cms/backoffice/auth";
import { client } from "../api/client.gen.js";

export const onInit: UmbEntryPointOnInit = async (host, _extensionRegistry) => {
  // configureClient() sets baseUrl and credentials so the authentication cookie is sent with every request, and binds
  // the default response interceptors (401 handling, error notifications). Umbraco 19.0.0-rc2 doesn't wait for onInit
  // before loading this extension's elements, so a request can beat it; the generated client's relative base URL means
  // such a request still goes to this server with the session cookie, just without the interceptors.
  const authContext = await host.getContext(UMB_AUTH_CONTEXT);
  if (!authContext) {
    console.warn("UMB_AUTH_CONTEXT not available — extension API client will not be authenticated");
    return;
  }
  authContext.configureClient(client);
};

export const onUnload: UmbEntryPointOnUnload = () => {};
