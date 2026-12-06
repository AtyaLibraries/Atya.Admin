import { useId, useMemo } from "react";
import { useAuth } from "../../auth/AuthContext";
import { useManifest, type PermissionDefinition } from "../../manifest/ManifestContext";
import { Badge } from "../../ui/Badge";
import { Panel } from "../../ui/Panel";
import "./access.css";

interface PermissionMatrixProps {
  /** Selected permission names. */
  selected: ReadonlySet<string>;
  onChange: (next: Set<string>) => void;
  /** Nothing can be changed (no write access, or the built-in super-admin role). */
  readOnly?: boolean;
}

/** Display name of a permission group: the module's display name; `admin` is the platform itself. */
export function groupTitle(groupId: string, modules: { id: string; displayName: string }[]): string {
  if (groupId === "admin") {
    return "Platform";
  }
  return modules.find((m) => m.id === groupId)?.displayName ?? groupId;
}

/**
 * Permission matrix: one panel per module (first segment of the permission name), a checkbox per permission.
 * Permissions the signed-in user doesn't hold are disabled (mirrors rule R1; the server is the authority).
 */
export function PermissionMatrix({ selected, onChange, readOnly = false }: PermissionMatrixProps) {
  const { permissions, modules } = useManifest();
  const { session } = useAuth();
  const held = useMemo(() => new Set(session.status === "authenticated" ? session.user.permissions : []), [session]);
  const idPrefix = useId();

  const groups = useMemo(() => {
    const byGroup = new Map<string, PermissionDefinition[]>();
    for (const permission of permissions) {
      const key = permission.name.split(".")[0] ?? permission.name;
      byGroup.set(key, [...(byGroup.get(key) ?? []), permission]);
    }
    return [...byGroup.entries()]
      .map(([id, items]) => ({ id, title: groupTitle(id, modules), items }))
      .sort((a, b) => a.title.localeCompare(b.title));
  }, [permissions, modules]);

  function toggle(name: string, checked: boolean) {
    const next = new Set(selected);
    if (checked) {
      next.add(name);
    } else {
      next.delete(name);
    }
    onChange(next);
  }

  return (
    <div className="ar-matrix">
      {groups.map((group) => (
        <Panel key={group.id} title={group.title}>
          <fieldset>
            <legend className="ar-visually-hidden">{group.title} permissions</legend>
            <ul className="ar-matrix__list">
              {group.items.map((permission) => {
                const inputId = `${idPrefix}-${permission.name}`;
                const hintId = `${inputId}-hint`;
                const lacks = !held.has(permission.name);
                const disabled = readOnly || lacks;
                const showHint = !readOnly && lacks;
                return (
                  <li key={permission.name} className="ar-matrix__item">
                    <div className="ar-matrix__row">
                      <div className="ar-checkbox">
                        <input
                          id={inputId}
                          type="checkbox"
                          className="ar-checkbox__input"
                          checked={selected.has(permission.name)}
                          disabled={disabled}
                          aria-describedby={showHint ? hintId : undefined}
                          onChange={(event) => toggle(permission.name, event.target.checked)}
                        />
                        <label htmlFor={inputId} className="ar-matrix__name">
                          {permission.displayName}
                        </label>
                      </div>
                      {permission.isDangerous && <Badge tone="warning">Dangerous</Badge>}
                      <code className="ar-matrix__id">{permission.name}</code>
                    </div>
                    {showHint && (
                      <p id={hintId} className="ar-matrix__hint">
                        You don't hold this permission
                      </p>
                    )}
                  </li>
                );
              })}
            </ul>
          </fieldset>
        </Panel>
      ))}
    </div>
  );
}
