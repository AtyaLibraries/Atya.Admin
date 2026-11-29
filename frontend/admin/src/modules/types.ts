import type { ComponentType } from "react";

/** A page a UI module adds. `path` is relative to the admin base path and matches a navigation route. */
export interface AdminModuleRoute {
  path: string;
  component: ComponentType;
}

/**
 * The UI part of a backend module. `id` must equal the backend module id:
 * its pages are reachable only when the server reports that module as installed.
 */
export interface AdminModuleUi {
  id: string;
  routes: AdminModuleRoute[];
}

export function defineAdminModule(module: AdminModuleUi): AdminModuleUi {
  return module;
}
