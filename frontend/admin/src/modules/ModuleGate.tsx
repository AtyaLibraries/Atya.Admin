import type { ComponentType } from "react";
import { useIsModuleInstalled } from "../manifest/ManifestContext";
import { NotFoundPage } from "../pages/NotFoundPage";

/** Renders a module page only when the server reports the module as installed. */
export function ModuleGate({ moduleId, component: Page }: { moduleId: string; component: ComponentType }) {
  return useIsModuleInstalled(moduleId) ? <Page /> : <NotFoundPage />;
}
