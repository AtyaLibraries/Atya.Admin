import { useCallback, useEffect, useMemo, useState } from "react";
import { useManifest } from "../../manifest/ManifestContext";
import { Alert } from "../../ui/Alert";
import { Badge } from "../../ui/Badge";
import { Button } from "../../ui/Button";
import { Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { getEffectivePermissions, type EffectivePermission } from "./api";
import { groupTitle } from "./PermissionMatrix";
import "./access.css";

/**
 * What a user can do and which roles grant it. Needs `access.roles.read`; the parent decides whether to render it.
 * `refreshKey` reloads the list (for example after the user's roles changed).
 */
export function EffectivePermissionsSection({ userId, refreshKey }: { userId: string; refreshKey?: unknown }) {
  const { modules } = useManifest();
  const [items, setItems] = useState<EffectivePermission[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setItems(await getEffectivePermissions(userId));
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : "Unknown error");
    } finally {
      setLoading(false);
    }
  }, [userId]);

  useEffect(() => {
    void load();
  }, [load, refreshKey]);

  const groups = useMemo(() => {
    const byGroup = new Map<string, EffectivePermission[]>();
    for (const item of items) {
      const key = item.name.split(".")[0] ?? item.name;
      byGroup.set(key, [...(byGroup.get(key) ?? []), item]);
    }
    return [...byGroup.entries()]
      .map(([id, list]) => ({ id, title: groupTitle(id, modules), list }))
      .sort((a, b) => a.title.localeCompare(b.title));
  }, [items, modules]);

  let body;
  if (loading && items.length === 0) {
    body = <Spinner label="Loading effective permissions" />;
  } else if (error) {
    body = (
      <div className="ar-stack">
        <Alert tone="error" title="Could not load effective permissions">
          {error}
        </Alert>
        <div>
          <Button onClick={() => void load()}>Try again</Button>
        </div>
      </div>
    );
  } else if (items.length === 0) {
    body = <p className="ar-muted">This user has no permissions.</p>;
  } else {
    body = (
      <div className="ar-stack">
        {groups.map((group) => (
          <section key={group.id} aria-label={`${group.title} permissions`}>
            <h3 className="ar-field__label">{group.title}</h3>
            <ul className="ar-matrix__list">
              {group.list.map((p) => (
                <li key={p.name} className="ar-matrix__row">
                  <span className="ar-matrix__name">{p.displayName}</span>
                  {p.isDangerous && <Badge tone="warning">Dangerous</Badge>}
                  <code className="ar-matrix__id">{p.name}</code>
                  <span className="ar-matrix__sources">
                    <span className="ar-visually-hidden">Granted by:</span>
                    {p.sources.map((role) => (
                      <Badge key={role} tone="neutral">
                        {role}
                      </Badge>
                    ))}
                  </span>
                </li>
              ))}
            </ul>
          </section>
        ))}
      </div>
    );
  }

  return <Panel title="Effective permissions">{body}</Panel>;
}
