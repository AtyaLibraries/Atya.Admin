import { useCallback, useEffect, useState, type FormEvent } from "react";
import { Pencil, Trash2 } from "lucide-react";
import { Alert } from "../../ui/Alert";
import { Badge } from "../../ui/Badge";
import { Button, IconButton } from "../../ui/Button";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { DataTable, type DataColumn } from "../../ui/DataTable";
import { TextField } from "../../ui/Field";
import { Panel } from "../../ui/Panel";
import { toFormErrors, type FormErrors } from "../../ui/formErrors";
import { addUserClaim, listUserClaims, removeUserClaim, replaceUserClaim, type UserClaim } from "./api";

const claimKey = (c: { type: string; value: string }) => `${c.type}\u0000${c.value}`;

/** User claims (AspNetUserClaims). Needs `users.advanced`; the parent decides whether to render it. */
export function UserClaimsSection({ userId }: { userId: string }) {
  const [claims, setClaims] = useState<UserClaim[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [editing, setEditing] = useState<UserClaim | null>(null);
  const [type, setType] = useState("");
  const [value, setValue] = useState("");
  const [errors, setErrors] = useState<FormErrors>({ fields: {} });
  const [saving, setSaving] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);

  const [removing, setRemoving] = useState<UserClaim | null>(null);
  const [removeBusy, setRemoveBusy] = useState(false);
  const [removeError, setRemoveError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      setClaims(await listUserClaims(userId));
      setLoadError(null);
    } catch (failure) {
      setLoadError(failure instanceof Error ? failure.message : "Unknown error");
    } finally {
      setLoading(false);
    }
  }, [userId]);

  useEffect(() => {
    setClaims([]);
    void load();
  }, [load]);

  function resetForm() {
    setEditing(null);
    setType("");
    setValue("");
    setErrors({ fields: {} });
  }

  function startEdit(claim: UserClaim) {
    setEditing(claim);
    setType(claim.type);
    setValue(claim.value);
    setErrors({ fields: {} });
    setNotice(null);
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    setSaving(true);
    setErrors({ fields: {} });
    setNotice(null);
    try {
      const body = { type: type.trim(), value };
      if (editing) {
        await replaceUserClaim(userId, { ...body, currentType: editing.type, currentValue: editing.value });
      } else {
        await addUserClaim(userId, body);
      }
      const wasEditing = editing !== null;
      resetForm();
      await load();
      setNotice(wasEditing ? "Claim updated." : "Claim added.");
    } catch (failure) {
      setErrors(toFormErrors(failure, ["type", "value"]));
    } finally {
      setSaving(false);
    }
  }

  async function confirmRemove() {
    if (!removing) {
      return;
    }
    setRemoveBusy(true);
    setRemoveError(null);
    setNotice(null);
    try {
      await removeUserClaim(userId, { type: removing.type, value: removing.value });
      if (editing && claimKey(editing) === claimKey(removing)) {
        resetForm();
      }
      setRemoving(null);
      await load();
      setNotice("Claim removed.");
    } catch (failure) {
      const e = toFormErrors(failure);
      setRemoveError(e.general ?? Object.values(e.fields).join(" ") ?? "Something went wrong.");
      setRemoving(null);
    } finally {
      setRemoveBusy(false);
    }
  }

  const columns: DataColumn<UserClaim>[] = [
    {
      key: "type",
      header: "Type",
      render: (c) => (
        <>
          <code>{c.type}</code> {c.isReserved && <Badge tone="info">Platform</Badge>}
        </>
      ),
    },
    { key: "value", header: "Value", render: (c) => <code>{c.value}</code> },
    {
      key: "actions",
      header: "Actions",
      render: (c) =>
        c.isReserved ? (
          <span className="ar-muted">Managed by the platform</span>
        ) : (
          <span className="ar-form__actions">
            <IconButton label={`Edit claim ${c.type}`} onClick={() => startEdit(c)}>
              <Pencil />
            </IconButton>
            <IconButton label={`Remove claim ${c.type}`} onClick={() => { setRemoveError(null); setRemoving(c); }}>
              <Trash2 />
            </IconButton>
          </span>
        ),
    },
  ];

  return (
    <Panel title="Claims">
      <div className="ar-stack">
        <p className="ar-muted">Claims don't grant admin permissions — those come from roles.</p>
        {notice && <Alert tone="success">{notice}</Alert>}
        {removeError && <Alert tone="error" title="Could not remove the claim">{removeError}</Alert>}

        <DataTable
          caption="User claims"
          columns={columns}
          rows={claims}
          rowKey={claimKey}
          loading={loading}
          error={loadError}
          onRetry={() => void load()}
          empty={{ title: "No claims", message: "This user has no claims." }}
        />

        <form className="ar-form ar-narrow" onSubmit={submit} noValidate>
          <h3 className="ar-field__label">{editing ? "Edit claim" : "Add a claim"}</h3>
          {errors.general && <Alert tone="error" title="Could not save the claim">{errors.general}</Alert>}
          <TextField label="Type" autoComplete="off" required value={type} onChange={(e) => setType(e.target.value)} error={errors.fields.type} helper="No spaces." />
          <TextField label="Value" autoComplete="off" required value={value} onChange={(e) => setValue(e.target.value)} error={errors.fields.value} />
          <div className="ar-form__actions">
            <Button type="submit" variant="primary" loading={saving}>
              {editing ? "Save claim" : "Add claim"}
            </Button>
            {editing && <Button onClick={resetForm}>Cancel</Button>}
          </div>
        </form>
      </div>

      <ConfirmDialog
        open={removing !== null}
        title="Remove this claim?"
        confirmLabel="Remove claim"
        tone="danger"
        loading={removeBusy}
        onConfirm={() => void confirmRemove()}
        onCancel={() => setRemoving(null)}
      >
        {removing && `Remove ${removing.type} = ${removing.value} from this user.`}
      </ConfirmDialog>
    </Panel>
  );
}
