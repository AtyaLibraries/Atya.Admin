import { useState, type FormEvent } from "react";
import { Navigate, useLocation, useNavigate } from "react-router";
import { LogIn } from "lucide-react";
import { ApiError } from "../api/client";
import { useAuth } from "../auth/AuthContext";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";
import { Checkbox, TextField } from "../ui/Field";
import { Panel } from "../ui/Panel";
import { Spinner } from "../ui/Spinner";

export function LoginPage() {
  const { session, login } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const state = location.state as { from?: string; ended?: boolean } | null;
  const from = state?.from ?? "/";
  const sessionEnded = state?.ended === true;

  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [rememberMe, setRememberMe] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});

  if (session.status === "authenticated") {
    return <Navigate to={from} replace />;
  }

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    setSubmitting(true);
    setError(null);
    setFieldErrors({});
    try {
      await login(email, password, rememberMe);
      navigate(from, { replace: true });
    } catch (failure) {
      if (failure instanceof ApiError && failure.problem.errors) {
        setFieldErrors(Object.fromEntries(Object.entries(failure.problem.errors).map(([key, messages]) => [key, messages[0] ?? ""])));
      } else {
        setError(failure instanceof Error ? failure.message : "Sign-in failed.");
      }
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div className="ar-login">
      <Panel className="ar-login__card">
        <div className="ar-login__heading">
          <span className="ar-brand">
            <span className="ar-brand__mark" aria-hidden="true" />
            Atya <span className="ar-brand__accent">Admin</span>
          </span>
          <h1 className="ar-login__title">Sign in</h1>
          <p className="ar-muted">Use your administrator account.</p>
        </div>

        {session.status === "loading" ? (
          <Spinner label="Checking your session" />
        ) : (
          <form className="ar-login__form" onSubmit={submit} noValidate>
            {sessionEnded && !error && <Alert tone="info">Your session has ended. Sign in again.</Alert>}
            {error && <Alert tone="error">{error}</Alert>}
            <TextField
              label="Email"
              type="email"
              autoComplete="username"
              required
              autoFocus
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              error={fieldErrors.email}
            />
            <TextField
              label="Password"
              type="password"
              autoComplete="current-password"
              required
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              error={fieldErrors.password}
            />
            <Checkbox label="Keep me signed in on this device" checked={rememberMe} onChange={(e) => setRememberMe(e.target.checked)} />
            <Button type="submit" variant="primary" block loading={submitting} icon={<LogIn />}>
              Sign in
            </Button>
          </form>
        )}

        <p className="ar-login__footer">Accounts lock for 15 minutes after 5 failed attempts.</p>
      </Panel>
    </div>
  );
}
