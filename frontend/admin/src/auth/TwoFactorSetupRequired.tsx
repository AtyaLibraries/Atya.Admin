import { useState } from "react";
import { LogOut } from "lucide-react";
import { useNavigate } from "react-router";
import { PasskeysPanel } from "../account/PasskeysPanel";
import { TwoFactorPanel } from "../account/TwoFactorPanel";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";
import { useAuth } from "./AuthContext";
import "../account/account.css";

/**
 * Full-page view shown instead of the admin while the server requires this user to set up
 * two-factor sign-in or a passkey. Leaves as soon as `/auth/me` stops saying setup is required.
 */
export function TwoFactorSetupRequired() {
  const { logout, reload } = useAuth();
  const navigate = useNavigate();
  const [error, setError] = useState<string | null>(null);
  const [signingOut, setSigningOut] = useState(false);

  async function signOut() {
    setSigningOut(true);
    setError(null);
    try {
      await logout();
      navigate("/login", { replace: true });
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : "Could not sign out.");
      reload();
    } finally {
      setSigningOut(false);
    }
  }

  return (
    <main className="ar-setup-required" id="main">
      <div className="ar-setup-required__top">
        <div className="ar-page__header">
          <p className="ar-page__overline">Security</p>
          <h1 className="ar-page__title">Set up two-factor sign-in to continue</h1>
          <p className="ar-muted">Your account needs a second sign-in step. Turn on an authenticator app or add a passkey, either one is enough.</p>
        </div>
        <Button icon={<LogOut />} loading={signingOut} onClick={() => void signOut()}>
          Sign out
        </Button>
      </div>
      {error && <Alert tone="error">{error}</Alert>}
      <TwoFactorPanel />
      <PasskeysPanel />
    </main>
  );
}
