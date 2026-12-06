import { useCallback, useEffect, useMemo, useState, type FormEvent } from "react";
import { useAuth, useCan } from "../../auth/AuthContext";
import { Alert } from "../../ui/Alert";
import { Badge } from "../../ui/Badge";
import { Button } from "../../ui/Button";
import { Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { toFormErrors } from "../../ui/formErrors";
import { getUserRoles, listRoles, setUserRoles, type Role } from "./api";
import "./access.css";

interface UserRolesSectionProps {
  userId: string;
  /** Called after the roles were saved, so the page can refresh the user. */
  onSaved?: () => void | Promise<void>;
}

const sameSet = (a: ReadonlySet<string>, b: ReadonlySet<string>) => a.size === b.size && [...a].every((x) => b.has(x));

/**
 * Roles of one user. Needs `access.roles.read`; the parent decides whether to render it.
 * Editable with `access.roles.assign`, except on your own user. Mirrors R4/R5; the server is the authority.
 */
export function UserRolesSection({ userId, onSaved }: UserRolesSectionProps) {
  const { session } = useAuth();
  const canAssign = useCan("access.roles.assign");
  const me = session.status === "authenticated" ? session.user : null;
  const isSelf = me !== null && me.id.toLowerCase() === userId.toLowerCase();
  const held = useMemo(() => new Set(me?.permissions ?? []), [me]);

  const [roles, setRoles] = useState<Role[]>([]);
  const [current, setCurrent] = useState<Set<string>>(new Set());
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setLoadError(null);
    try {
      const [all, assigned] = await Promise.all([listRoles(), getUserRoles(userId)]);
      const ids = new Set(assigned.map((r) => r.id));
      setRoles(all);
      setCurrent(ids);
      setSelected(new Set(ids));
    } catch (failure) {
      setLoadError(failure instanceof Error ? failure.message : "Unknown error");
    } finally {
      setLoading(false);
    }
  }, [userId]);

  useEffect(() => {
    setNotice(null);
    setSaveError(null);
    void load();
  }, [load]);

  const readOnly = !canAssign || isSelf;
  const dirty = !sameSet(current, selected);
  const canAssignRole = (role: Role) => role.permissions.every((p) => held.has(p));

  function toggle(roleId: string, checked: boolean) {
    const next = new Set(selected);
    if (checked) {
      next.add(roleId);
    } else {
      next.delete(roleId);
    }
    setSelected(next);
  }

  async function save(event: FormEvent) {
    event.preventDefault();
    setSaving(true);
    setSaveError(null);
    setNotice(null);
    try {
      const saved = await setUserRoles(userId, [...selected]);
      const ids = new Set(saved.map((r) => r.id));
      setCurrent(ids);
      setSelected(new Set(ids));
      setNotice("Roles saved.");
      await onSaved?.();
    } catch (failure) {
      setSaveError(toFormErrors(failure).general ?? "Something went wrong.");
    } finally {
      setSaving(false);
    }
  }

  let body;
  if (loading) {
    body = <Spinner label="Loading roles" />;
  } else if (loadError) {
    body = (
      <div className="ar-stack">
        <Alert tone="error" title="Could not load roles">
          {loadError}
        </Alert>
        <div>
          <Button onClick={() => void load()}>Try again</Button>
        </div>
      </div>
    );
  } else if (roles.length === 0) {
    body = <p className="ar-muted">No roles exist yet.</p>;
  } else {
    body = (
      <form className="ar-form" onSubmit={save} noValidate>
        {isSelf && <Alert tone="info">You cannot change your own roles.</Alert>}
        {notice && <Alert tone="success">{notice}</Alert>}
        {saveError && (
          <Alert tone="error" title="Could not save roles">
            {saveError}
          </Alert>
        )}
        <fieldset className="ar-matrix">
          <legend className="ar-visually-hidden">Roles</legend>
          <ul className="ar-matrix__list">
            {roles.map((role) => {
              const inputId = `user-role-${role.id}`;
              const hintId = `${inputId}-hint`;
              const lacks = !canAssignRole(role);
              const showHint = !readOnly && lacks;
              return (
                <li key={role.id} className="ar-matrix__item">
                  <div className="ar-matrix__row">
                    <div className="ar-checkbox">
                      <input
                        id={inputId}
                        type="checkbox"
                        className="ar-checkbox__input"
                        checked={selected.has(role.id)}
                        disabled={readOnly || lacks}
                        aria-describedby={showHint ? hintId : undefined}
                        onChange={(event) => toggle(role.id, event.target.checked)}
                      />
                      <label htmlFor={inputId} className="ar-matrix__name">
                        {role.name}
                      </label>
                    </div>
                    {role.isBuiltIn && <Badge tone="info">Built-in</Badge>}
                  </div>
                  {showHint && (
                    <p id={hintId} className="ar-matrix__hint">
                      You don't hold all of this role's permissions
                    </p>
                  )}
                </li>
              );
            })}
          </ul>
        </fieldset>
        {!readOnly && (
          <div className="ar-form__actions">
            <Button type="submit" variant="primary" loading={saving} disabled={!dirty}>
              Save roles
            </Button>
          </div>
        )}
      </form>
    );
  }

  return <Panel title="Roles">{body}</Panel>;
}
