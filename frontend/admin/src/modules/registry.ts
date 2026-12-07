import type { AdminModuleUi } from "./types";
import { accessModule } from "./access";
import { auditModule } from "./audit";
import { emailModule } from "./email";
import { settingsModule } from "./settings";
import { systemModule } from "./system";
import { usersModule } from "./users";

/**
 * UI modules built into this admin app. Adding a module's UI = one import here.
 * A module listed here but not installed on the server is never shown.
 */
export const uiModules: AdminModuleUi[] = [systemModule, usersModule, accessModule, settingsModule, auditModule, emailModule];
