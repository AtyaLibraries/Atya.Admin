import { useCallback, useEffect, useState, type FormEvent } from "react";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { Checkbox, TextField } from "../../ui/Field";
import { Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { ApiError } from "../../api/client";
import { toFormErrors, type FormErrors } from "../../ui/formErrors";
import { getUserAccount, updateUserAccount, type UserAccount } from "./api";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "long", timeStyle: "short" });
const fieldNames = ["phoneNumber", "twoFactorEnabled", "lockoutEnd", "accessFailedCount", "emailConfirmed", "phoneNumberConfirmed", "lockoutEnabled"] as const;

const pad = (n: number) => String(n).padStart(2, "0");

/** ISO UTC → value for a `datetime-local` input (local time). */
function toLocalInput(iso: string | null): string {
  if (!iso) {
    return "";
  }
  const d = new Date(iso);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** `datetime-local` value (local time) → ISO UTC. */
function fromLocalInput(value: string): string | null {
  if (!value) {
    return null;
  }
  const d = new Date(value);
  return Number.isNaN(d.getTime()) ? null : d.toISOString();
}

/** Account internals: every AspNetUsers column. Needs `users.advanced`; the parent decides whether to render it. */
export function UserAccountSection({ userId, onSaved }: { userId: string; onSaved: () => void | Promise<void> }) {
  const [account, setAccount] = useState<UserAccount | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [emailConfirmed, setEmailConfirmed] = useState(false);
  const [phoneNumberConfirmed, setPhoneNumberConfirmed] = useState(false);
  const [lockoutEnabled, setLockoutEnabled] = useState(false);
  const [twoFactorEnabled, setTwoFactorEnabled] = useState(false);
  const [phoneNumber, setPhoneNumber] = useState("");
  const [lockoutLocal, setLockoutLocal] = useState("");
  const [lockoutDirty, setLockoutDirty] = useState(false);
  const [accessFailedCount, setAccessFailedCount] = useState("0");

  const [errors, setErrors] = useState<FormErrors>({ fields: {} });
  const [conflict, setConflict] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const [saving, setSaving] = useState(false);

  const apply = useCallback((a: UserAccount) => {
    setAccount(a);
    setEmailConfirmed(a.emailConfirmed);
    setPhoneNumberConfirmed(a.phoneNumberConfirmed);
    setLockoutEnabled(a.lockoutEnabled);
    setTwoFactorEnabled(a.twoFactorEnabled);
    setPhoneNumber(a.phoneNumber ?? "");
    setLockoutLocal(toLocalInput(a.lockoutEnd));
    setLockoutDirty(false);
    setAccessFailedCount(String(a.accessFailedCount));
  }, []);

  const load = useCallback(async () => {
    try {
      apply(await getUserAccount(userId));
      setLoadError(null);
    } catch (failure) {
      setLoadError(failure instanceof Error ? failure.message : "Unknown error");
    }
  }, [userId, apply]);

  useEffect(() => {
    setAccount(null);
    void load();
  }, [load]);

  async function reload() {
    setConflict(null);
    setErrors({ fields: {} });
    setSaved(false);
    await load();
    await onSaved();
  }

  async function save(event: FormEvent) {
    event.preventDefault();
    if (!account) {
      return;
    }
    setSaving(true);
    setErrors({ fields: {} });
    setConflict(null);
    setSaved(false);
    try {
      const count = Number(accessFailedCount);
      if (accessFailedCount.trim() === "" || !Number.isInteger(count) || count < 0) {
        setErrors({ fields: { accessFailedCount: "Enter a whole number, 0 or more." } });
        return;
      }
      const updated = await updateUserAccount(userId, {
        concurrencyStamp: account.concurrencyStamp,
        emailConfirmed,
        phoneNumber: phoneNumber.trim() === "" ? null : phoneNumber.trim(),
        phoneNumberConfirmed,
        twoFactorEnabled,
        lockoutEnabled,
        // Untouched value goes back exactly as received (no rounding through the local input).
        lockoutEnd: account.isDisabled || !lockoutDirty ? account.lockoutEnd : fromLocalInput(lockoutLocal),
        accessFailedCount: count,
      });
      apply(updated);
      setSaved(true);
      await onSaved();
    } catch (failure) {
      if (failure instanceof ApiError && failure.status === 409) {
        setConflict(failure.message);
      } else {
        setErrors(toFormErrors(failure, fieldNames));
      }
    } finally {
      setSaving(false);
    }
  }

  if (loadError) {
    return (
      <Panel title="Account internals">
        <div className="ar-stack">
          <Alert tone="error" title="Could not load account internals">
            {loadError}
          </Alert>
          <div>
            <Button onClick={() => void load()}>Try again</Button>
          </div>
        </div>
      </Panel>
    );
  }

  if (!account) {
    return (
      <Panel title="Account internals">
        <Spinner label="Loading account internals" />
      </Panel>
    );
  }

  return (
    <Panel title="Account internals">
      <div className="ar-stack">
        <dl className="ar-facts">
          <div>
            <dt>Id</dt>
            <dd><code>{account.id}</code></dd>
          </div>
          <div>
            <dt>User name</dt>
            <dd>{account.userName}</dd>
          </div>
          <div>
            <dt>Normalized user name</dt>
            <dd>{account.normalizedUserName}</dd>
          </div>
          <div>
            <dt>Normalized email</dt>
            <dd>{account.normalizedEmail}</dd>
          </div>
          <div>
            <dt>Has password</dt>
            <dd>{account.hasPassword ? "Yes" : "No"}</dd>
          </div>
          <div>
            <dt>Created</dt>
            <dd>{dateFormat.format(new Date(account.createdAt))}</dd>
          </div>
          <div>
            <dt>Last sign-in</dt>
            <dd>{account.lastSignInAt ? dateFormat.format(new Date(account.lastSignInAt)) : <span className="ar-muted">Never</span>}</dd>
          </div>
          <div>
            <dt>Concurrency stamp</dt>
            <dd><code>{account.concurrencyStamp}</code></dd>
          </div>
        </dl>

        <form className="ar-form ar-narrow" onSubmit={save} noValidate>
          {conflict && (
            <Alert tone="warning" title="This user changed">
              <p>{conflict}</p>
              <Button onClick={() => void reload()}>Reload</Button>
            </Alert>
          )}
          {errors.general && <Alert tone="error" title="Could not save account internals">{errors.general}</Alert>}
          {saved && <Alert tone="success">Account internals saved.</Alert>}

          <Checkbox label="Email confirmed" checked={emailConfirmed} onChange={(e) => setEmailConfirmed(e.target.checked)} />
          <Checkbox label="Phone number confirmed" checked={phoneNumberConfirmed} onChange={(e) => setPhoneNumberConfirmed(e.target.checked)} />
          <Checkbox label="Lockout enabled" checked={lockoutEnabled} onChange={(e) => setLockoutEnabled(e.target.checked)} />
          <div>
            <Checkbox
              label="Two-factor sign-in enabled"
              checked={twoFactorEnabled}
              disabled={!account.twoFactorEnabled}
              onChange={(e) => setTwoFactorEnabled(e.target.checked)}
            />
            <p className="ar-field__helper">
              {account.twoFactorEnabled
                ? "Untick to turn it off; this also resets the authenticator and signs the user out everywhere. Only the user can turn it on."
                : "Off. Only the user can turn it on, with their authenticator app."}
            </p>
            {errors.fields.twoFactorEnabled && <p className="ar-field__error">{errors.fields.twoFactorEnabled}</p>}
          </div>

          <TextField
            label="Phone number"
            type="tel"
            autoComplete="off"
            value={phoneNumber}
            onChange={(e) => setPhoneNumber(e.target.value)}
            error={errors.fields.phoneNumber}
            helper="Optional. Digits, spaces and + - ( ) only."
          />

          <div className="ar-form">
            <TextField
              label="Locked until"
              type="datetime-local"
              value={lockoutLocal}
              readOnly={account.isDisabled}
              onChange={(e) => {
                setLockoutLocal(e.target.value);
                setLockoutDirty(true);
              }}
              error={errors.fields.lockoutEnd}
              helper={
                account.isDisabled
                  ? "This user is disabled, so the lock cannot be changed here. Use Enable user."
                  : "Local time. A future time locks the account and ends its sessions. Use Disable user for a permanent lock."
              }
            />
            {!account.isDisabled && (
              <div>
                <Button
                  disabled={lockoutLocal === ""}
                  onClick={() => {
                    setLockoutLocal("");
                    setLockoutDirty(true);
                  }}
                >
                  Clear
                </Button>
              </div>
            )}
          </div>

          <TextField
            label="Failed sign-in attempts"
            type="number"
            min={0}
            step={1}
            inputMode="numeric"
            value={accessFailedCount}
            onChange={(e) => setAccessFailedCount(e.target.value)}
            error={errors.fields.accessFailedCount}
            helper="From 0 up to the platform limit (5)."
          />

          <div className="ar-form__actions">
            <Button type="submit" variant="primary" loading={saving}>
              Save account internals
            </Button>
          </div>
        </form>
      </div>
    </Panel>
  );
}
