import { createBrowserRouter } from "react-router";
import { RequireAuth } from "./auth/RequireAuth";
import { ManifestProvider } from "./manifest/ManifestContext";
import { DeclaredPageRoute } from "./declared/DeclaredPageRoute";
import { ModuleGate } from "./modules/ModuleGate";
import { uiModules } from "./modules/registry";
import { AppLayout } from "./shell/AppLayout";
import { AccountPage } from "./pages/AccountPage";
import { HomePage } from "./pages/HomePage";
import { LoginPage } from "./pages/LoginPage";
import { AcceptInvitePage } from "./pages/public/AcceptInvitePage";
import { ConfirmEmailPage } from "./pages/public/ConfirmEmailPage";
import { ForgotPasswordPage } from "./pages/public/ForgotPasswordPage";
import { ResetPasswordPage } from "./pages/public/ResetPasswordPage";

// Every UI module page, gated: it renders only if the server reports the module as installed.
const moduleRoutes = uiModules.flatMap((module) =>
  module.routes.map((route) => ({
    path: route.path.replace(/^\//, ""),
    element: <ModuleGate moduleId={module.id} component={route.component} permission={route.permission} />,
  })),
);

export const router = createBrowserRouter(
  [
    { path: "/login", element: <LoginPage /> },
    { path: "/forgot-password", element: <ForgotPasswordPage /> },
    { path: "/reset-password", element: <ResetPasswordPage /> },
    { path: "/accept-invite", element: <AcceptInvitePage /> },
    { path: "/confirm-email", element: <ConfirmEmailPage /> },
    {
      path: "/",
      element: (
        <RequireAuth>
          <ManifestProvider>
            <AppLayout />
          </ManifestProvider>
        </RequireAuth>
      ),
      children: [{ index: true, element: <HomePage /> }, { path: "account", element: <AccountPage /> }, ...moduleRoutes, { path: "*", element: <DeclaredPageRoute /> }],
    },
  ],
  { basename: "/admin" },
);
