import { useState, type FormEvent } from "react";
import { Mail } from "lucide-react";
import { api } from "../api/client";
import { PasskeysPanel } from "../account/PasskeysPanel";
import { TwoFactorPanel } from "../account/TwoFactorPanel";
import { useAuth, type CurrentUser } from "../auth/AuthContext";
import { Alert } from "../ui/Alert";
import { Badge } from "../ui/Badge";
import { Button } from "../ui/Button";
import { ConfirmDialog } from "../ui/ConfirmDialog";
import { TextField } from "../ui/Field";
import { Panel } from "../ui/Panel";
import { toFormErrors, type FormErrors } from "../ui/formErrors";

const noErrors: FormErrors = { fields: {} };

export function AccountPage() {
  const { session, setUser } = useAuth();
  const user = session.status === "authenticated" ? session.user : null;

  const [displayName, setDisplayName] = useState(user?.displayName ?? "");
  const [profileErrors, setProfileErrors] = useState<FormErrors>(noErrors);
  const [profileNotice, setProfileNotice] = useState(false);
  const [savingProfile, setSavingProfile] = useState(false);

  const [currentPassword, setCurrentPassword] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [passwordErrors, setPasswordErrors] = useState<FormErrors>(noErrors);
  const [passwordNotice, setPasswordNotice] = useState(false);
  const [changingPassword, setChangingPassword] = useState(false);

  const [sendingVerification, setSendingVerification] = useState(false);
  const [verificationNotice, setVerificationNotice] = useState(false);
  const [verificationError, setVerificationError] = useState<string | null>(null);

  const [confirmSignOut, setConfirmSignOut] = useState(false);
  const [signingOut, setSigningOut] = useState(false);
  const [sessionsError, setSessionsError] = useState<string | null>(null);
  const [sessionsNotice, setSessionsNotice] = useState(false);

  async function saveProfile(event: FormEvent) {
    event.preventDefault();
    setSavingProfile(true);
    setProfileErrors(noErrors);
    setProfileNotice(false);
    try {
      const updated = await api<CurrentUser>("/account/profile", { method: "PUT", body: { displayName: displayName.trim() } });
      setUser(updated);
      setDisplayName(updated.displayName);
      setProfileNotice(true);
    } catch (failure) {
      setProfileErrors(toFormErrors(failure, ["displayName"]));
    } finally {
      setSavingProfile(false);
    }
  }

  async function changePassword(event: FormEvent) {
    event.preventDefault();
    setPasswordNotice(false);
    if (newPassword !== confirmPassword) {
      setPasswordErrors({ fields: { confirmPassword: "The passwords do not match." } });
      return;
    }
    setChangingPassword(true);
    setPasswordErrors(noErrors);
    try {
      await api<void>("/account/change-password", { method: "POST", body: { currentPassword, newPassword } });
      setCurrentPassword("");
      setNewPassword("");
      setConfirmPassword("");
      setPasswordNotice(true);
    } catch (failure) {
      setPasswordErrors(toFormErrors(failure, ["currentPassword", "newPassword"]));
    } finally {
      setChangingPassword(false);
    }
  }

  async function sendVerification() {
    setSendingVerification(true);
    setVerificationNotice(false);
    setVerificationError(null);
    try {
      await api<void>("/account/email/send-verification", { method: "POST" });
      setVerificationNotice(true);
    } catch (failure) {
      setVerificationError(toFormErrors(failure).general ?? "Something went wrong.");
    } finally {
      setSendingVerification(false);
    }
  }

  async function signOutOthers() {
    setSigningOut(true);
    setSessionsError(null);
    setSessionsNotice(false);
    try {
      await api<void>("/account/sign-out-others", { method: "POST" });
      setSessionsNotice(true);
    } catch (failure) {
      setSessionsError(toFormErrors(failure).general ?? "Something went wrong.");
    } finally {
      setSigningOut(false);
      setConfirmSignOut(false);
    }
  }

  return (
    <div className="ar-page">
      <header className="ar-page__header">
        <p className="ar-page__overline">Account</p>
        <h1 className="ar-page__title">My account</h1>
        {user && <p className="ar-muted">{user.email}</p>}
      </header>

      <Panel title="Profile">
        <form className="ar-form ar-narrow" onSubmit={saveProfile} noValidate>
          {profileNotice && <Alert tone="success">Profile saved.</Alert>}
          {profileErrors.general && <Alert tone="error" title="Could not save the profile">{profileErrors.general}</Alert>}
          <TextField label="Display name" autoComplete="name" required value={displayName} onChange={(e) => setDisplayName(e.target.value)} error={profileErrors.fields.displayName} />
          <div className="ar-form__actions">
            <Button type="submit" variant="primary" loading={savingProfile}>
              Save profile
            </Button>
          </div>
        </form>
      </Panel>

      <Panel title="Email">
        <div className="ar-stack ar-narrow">
          {verificationNotice && <Alert tone="success">Verification email sent. Check your inbox.</Alert>}
          {verificationError && (
            <Alert tone="error" title="Could not send the verification email">
              {verificationError}
            </Alert>
          )}
          <p>
            {user?.email}{" "}
            {user?.emailConfirmed ? <Badge tone="success">Confirmed</Badge> : <Badge tone="warning">Not confirmed</Badge>}
          </p>
          {user && !user.emailConfirmed && (
            <div>
              <Button icon={<Mail />} loading={sendingVerification} onClick={() => void sendVerification()}>
                Send verification email
              </Button>
            </div>
          )}
        </div>
      </Panel>

      <Panel title="Change password">
        <form className="ar-form ar-narrow" onSubmit={changePassword} noValidate>
          {passwordNotice && <Alert tone="success">Password changed. Your other sessions were signed out.</Alert>}
          {passwordErrors.general && <Alert tone="error" title="Could not change the password">{passwordErrors.general}</Alert>}
          <TextField label="Current password" type="password" autoComplete="current-password" required value={currentPassword} onChange={(e) => setCurrentPassword(e.target.value)} error={passwordErrors.fields.currentPassword} />
          <TextField
            label="New password"
            type="password"
            autoComplete="new-password"
            required
            value={newPassword}
            onChange={(e) => setNewPassword(e.target.value)}
            error={passwordErrors.fields.newPassword}
            helper="At least 12 characters, with at least 4 different characters."
          />
          <TextField label="Confirm new password" type="password" autoComplete="new-password" required value={confirmPassword} onChange={(e) => setConfirmPassword(e.target.value)} error={passwordErrors.fields.confirmPassword} />
          <div className="ar-form__actions">
            <Button type="submit" variant="primary" loading={changingPassword}>
              Change password
            </Button>
          </div>
        </form>
      </Panel>

      <TwoFactorPanel />

      <PasskeysPanel />

      <Panel title="Sessions">
        <div className="ar-stack ar-narrow">
          {sessionsNotice && <Alert tone="success">Your other sessions were signed out. This one stays signed in.</Alert>}
          {sessionsError && <Alert tone="error" title="Could not sign out other sessions">{sessionsError}</Alert>}
          <p>Signed in on another browser or device? End all sessions except this one.</p>
          <div>
            <Button onClick={() => setConfirmSignOut(true)}>Sign out other sessions</Button>
          </div>
        </div>
      </Panel>

      <ConfirmDialog
        open={confirmSignOut}
        title="Sign out other sessions?"
        confirmLabel="Sign out other sessions"
        tone="danger"
        loading={signingOut}
        onConfirm={() => void signOutOthers()}
        onCancel={() => setConfirmSignOut(false)}
      >
        Every other browser or device signed in as you is signed out within a minute. This session stays signed in.
      </ConfirmDialog>
    </div>
  );
}
