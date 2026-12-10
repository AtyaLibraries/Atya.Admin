import { defineAdminModule } from "../types";
import { UserCreatePage } from "./UserCreatePage";
import { UserInvitePage } from "./UserInvitePage";
import { UserDetailsPage } from "./UserDetailsPage";
import { SecurityReportPage } from "./SecurityReportPage";
import { UsersListPage } from "./UsersListPage";

/** UI of the backend module `users` (Atya.Admin.Users). */
export const usersModule = defineAdminModule({
  id: "users",
  routes: [
    { path: "/users", component: UsersListPage, permission: "users.read" },
    { path: "/users/new", component: UserCreatePage, permission: "users.write" },
    { path: "/users/invite", component: UserInvitePage, permission: "users.write" },
    { path: "/security-report", component: SecurityReportPage, permission: "users.security.read" },
    { path: "/users/:id", component: UserDetailsPage, permission: "users.read" },
  ],
});
