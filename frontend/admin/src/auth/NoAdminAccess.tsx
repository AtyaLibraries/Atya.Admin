import { useState } from "react";
import { useNavigate } from "react-router";
import { LogOut, ShieldX } from "lucide-react";
import { useAuth } from "./AuthContext";
import { Button } from "../ui/Button";
import { EmptyState, Panel } from "../ui/Panel";

/** Shown to a signed-in user who does not hold admin.access. */
export function NoAdminAccess() {
  const { session, logout } = useAuth();
  const navigate = useNavigate();
  const [busy, setBusy] = useState(false);
  const email = session.status === "authenticated" ? session.user.email : "";

  const signOut = async () => {
    setBusy(true);
    try {
      await logout();
      navigate("/login", { replace: true });
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="ar-login">
      <Panel className="ar-login__card">
        <EmptyState
          icon={<ShieldX />}
          title="You don't have access to the admin"
          action={
            <Button variant="primary" icon={<LogOut />} loading={busy} onClick={signOut}>
              Sign out
            </Button>
          }
        >
          You are signed in as <code>{email}</code>, but this account has no role that opens the admin. Ask an administrator to give you access.
        </EmptyState>
      </Panel>
    </div>
  );
}
