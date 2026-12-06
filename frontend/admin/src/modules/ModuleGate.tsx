import type { ComponentType } from "react";
import { useCan } from "../auth/AuthContext";
import { useIsModuleInstalled } from "../manifest/ManifestContext";
import { NoAccessPage } from "../pages/NoAccessPage";
import { NotFoundPage } from "../pages/NotFoundPage";

/** Renders a module page only when the module is installed and the user holds the page's permission. */
export function ModuleGate({ moduleId, component: Page, permission }: { moduleId: string; component: ComponentType; permission?: string }) {
  const installed = useIsModuleInstalled(moduleId);
  const allowed = useCan(permission);
  if (!installed) {
    return <NotFoundPage />;
  }
  return allowed ? <Page /> : <NoAccessPage permission={permission} />;
}
