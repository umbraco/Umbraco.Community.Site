import type { UmbEntryPointOnInit, UmbEntryPointOnUnload } from "@umbraco-cms/backoffice/extension-api";
import { UMB_AUTH_CONTEXT } from "@umbraco-cms/backoffice/auth";
import { client } from "./api/client.gen.js";

const FORMS_MEMBER_VIEW_ALIAS = "Forms.WorkspaceView.Member.Forms";

// Umbraco Forms registers its member "Forms" tab at weight 750, above the built-in "Info" tab
// (500), so Forms opens first. Higher weight sorts first; 400 puts Forms after Info and ahead of
// our own "Groups" tab (250).
const FORMS_MEMBER_VIEW_WEIGHT = 400;

export const onInit: UmbEntryPointOnInit = async (host, extensionRegistry) => {
  // Forms may register after this entry point runs, so wait for the manifest to appear.
  extensionRegistry
    .byTypeAndAlias("workspaceView", FORMS_MEMBER_VIEW_ALIAS)
    .subscribe((manifest) => {
      if (!manifest || manifest.weight === FORMS_MEMBER_VIEW_WEIGHT) return;

      extensionRegistry.unregister(FORMS_MEMBER_VIEW_ALIAS);
      extensionRegistry.register({ ...manifest, weight: FORMS_MEMBER_VIEW_WEIGHT });
    });

  const authContext = await host.getContext(UMB_AUTH_CONTEXT);
  if (!authContext) {
    console.warn("UMB_AUTH_CONTEXT not available — extension API client will not be authenticated");
    return;
  }

  // configureClient sets the client's baseUrl and credentials (so the backoffice auth cookie is sent) and binds
  // the backoffice's default response interceptors: 401 handling (re-authentication and retry) and error
  // notifications from the server.
  authContext.configureClient(client);
};

export const onUnload: UmbEntryPointOnUnload = () => {};
