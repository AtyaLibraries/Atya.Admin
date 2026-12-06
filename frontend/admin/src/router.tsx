import { createBrowserRouter } from "react-router";
import { RequireAuth } from "./auth/RequireAuth";
import { ManifestProvider } from "./manifest/ManifestContext";
import { ModuleGate } from "./modules/ModuleGate";
import { uiModules } from "./modules/registry";
import { AppLayout } from "./shell/AppLayout";
import { AccountPage } from "./pages/AccountPage";
import { HomePage } from "./pages/HomePage";
import { LoginPage } from "./pages/LoginPage";
import { NotFoundPage } from "./pages/NotFoundPage";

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
    {
      path: "/",
      element: (
        <RequireAuth>
          <ManifestProvider>
            <AppLayout />
          </ManifestProvider>
        </RequireAuth>
      ),
      children: [{ index: true, element: <HomePage /> }, { path: "account", element: <AccountPage /> }, ...moduleRoutes, { path: "*", element: <NotFoundPage /> }],
    },
  ],
  { basename: "/admin" },
);
