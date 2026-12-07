import { useEffect, useMemo, useState, type FormEvent } from "react";
import { Link, useNavigate } from "react-router";
import { ArrowLeft } from "lucide-react";
import { useAuth, useCan } from "../../auth/AuthContext";
import { Alert } from "../../ui/Alert";
import { Badge } from "../../ui/Badge";
import { Button } from "../../ui/Button";
import { TextField } from "../../ui/Field";
import { Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { toFormErrors, type FormErrors } from "../../ui/formErrors";
import { listRoles, type Role } from "../access/api";
import "../access/access.css";
import { inviteUser } from "./api";

const FIELDS = ["email", "displayName", "roleIds"] as const;

export function UserInvitePage() {
  const navigate = useNavigate();
  const { session } = useAuth();
  const canAssign = useCan("access.roles.assign");
  const canReadRoles = useCan("access.roles.read");
  const showRoles = canAssign && canReadRoles;
  const held = useMemo(() => new Set(session.status === "authenticated" ? session.user.permissions : []), [session]);

  const [email, setEmail] = useState("");
  const [displayName, setDisplayName] = useState("");
  const [roles, setRoles] = useState<Role[] | null>(null);
  const [rolesError, setRolesError] = useState<string | null>(null);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [errors, setErrors] = useState<FormErrors>({ fields: {} });
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    if (!showRoles) return;
    let cancelled = false;
    listRoles()
      .then((r) => !cancelled && setRoles(r))
      .catch((f: unknown) => !cancelled && setRolesError(f instanceof Error ? f.message : "Unknown error"));
    return () => {
      cancelled = true;
    };
  }, [showRoles]);

  function toggle(id: string, checked: boolean) {
    const next = new Set(selected);
    if (checked) next.add(id);
    else next.delete(id);
    setSelected(next);
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    setSaving(true);
    setErrors({ fields: {} });
    try {
      const body = { email: email.trim(), displayName: displayName.trim(), ...(showRoles && selected.size > 0 ? { roleIds: [...selected] } : {}) };
      const user = await inviteUser(body);
      navigate(`/users/${user.id}`, { state: { notice: `Invitation sent to ${user.email}.` } });
    } catch (failure) {
      setErrors(toFormErrors(failure, FIELDS));
      setSaving(false);
    }
  }

  return (
    <div className="ar-page">
      <header className="ar-page__header">
        <p className="ar-page__overline">Access</p>
        <h1 className="ar-page__title">Invite user</h1>
        <p>
          <Link to="/users" className="ar-backlink">
            <ArrowLeft aria-hidden="true" /> Back to users
          </Link>
        </p>
      </header>

      <Panel title="Invitation">
        <form className="ar-form ar-narrow" onSubmit={submit} noValidate>
          {errors.general && (
            <Alert tone="error" title="Could not send the invitation">
              {errors.general}
            </Alert>
          )}
          <p className="ar-muted">We email a link where the person sets their own password.</p>
          <TextField label="Email" type="email" autoComplete="off" required value={email} onChange={(e) => setEmail(e.target.value)} error={errors.fields.email} />
          <TextField label="Display name" autoComplete="off" required value={displayName} onChange={(e) => setDisplayName(e.target.value)} error={errors.fields.displayName} />

          {showRoles && (
            <fieldset className="ar-matrix">
              <legend className="ar-field__label">Roles (optional)</legend>
              {rolesError ? (
                <Alert tone="error" title="Could not load roles">
                  {rolesError}
                </Alert>
              ) : roles === null ? (
                <Spinner label="Loading roles" />
              ) : roles.length === 0 ? (
                <p className="ar-muted">No roles exist yet.</p>
              ) : (
                <ul className="ar-matrix__list">
                  {roles.map((role) => {
                    const inputId = `invite-role-${role.id}`;
                    const hintId = `${inputId}-hint`;
                    const lacks = !role.permissions.every((p) => held.has(p));
                    return (
                      <li key={role.id} className="ar-matrix__item">
                        <div className="ar-matrix__row">
                          <div className="ar-checkbox">
                            <input
                              id={inputId}
                              type="checkbox"
                              className="ar-checkbox__input"
                              checked={selected.has(role.id)}
                              disabled={lacks}
                              aria-describedby={lacks ? hintId : undefined}
                              onChange={(e) => toggle(role.id, e.target.checked)}
                            />
                            <label htmlFor={inputId} className="ar-matrix__name">
                              {role.name}
                            </label>
                          </div>
                          {role.isBuiltIn && <Badge tone="info">Built-in</Badge>}
                        </div>
                        {lacks && (
                          <p id={hintId} className="ar-matrix__hint">
                            You don't hold all of this role's permissions
                          </p>
                        )}
                      </li>
                    );
                  })}
                </ul>
              )}
              {errors.fields.roleIds && <p className="ar-field__error">{errors.fields.roleIds}</p>}
            </fieldset>
          )}

          <div className="ar-form__actions">
            <Button type="submit" variant="primary" loading={saving}>
              Send invitation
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
