import { useState, type FormEvent } from "react";
import { useSearchParams } from "react-router";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { TextField } from "../../ui/Field";
import { toFormErrors, type FormErrors } from "../../ui/formErrors";
import { ApiError } from "../../api/client";
import { INVALID_LINK, resetPassword } from "./api";
import { BackToSignIn, PASSWORD_HELP, PublicCard } from "./PublicCard";

export function ResetPasswordPage() {
  const [params] = useSearchParams();
  const userId = params.get("user") ?? "";
  const token = params.get("token") ?? "";

  const [password, setPassword] = useState("");
  const [confirm, setConfirm] = useState("");
  const [errors, setErrors] = useState<FormErrors>({ fields: {} });
  const [saving, setSaving] = useState(false);
  const [done, setDone] = useState(false);
  const [invalid, setInvalid] = useState(!userId || !token);

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (password !== confirm) {
      setErrors({ fields: { confirmPassword: "The passwords do not match." } });
      return;
    }
    setSaving(true);
    setErrors({ fields: {} });
    try {
      await resetPassword(userId, token, password);
      setDone(true);
    } catch (failure) {
      const form = toFormErrors(failure, ["newPassword"]);
      if (failure instanceof ApiError && failure.status === 400 && Object.keys(form.fields).length === 0) {
        setInvalid(true);
      }
      setErrors(form);
    } finally {
      setSaving(false);
    }
  }

  if (done) {
    return (
      <PublicCard title="Password changed">
        <Alert tone="success">Your password was changed. Sign in with the new password.</Alert>
        <BackToSignIn label="Go to sign in" />
      </PublicCard>
    );
  }

  if (invalid) {
    return (
      <PublicCard title="Link not valid">
        <Alert tone="error">{errors.general ?? INVALID_LINK}</Alert>
        <p className="ar-muted">You can ask for a new link.</p>
        <a className="ar-button ar-button--primary ar-button--block" href="/admin/forgot-password">
          Request a new link
        </a>
        <BackToSignIn />
      </PublicCard>
    );
  }

  return (
    <PublicCard title="Reset password" lead="Choose a new password for your account.">
      <form className="ar-login__form" onSubmit={submit} noValidate>
        {errors.general && <Alert tone="error">{errors.general}</Alert>}
        <TextField label="New password" type="password" autoComplete="new-password" required autoFocus value={password} onChange={(e) => setPassword(e.target.value)} error={errors.fields.newPassword} helper={PASSWORD_HELP} />
        <TextField label="Confirm new password" type="password" autoComplete="new-password" required value={confirm} onChange={(e) => setConfirm(e.target.value)} error={errors.fields.confirmPassword} />
        <Button type="submit" variant="primary" block loading={saving}>
          Change password
        </Button>
        <BackToSignIn />
      </form>
    </PublicCard>
  );
}
