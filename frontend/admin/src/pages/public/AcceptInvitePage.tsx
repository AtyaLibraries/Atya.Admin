import { useEffect, useState, type FormEvent } from "react";
import { useNavigate, useSearchParams } from "react-router";
import { ApiError } from "../../api/client";
import { useAuth } from "../../auth/AuthContext";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { TextField } from "../../ui/Field";
import { Spinner } from "../../ui/Spinner";
import { toFormErrors, type FormErrors } from "../../ui/formErrors";
import { acceptInvitation, checkInvitation, INVALID_INVITATION } from "./api";
import { BackToSignIn, PASSWORD_HELP, PublicCard } from "./PublicCard";

type Check = { state: "loading" } | { state: "invalid"; message: string } | { state: "ready"; email: string; displayName: string };

export function AcceptInvitePage() {
  const [params] = useSearchParams();
  const userId = params.get("user") ?? "";
  const token = params.get("token") ?? "";
  const navigate = useNavigate();
  const { startSession } = useAuth();

  const [check, setCheck] = useState<Check>(userId && token ? { state: "loading" } : { state: "invalid", message: INVALID_INVITATION });
  const [password, setPassword] = useState("");
  const [confirm, setConfirm] = useState("");
  const [errors, setErrors] = useState<FormErrors>({ fields: {} });
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    if (!userId || !token) {
      setCheck({ state: "invalid", message: INVALID_INVITATION });
      return;
    }
    let cancelled = false;
    setCheck({ state: "loading" });
    checkInvitation(userId, token)
      .then((r) => !cancelled && setCheck({ state: "ready", email: r.email, displayName: r.displayName }))
      .catch((failure: unknown) => !cancelled && setCheck({ state: "invalid", message: failure instanceof ApiError && failure.status === 400 ? failure.message : failure instanceof Error ? failure.message : INVALID_INVITATION }));
    return () => {
      cancelled = true;
    };
  }, [userId, token]);

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (password !== confirm) {
      setErrors({ fields: { confirmPassword: "The passwords do not match." } });
      return;
    }
    setSaving(true);
    setErrors({ fields: {} });
    try {
      const user = await acceptInvitation(userId, token, password);
      startSession(user);
      navigate("/", { replace: true });
    } catch (failure) {
      setErrors(toFormErrors(failure, ["password"]));
      setSaving(false);
    }
  }

  if (check.state === "loading") {
    return (
      <PublicCard title="Accept invitation">
        <Spinner label="Checking your invitation" />
      </PublicCard>
    );
  }

  if (check.state === "invalid") {
    return (
      <PublicCard title="Invitation not valid">
        <Alert tone="error">{check.message}</Alert>
        <p className="ar-muted">Ask an administrator to send you a new invitation.</p>
        <BackToSignIn />
      </PublicCard>
    );
  }

  return (
    <PublicCard title="Accept invitation" lead={`Welcome, ${check.displayName}. Choose a password to finish setting up ${check.email}.`}>
      <form className="ar-login__form" onSubmit={submit} noValidate>
        {errors.general && <Alert tone="error">{errors.general}</Alert>}
        <TextField label="Password" type="password" autoComplete="new-password" required autoFocus value={password} onChange={(e) => setPassword(e.target.value)} error={errors.fields.password} helper={PASSWORD_HELP} />
        <TextField label="Confirm password" type="password" autoComplete="new-password" required value={confirm} onChange={(e) => setConfirm(e.target.value)} error={errors.fields.confirmPassword} />
        <Button type="submit" variant="primary" block loading={saving}>
          Set password and sign in
        </Button>
      </form>
    </PublicCard>
  );
}
