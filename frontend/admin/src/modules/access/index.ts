import { defineAdminModule } from "../types";
import { RoleEditPage } from "./RoleEditPage";
import { RolesListPage } from "./RolesListPage";

export { UserRolesSection } from "./UserRolesSection";

/** UI of the backend module `access` (Atya.Admin.Access). */
export const accessModule = defineAdminModule({
  id: "access",
  routes: [
    { path: "/roles", component: RolesListPage, permission: "access.roles.read" },
    { path: "/roles/new", component: RoleEditPage, permission: "access.roles.write" },
    { path: "/roles/:id", component: RoleEditPage, permission: "access.roles.read" },
  ],
});
