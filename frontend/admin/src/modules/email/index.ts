import { defineAdminModule } from "../types";
import { TemplateEditorPage } from "./TemplateEditorPage";
import { EmailPage } from "./EmailPage";

/** UI of the backend module `email` (Atya.Admin.Email). */
export const emailModule = defineAdminModule({
  id: "email",
  routes: [
    { path: "/email", component: EmailPage, permission: "email.read" },
    { path: "/email/templates/:key", component: TemplateEditorPage, permission: "email.read" },
  ],
});
