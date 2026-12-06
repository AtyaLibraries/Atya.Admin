import { defineAdminModule } from "../types";
import { AuditLogPage } from "./AuditLogPage";

/** UI of the backend module `audit` (Atya.Admin.Audit). */
export const auditModule = defineAdminModule({
  id: "audit",
  routes: [{ path: "/audit", component: AuditLogPage, permission: "audit.read" }],
});

export { UserActivitySection } from "./UserActivitySection";
export { RoleHistorySection } from "./RoleHistorySection";
