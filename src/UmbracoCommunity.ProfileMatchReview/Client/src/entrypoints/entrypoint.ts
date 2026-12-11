import type { UmbEntryPointOnInit, UmbEntryPointOnUnload } from "@umbraco-cms/backoffice/extension-api";
import { UMB_AUTH_CONTEXT } from "@umbraco-cms/backoffice/auth";
import { client } from "../api/client.gen.js";

export const onInit: UmbEntryPointOnInit = async (host, _extensionRegistry) => {
  // configureClient() sets baseUrl and credentials so the authentication cookie is sent with every request, and binds
  // the default response interceptors (401 handling, error notifications). Umbraco 19.0.0-rc2 doesn't wait for onInit
  // before loading other extensions, so the client is generated with a relative base URL: a request made before this
  // runs still reaches this server with the session cookie, it just misses the interceptors.
  const authContext = await host.getContext(UMB_AUTH_CONTEXT);
  if (!authContext) {
    console.warn("UMB_AUTH_CONTEXT not available — extension API client will not be authenticated");
    return;
  }
  authContext.configureClient(client);
};

export const onUnload: UmbEntryPointOnUnload = () => {};
