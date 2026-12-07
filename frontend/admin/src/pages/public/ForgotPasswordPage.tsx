import { useState, type FormEvent } from "react";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { TextField } from "../../ui/Field";
import { toFormErrors, type FormErrors } from "../../ui/formErrors";
import { FORGOT_CONFIRMATION, forgotPassword } from "./api";
import { BackToSignIn, PublicCard } from "./PublicCard";

export function ForgotPasswordPage() {
  const [email, setEmail] = useState("");
  const [errors, setErrors] = useState<FormErrors>({ fields: {} });
  const [sending, setSending] = useState(false);
  const [sent, setSent] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setSending(true);
    setErrors({ fields: {} });
    try {
      await forgotPassword(email.trim());
      setSent(true);
    } catch (failure) {
      setErrors(toFormErrors(failure, ["email"]));
    } finally {
      setSending(false);
    }
  }

  if (sent) {
    return (
      <PublicCard title="Check your email">
        <Alert tone="success">{FORGOT_CONFIRMATION}</Alert>
        <BackToSignIn />
      </PublicCard>
    );
  }

  return (
    <PublicCard title="Forgot password" lead="Enter your email and we will send you a link to reset your password.">
      <form className="ar-login__form" onSubmit={submit} noValidate>
        {errors.general && <Alert tone="error">{errors.general}</Alert>}
        <TextField label="Email" type="email" autoComplete="username" required autoFocus value={email} onChange={(e) => setEmail(e.target.value)} error={errors.fields.email} />
        <Button type="submit" variant="primary" block loading={sending}>
          Send reset link
        </Button>
        <BackToSignIn />
      </form>
    </PublicCard>
  );
}
