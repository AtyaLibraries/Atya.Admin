import { useState, type FormEvent } from "react";
import { Link, Navigate, useLocation, useNavigate } from "react-router";
import { Fingerprint, LogIn } from "lucide-react";
import { ApiError } from "../api/client";
import { passkeyRequestOptions } from "../account/api";
import { getPasskey, passkeysAvailable, PasskeyCancelled } from "../account/webauthn";
import { useAuth } from "../auth/AuthContext";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";
import { Checkbox, TextField } from "../ui/Field";
import { Panel } from "../ui/Panel";
import { Spinner } from "../ui/Spinner";
import "../account/account.css";

export function LoginPage() {
  const { session, login, loginTwoFactor, loginPasskey } = useAuth();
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

  // Second step: the password was right and a code is still needed.
  const [needsCode, setNeedsCode] = useState(false);
  const [useRecovery, setUseRecovery] = useState(false);
  const [code, setCode] = useState("");
  const [rememberBrowser, setRememberBrowser] = useState(false);
  const [passkeyBusy, setPasskeyBusy] = useState(false);

  if (session.status === "authenticated") {
    return <Navigate to={from} replace />;
  }

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    setSubmitting(true);
    setError(null);
    setFieldErrors({});
    try {
      if ((await login(email, password, rememberMe)) === "twoFactor") {
        setNeedsCode(true);
        setCode("");
        return;
      }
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

  const submitCode = async (event: FormEvent) => {
    event.preventDefault();
    const value = code.replace(/\s/g, "");
    if (value === "") {
      setError(useRecovery ? "Enter a recovery code." : "Enter the 6-digit code.");
      return;
    }
    setSubmitting(true);
    setError(null);
    try {
      await loginTwoFactor(useRecovery ? { recoveryCode: value, rememberBrowser } : { code: value, rememberBrowser });
      navigate(from, { replace: true });
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : "Sign-in failed.");
      if (failure instanceof ApiError && failure.status === 401 && failure.problem.detail?.startsWith("Sign in with your password")) {
        // The pending sign-in is gone (expired): start over with the password.
        setNeedsCode(false);
      }
    } finally {
      setSubmitting(false);
    }
  };

  const signInWithPasskey = async () => {
    setPasskeyBusy(true);
    setError(null);
    try {
      const credential = await getPasskey(await passkeyRequestOptions(email.trim()));
      await loginPasskey(credential);
      navigate(from, { replace: true });
    } catch (failure) {
      if (!(failure instanceof PasskeyCancelled)) {
        setError(failure instanceof Error ? failure.message : "Passkey sign-in failed.");
      }
    } finally {
      setPasskeyBusy(false);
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
          <h1 className="ar-login__title">{needsCode ? "Two-factor sign-in" : "Sign in"}</h1>
          <p className="ar-muted">{needsCode ? (useRecovery ? "Enter one of your recovery codes." : "Enter the code from your authenticator app.") : "Use your administrator account."}</p>
        </div>

        {session.status === "loading" ? (
          <Spinner label="Checking your session" />
        ) : needsCode ? (
          <form className="ar-login__form" onSubmit={submitCode} noValidate>
            {error && <Alert tone="error">{error}</Alert>}
            <TextField
              key={useRecovery ? "recovery" : "code"}
              label={useRecovery ? "Recovery code" : "6-digit code"}
              inputMode={useRecovery ? "text" : "numeric"}
              autoComplete={useRecovery ? "off" : "one-time-code"}
              autoCapitalize="off"
              spellCheck={false}
              required
              autoFocus
              value={code}
              onChange={(e) => setCode(e.target.value)}
            />
            <Checkbox label="Remember this browser" checked={rememberBrowser} onChange={(e) => setRememberBrowser(e.target.checked)} />
            <Button type="submit" variant="primary" block loading={submitting} icon={<LogIn />}>
              Verify and sign in
            </Button>
            <Button
              variant="ghost"
              block
              onClick={() => {
                setUseRecovery((v) => !v);
                setCode("");
                setError(null);
              }}
            >
              {useRecovery ? "Use the authenticator app instead" : "Use a recovery code instead"}
            </Button>
            <Button
              variant="ghost"
              block
              onClick={() => {
                setNeedsCode(false);
                setUseRecovery(false);
                setCode("");
                setError(null);
              }}
            >
              Back to password
            </Button>
          </form>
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
            <Link to="/forgot-password" className="ar-button ar-button--ghost ar-button--block">
              Forgot password?
            </Link>
            {passkeysAvailable() && (
              <>
                <div className="ar-login__divider" aria-hidden="true">
                  or
                </div>
                <Button block loading={passkeyBusy} icon={<Fingerprint />} onClick={() => void signInWithPasskey()}>
                  Sign in with a passkey
                </Button>
              </>
            )}
          </form>
        )}

        <p className="ar-login__footer">Accounts lock for 15 minutes after 5 failed attempts.</p>
      </Panel>
    </div>
  );
}
