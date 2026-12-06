import { defineAdminModule } from "../types";
import { SystemPage } from "./SystemPage";

/** UI of the backend module `system` (Atya.Admin.SystemInfo). */
export const systemModule = defineAdminModule({
  id: "system",
  routes: [{ path: "/system", component: SystemPage, permission: "system.info.read" }],
});
