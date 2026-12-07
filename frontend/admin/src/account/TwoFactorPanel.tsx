import { useCallback, useEffect, useState, type FormEvent } from "react";
import { Copy, Download, KeyRound, ShieldCheck } from "lucide-react";
import { api } from "../api/client";
import { useAuth, type CurrentUser } from "../auth/AuthContext";
import { Alert } from "../ui/Alert";
import { Badge } from "../ui/Badge";
import { Button } from "../ui/Button";
import { ConfirmDialog } from "../ui/ConfirmDialog";
import { TextField } from "../ui/Field";
import { Panel } from "../ui/Panel";
import { Spinner } from "../ui/Spinner";
import { toFormErrors } from "../ui/formErrors";
import { QrCode } from "./QrCode";
import { disableTwoFactor, enableTwoFactor, forgetBrowser, getTwoFactor, newRecoveryCodes, startTwoFactorSetup, type TwoFactorSetup, type TwoFactorStatus } from "./api";
import "./account.css";

type PasswordAction = "disable" | "codes";

/** My account → Two-factor sign-in with an authenticator app. */
export function TwoFactorPanel() {
  const { setUser } = useAuth();
  const [status, setStatus] = useState<TwoFactorStatus | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const [setup, setSetup] = useState<TwoFactorSetup | null>(null);
  const [starting, setStarting] = useState(false);
  const [code, setCode] = useState("");
  const [codeError, setCodeError] = useState<string | undefined>();
  const [enabling, setEnabling] = useState(false);

  const [recoveryCodes, setRecoveryCodes] = useState<string[] | null>(null);
  const [copied, setCopied] = useState(false);

  const [action, setAction] = useState<PasswordAction | null>(null);
  const [password, setPassword] = useState("");
  const [passwordError, setPasswordError] = useState<string | undefined>();
  const [working, setWorking] = useState(false);
  const [forgetting, setForgetting] = useState(false);

  const load = useCallback(async () => {
    try {
      setStatus(await getTwoFactor());
      setLoadError(null);
    } catch (failure) {
      setLoadError(failure instanceof Error ? failure.message : "Unknown error");
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  /** Keeps the app's idea of the user (twoFactorEnabled, setup required) in step with the server. */
  async function refreshUser() {
    try {
      setUser(await api<CurrentUser>("/auth/me"));
    } catch {
      // A real failure (for example a 401) is handled by the session logic on the next request.
    }
  }

  async function begin() {
    setStarting(true);
    setError(null);
    setNotice(null);
    try {
      setSetup(await startTwoFactorSetup());
      setCode("");
      setCodeError(undefined);
    } catch (failure) {
      setError(toFormErrors(failure).general ?? "Something went wrong.");
    } finally {
      setStarting(false);
    }
  }

  async function confirmSetup(event: FormEvent) {
    event.preventDefault();
    setEnabling(true);
    setCodeError(undefined);
    try {
      const result = await enableTwoFactor(code.replace(/\s/g, ""));
      setRecoveryCodes(result.recoveryCodes);
      setSetup(null);
      setCode("");
      await load();
    } catch (failure) {
      const errors = toFormErrors(failure, ["code"]);
      setCodeError(errors.fields.code ?? errors.general ?? "Something went wrong.");
    } finally {
      setEnabling(false);
    }
  }

  function openPasswordDialog(next: PasswordAction) {
    setPassword("");
    setPasswordError(undefined);
    setAction(next);
  }

  async function confirmPasswordAction() {
    if (!action) {
      return;
    }
    setWorking(true);
    setPasswordError(undefined);
    try {
      if (action === "disable") {
        await disableTwoFactor(password);
        setNotice("Two-factor sign-in is off.");
        setRecoveryCodes(null);
        await load();
        await refreshUser();
      } else {
        const result = await newRecoveryCodes(password);
        setRecoveryCodes(result.recoveryCodes);
        setNotice(null);
        await load();
      }
      setAction(null);
    } catch (failure) {
      const errors = toFormErrors(failure, ["currentPassword"]);
      setPasswordError(errors.fields.currentPassword ?? errors.general ?? "Something went wrong.");
    } finally {
      setWorking(false);
    }
  }

  async function forget() {
    setForgetting(true);
    setError(null);
    setNotice(null);
    try {
      await forgetBrowser();
      setNotice("This browser will ask for a code the next time you sign in.");
      await load();
    } catch (failure) {
      setError(toFormErrors(failure).general ?? "Something went wrong.");
    } finally {
      setForgetting(false);
    }
  }

  async function copyCodes() {
    try {
      await navigator.clipboard.writeText((recoveryCodes ?? []).join("\n"));
      setCopied(true);
    } catch {
      setError("Could not copy the codes. Select them and copy by hand, or download them.");
    }
  }

  function downloadCodes() {
    const text = `Atya Admin recovery codes\nEach code works once.\n\n${(recoveryCodes ?? []).join("\n")}\n`;
    const url = URL.createObjectURL(new Blob([text], { type: "text/plain" }));
    const link = document.createElement("a");
    link.href = url;
    link.download = "atya-admin-recovery-codes.txt";
    link.click();
    URL.revokeObjectURL(url);
  }

  async function doneWithCodes() {
    setRecoveryCodes(null);
    setCopied(false);
    await refreshUser();
  }

  if (loadError) {
    return (
      <Panel title="Two-factor sign-in">
        <div className="ar-stack">
          <Alert tone="error" title="Could not load two-factor sign-in">
            {loadError}
          </Alert>
          <div>
            <Button onClick={() => void load()}>Try again</Button>
          </div>
        </div>
      </Panel>
    );
  }

  if (!status) {
    return (
      <Panel title="Two-factor sign-in">
        <Spinner label="Loading two-factor sign-in" />
      </Panel>
    );
  }

  return (
    <Panel title="Two-factor sign-in" actions={<Badge tone={status.enabled ? "success" : "neutral"}>{status.enabled ? "On" : "Off"}</Badge>}>
      <div className="ar-stack">
        {notice && <Alert tone="success">{notice}</Alert>}
        {error && <Alert tone="error">{error}</Alert>}

        {recoveryCodes && (
          <div className="ar-stack">
            <Alert tone="warning" title="Save your recovery codes">
              Each code works once, if you lose your authenticator. They are shown only now, so keep them somewhere safe.
            </Alert>
            <ul className="ar-codes" aria-label="Recovery codes">
              {recoveryCodes.map((item) => (
                <li key={item}>{item}</li>
              ))}
            </ul>
            <div className="ar-form__actions">
              <Button icon={<Copy />} onClick={() => void copyCodes()}>
                {copied ? "Copied" : "Copy"}
              </Button>
              <Button icon={<Download />} onClick={downloadCodes}>
                Download .txt
              </Button>
              <Button variant="primary" onClick={() => void doneWithCodes()}>
                I have saved these codes
              </Button>
            </div>
          </div>
        )}

        {!recoveryCodes && setup && (
          <form className="ar-form" onSubmit={confirmSetup} noValidate>
            <p>Scan the QR code with an authenticator app, or enter the key by hand. Then type the 6-digit code the app shows.</p>
            <div className="ar-qr">
              <QrCode value={setup.authenticatorUri} label="QR code for your authenticator app" />
              <div className="ar-qr__side">
                <div>
                  <p className="ar-field__label">Key</p>
                  <p className="ar-key">{setup.sharedKey}</p>
                </div>
                <div className="ar-narrow">
                  <TextField
                    label="Code from the app"
                    inputMode="numeric"
                    autoComplete="one-time-code"
                    maxLength={7}
                    required
                    autoFocus
                    value={code}
                    onChange={(e) => setCode(e.target.value)}
                    error={codeError}
                  />
                </div>
              </div>
            </div>
            <div className="ar-form__actions">
              <Button type="submit" variant="primary" loading={enabling} disabled={code.trim() === ""}>
                Turn on two-factor
              </Button>
              <Button onClick={() => setSetup(null)} disabled={enabling}>
                Cancel
              </Button>
            </div>
          </form>
        )}

        {!recoveryCodes && !setup && !status.enabled && (
          <div className="ar-stack ar-narrow">
            <p>Ask for a code from an authenticator app each time you sign in with your password.</p>
            <div>
              <Button variant="primary" icon={<ShieldCheck />} loading={starting} onClick={() => void begin()}>
                Set up two-factor
              </Button>
            </div>
          </div>
        )}

        {!recoveryCodes && !setup && status.enabled && (
          <div className="ar-stack">
            <dl className="ar-facts">
              <div>
                <dt>Recovery codes left</dt>
                <dd>{status.recoveryCodesLeft}</dd>
              </div>
              <div>
                <dt>This browser</dt>
                <dd>{status.browserRemembered ? "Remembered: no code asked" : "Asks for a code"}</dd>
              </div>
            </dl>
            <div className="ar-form__actions">
              <Button icon={<KeyRound />} onClick={() => openPasswordDialog("codes")}>
                New recovery codes
              </Button>
              <Button loading={forgetting} disabled={!status.browserRemembered} onClick={() => void forget()}>
                Forget this browser
              </Button>
              <Button variant="danger" onClick={() => openPasswordDialog("disable")}>
                Turn off
              </Button>
            </div>
          </div>
        )}
      </div>

      <ConfirmDialog
        open={action !== null}
        title={action === "disable" ? "Turn off two-factor sign-in?" : "Get new recovery codes?"}
        confirmLabel={action === "disable" ? "Turn off" : "Get new codes"}
        tone={action === "disable" ? "danger" : "primary"}
        loading={working}
        confirmDisabled={password === ""}
        onConfirm={() => void confirmPasswordAction()}
        onCancel={() => setAction(null)}
      >
        <form
          className="ar-form"
          onSubmit={(e) => {
            e.preventDefault();
            if (password !== "" && !working) {
              void confirmPasswordAction();
            }
          }}
          noValidate
        >
          <p>
            {action === "disable"
              ? "Sign-in will need only your password. Your other sessions are signed out."
              : "The old recovery codes stop working. Your other sessions are signed out."}{" "}
            Enter your current password to continue.
          </p>
          <TextField label="Current password" type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} error={passwordError} />
        </form>
      </ConfirmDialog>
    </Panel>
  );
}
