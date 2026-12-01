import type { UmbEntryPointOnInit, UmbEntryPointOnUnload } from "@umbraco-cms/backoffice/extension-api";
import { UMB_AUTH_CONTEXT } from "@umbraco-cms/backoffice/auth";
import { client } from "../api/client.gen.js";

export const onInit: UmbEntryPointOnInit = async (host, _extensionRegistry) => {
  // configureClient() sets baseUrl and credentials so the authentication cookie is sent with every request, and binds
  // the default response interceptors (401 handling, error notifications). Umbraco 19.0.0-rc2 doesn't wait for onInit
  // before loading other extensions, so a request could beat this; the client is generated without a base URL, so such
  // a request still goes to this server with the session cookie.
  const authContext = await host.getContext(UMB_AUTH_CONTEXT);
  if (!authContext) {
    console.warn("UMB_AUTH_CONTEXT not available — extension API client will not be authenticated");
    return;
  }
  authContext.configureClient(client);
};

export const onUnload: UmbEntryPointOnUnload = () => {};
