import { useCallback, useEffect, useMemo, useState, type FormEvent } from "react";
import { Link, useLocation, useNavigate, useParams } from "react-router";
import { ArrowLeft, ShieldOff, Trash2 } from "lucide-react";
import { ApiError } from "../../api/client";
import { useCan } from "../../auth/AuthContext";
import { useManifest } from "../../manifest/ManifestContext";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { TextField } from "../../ui/Field";
import { EmptyState, Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { toFormErrors, type FormErrors } from "../../ui/formErrors";
import { createRole, deleteRole, getRole, updateRole, type Role } from "./api";
import { PermissionMatrix } from "./PermissionMatrix";

const sameSet = (a: ReadonlySet<string>, b: readonly string[]) => a.size === b.length && b.every((x) => a.has(x));

/** Create (`/roles/new`) and edit (`/roles/:id`) a role. */
export function RoleEditPage() {
  const { id } = useParams();
  const isNew = id === undefined;
  const location = useLocation();
  const navigate = useNavigate();
  const canWrite = useCan("access.roles.write");
  const { permissions: declared } = useManifest();

  const [role, setRole] = useState<Role | null>(null);
  const [loadError, setLoadError] = useState<{ status: number; message: string } | null>(null);
  const [notice, setNotice] = useState<string | null>((location.state as { notice?: string } | null)?.notice ?? null);

  const [name, setName] = useState("");
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [errors, setErrors] = useState<FormErrors>({ fields: {} });
  const [conflict, setConflict] = useState(false);
  const [saving, setSaving] = useState(false);
  const [confirmDangerous, setConfirmDangerous] = useState<string[] | null>(null);

  const [confirmDelete, setConfirmDelete] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [deleteError, setDeleteError] = useState<string | null>(null);

  const apply = useCallback((loaded: Role) => {
    setRole(loaded);
    setName(loaded.name);
    setSelected(new Set(loaded.permissions));
  }, []);

  const load = useCallback(async () => {
    if (id === undefined) {
      return;
    }
    try {
      apply(await getRole(id));
      setLoadError(null);
      setConflict(false);
    } catch (failure) {
      setLoadError({ status: failure instanceof ApiError ? failure.status : 0, message: failure instanceof Error ? failure.message : "Unknown error" });
    }
  }, [id, apply]);

  useEffect(() => {
    setRole(null);
    setLoadError(null);
    setErrors({ fields: {} });
    setConflict(false);
    if (id === undefined) {
      setName("");
      setSelected(new Set());
    } else {
      void load();
    }
  }, [id, load]);

  const readOnly = !canWrite || (role?.isBuiltIn ?? false);

  const dangerousNames = useMemo(() => new Set(declared.filter((p) => p.isDangerous).map((p) => p.name)), [declared]);

  /** Dangerous permissions this save adds (not on the role yet). */
  const addedDangerous = useMemo(
    () => [...selected].filter((p) => dangerousNames.has(p) && !(role?.permissions.includes(p) ?? false)).sort(),
    [selected, dangerousNames, role],
  );

  async function persist() {
    setSaving(true);
    setErrors({ fields: {} });
    setConflict(false);
    setNotice(null);
    const body = { name: name.trim(), permissions: [...selected].sort() };
    try {
      if (isNew) {
        const created = await createRole(body);
        navigate(`/roles/${created.id}`, { replace: true, state: { notice: "Role created." } });
        return;
      }
      const updated = await updateRole(id, { ...body, concurrencyStamp: role?.concurrencyStamp ?? "" });
      apply(updated);
      setNotice("Changes saved.");
    } catch (failure) {
      if (failure instanceof ApiError && failure.status === 409) {
        setConflict(true);
      } else {
        setErrors(toFormErrors(failure, ["name", "permissions"]));
      }
    } finally {
      setSaving(false);
      setConfirmDangerous(null);
    }
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (addedDangerous.length > 0) {
      setConfirmDangerous(addedDangerous);
    } else {
      void persist();
    }
  }

  async function remove() {
    if (id === undefined) {
      return;
    }
    setDeleting(true);
    setDeleteError(null);
    try {
      await deleteRole(id);
      navigate("/roles", { replace: true, state: { notice: `Role "${role?.name ?? ""}" deleted.` } });
    } catch (failure) {
      setDeleteError(toFormErrors(failure).general ?? "Something went wrong.");
      setConfirmDelete(false);
    } finally {
      setDeleting(false);
    }
  }

  if (loadError) {
    return (
      <div className="ar-page">
        <Panel>
          {loadError.status === 404 ? (
            <EmptyState icon={<ShieldOff />} title="Role not found" action={<Link to="/roles">Back to roles</Link>}>
              This role does not exist or was deleted.
            </EmptyState>
          ) : (
            <div className="ar-stack">
              <Alert tone="error" title="Could not load the role">
                {loadError.message}
              </Alert>
              <div>
                <Button onClick={() => void load()}>Try again</Button>
              </div>
            </div>
          )}
        </Panel>
      </div>
    );
  }

  if (!isNew && !role) {
    return <Spinner label="Loading role" />;
  }

  const dirty = isNew || (role !== null && (name.trim() !== role.name || !sameSet(selected, role.permissions)));
  const permissionsError = errors.fields.permissions;

  return (
    <div className="ar-page">
      <header className="ar-header-row">
        <div className="ar-page__header">
          <p className="ar-page__overline">Access</p>
          <h1 className="ar-page__title">{isNew ? "New role" : role?.name}</h1>
          <p>
            <Link to="/roles" className="ar-backlink">
              <ArrowLeft aria-hidden="true" /> Back to roles
            </Link>
          </p>
        </div>
        {!isNew && canWrite && !role?.isBuiltIn && (
          <Button variant="danger" icon={<Trash2 />} onClick={() => { setDeleteError(null); setConfirmDelete(true); }}>
            Delete role
          </Button>
        )}
      </header>

      {notice && <Alert tone="success">{notice}</Alert>}
      {deleteError && (
        <Alert tone="error" title="Could not delete the role">
          {deleteError}
        </Alert>
      )}
      {role?.isBuiltIn && (
        <Alert tone="info" title="Built-in role">
          The super-admin role always holds every permission and cannot be changed.
        </Alert>
      )}
      {role && role.unknownPermissions.length > 0 && (
        <Alert tone="warning" title="Unknown permissions">
          This role has permissions that no module declares any more: {role.unknownPermissions.map((p) => <code key={p}>{p} </code>)}
          {readOnly ? "They are dropped the next time the role is saved." : "They are dropped when you save."}
        </Alert>
      )}

      <form className="ar-form" onSubmit={submit} noValidate>
        {conflict && (
          <Alert tone="error" title="Could not save the role">
            Someone else changed this role. Reload and try again.
            <div>
              <Button onClick={() => void load()}>Reload</Button>
            </div>
          </Alert>
        )}
        {errors.general && (
          <Alert tone="error" title="Could not save the role">
            {errors.general}
          </Alert>
        )}
        {permissionsError && (
          <Alert tone="error" title="Invalid permissions">
            {permissionsError}
          </Alert>
        )}

        <Panel title="Role">
          <div className="ar-narrow">
            <TextField
              label="Name"
              autoComplete="off"
              required
              readOnly={readOnly}
              value={name}
              onChange={(e) => setName(e.target.value)}
              error={errors.fields.name}
              helper="Letters, digits, spaces, - and _. Up to 64 characters."
            />
          </div>
        </Panel>

        <PermissionMatrix selected={selected} onChange={setSelected} readOnly={readOnly} />

        {!readOnly && (
          <div className="ar-form__actions">
            <Button type="submit" variant="primary" loading={saving} disabled={!dirty}>
              {isNew ? "Create role" : "Save changes"}
            </Button>
          </div>
        )}
      </form>

      <ConfirmDialog
        open={confirmDangerous !== null}
        title="Grant dangerous permissions?"
        confirmLabel="Save role"
        tone="danger"
        loading={saving}
        onConfirm={() => void persist()}
        onCancel={() => setConfirmDangerous(null)}
      >
        <p>This adds permissions marked as dangerous. Everyone with this role gets them:</p>
        <ul>
          {(confirmDangerous ?? []).map((p) => (
            <li key={p}>
              <code>{p}</code>
            </li>
          ))}
        </ul>
      </ConfirmDialog>

      <ConfirmDialog
        open={confirmDelete}
        title="Delete this role?"
        confirmLabel="Delete role"
        tone="danger"
        loading={deleting}
        onConfirm={() => void remove()}
        onCancel={() => setConfirmDelete(false)}
      >
        {role &&
          (role.userCount === 0
            ? `Delete the role "${role.name}". No users hold it.`
            : `Delete the role "${role.name}". ${role.userCount} ${role.userCount === 1 ? "user" : "users"} will lose it and its permissions.`)}
      </ConfirmDialog>
    </div>
  );
}
