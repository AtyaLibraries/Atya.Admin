import { useState, type FormEvent } from "react";
import { Link, useNavigate } from "react-router";
import { ArrowLeft } from "lucide-react";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { TextField } from "../../ui/Field";
import { Panel } from "../../ui/Panel";
import { toFormErrors, type FormErrors } from "../../ui/formErrors";
import { createUser } from "./api";

const FIELDS = ["email", "displayName", "password"] as const;

export function UserCreatePage() {
  const navigate = useNavigate();
  const [email, setEmail] = useState("");
  const [displayName, setDisplayName] = useState("");
  const [password, setPassword] = useState("");
  const [errors, setErrors] = useState<FormErrors>({ fields: {} });
  const [saving, setSaving] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setSaving(true);
    setErrors({ fields: {} });
    try {
      const user = await createUser({ email: email.trim(), displayName: displayName.trim(), password });
      navigate(`/users/${user.id}`, { state: { notice: "User created." } });
    } catch (failure) {
      setErrors(toFormErrors(failure, FIELDS));
      setSaving(false);
    }
  }

  return (
    <div className="ar-page">
      <header className="ar-page__header">
        <p className="ar-page__overline">Access</p>
        <h1 className="ar-page__title">New user</h1>
        <p>
          <Link to="/users" className="ar-backlink">
            <ArrowLeft aria-hidden="true" /> Back to users
          </Link>
        </p>
      </header>

      <Panel title="Account">
        <form className="ar-form ar-narrow" onSubmit={submit} noValidate>
          {errors.general && <Alert tone="error" title="Could not create the user">{errors.general}</Alert>}
          <TextField label="Email" type="email" autoComplete="off" required value={email} onChange={(e) => setEmail(e.target.value)} error={errors.fields.email} />
          <TextField label="Display name" autoComplete="off" required value={displayName} onChange={(e) => setDisplayName(e.target.value)} error={errors.fields.displayName} />
          <TextField
            label="Password"
            type="password"
            autoComplete="new-password"
            required
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            error={errors.fields.password}
            helper="At least 12 characters, with at least 4 different characters."
          />
          <div className="ar-form__actions">
            <Button type="submit" variant="primary" loading={saving}>
              Create user
            </Button>
            <Link to="/users" className="ar-button ar-button--ghost">
              Cancel
            </Link>
          </div>
        </form>
      </Panel>
    </div>
  );
}
