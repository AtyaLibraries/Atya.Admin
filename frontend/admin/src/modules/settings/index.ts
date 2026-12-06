import { defineAdminModule } from "../types";
import { SettingsPage } from "./SettingsPage";

/** UI of the backend module `settings` (Atya.Admin.Settings). */
export const settingsModule = defineAdminModule({
  id: "settings",
  routes: [{ path: "/settings", component: SettingsPage, permission: "settings.read" }],
});
