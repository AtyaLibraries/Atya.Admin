import type { ReactNode } from "react";
import { Navigate, useLocation } from "react-router";
import { ADMIN_ACCESS, useAuth } from "./AuthContext";
import { NoAdminAccess } from "./NoAdminAccess";
import { TwoFactorSetupRequired } from "./TwoFactorSetupRequired";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";
import { Spinner } from "../ui/Spinner";

/** Renders children only for a signed-in user; otherwise sends the visitor to the login page. */
export function RequireAuth({ children }: { children: ReactNode }) {
  const { session, reload } = useAuth();
  const location = useLocation();

  switch (session.status) {
    case "loading":
      return (
        <div className="ar-fullscreen">
          <Spinner label="Checking your session" />
        </div>
      );
    case "error":
      return (
        <div className="ar-fullscreen">
          <div className="ar-stack ar-narrow">
            <Alert tone="error" title="Could not load your session">
              {session.message}
            </Alert>
            <Button onClick={reload}>Try again</Button>
          </div>
        </div>
      );
    case "anonymous":
      return <Navigate to="/login" replace state={session.signedOut ? undefined : { from: location.pathname, ended: session.ended === true }} />;
    case "authenticated":
      if (session.user.twoFactorSetupRequired) {
        return <TwoFactorSetupRequired />;
      }
      return session.user.permissions.includes(ADMIN_ACCESS) ? children : <NoAdminAccess />;
  }
}
