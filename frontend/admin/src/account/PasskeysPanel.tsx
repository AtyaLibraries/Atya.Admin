import { useCallback, useEffect, useState, type FormEvent } from "react";
import { Fingerprint, Pencil, Trash2 } from "lucide-react";
import { api } from "../api/client";
import { useAuth, type CurrentUser } from "../auth/AuthContext";
import { Alert } from "../ui/Alert";
import { Button, IconButton } from "../ui/Button";
import { ConfirmDialog } from "../ui/ConfirmDialog";
import { TextField } from "../ui/Field";
import { EmptyState, Panel } from "../ui/Panel";
import { Spinner } from "../ui/Spinner";
import { Table } from "../ui/Table";
import { toFormErrors } from "../ui/formErrors";
import { addPasskey, listPasskeys, passkeyCreationOptions, removePasskey, renamePasskey, type Passkey } from "./api";
import { createPasskey, passkeysAvailable, PasskeyCancelled } from "./webauthn";
import "./account.css";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "long", timeStyle: "short" });

/** My account → Passkeys. */
export function PasskeysPanel() {
  const { setUser } = useAuth();
  const [passkeys, setPasskeys] = useState<Passkey[] | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const [adding, setAdding] = useState(false);
  const [newName, setNewName] = useState("");
  const [nameError, setNameError] = useState<string | undefined>();
  const [creating, setCreating] = useState(false);

  const [renaming, setRenaming] = useState<Passkey | null>(null);
  const [renameValue, setRenameValue] = useState("");
  const [renameError, setRenameError] = useState<string | undefined>();
  const [savingName, setSavingName] = useState(false);

  const [removing, setRemoving] = useState<Passkey | null>(null);
  const [removeBusy, setRemoveBusy] = useState(false);

  const load = useCallback(async () => {
    try {
      setPasskeys(await listPasskeys());
      setLoadError(null);
    } catch (failure) {
      setLoadError(failure instanceof Error ? failure.message : "Unknown error");
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  /** A passkey can satisfy "two-factor required": let the app see the user's new state. */
  async function refreshUser() {
    try {
      setUser(await api<CurrentUser>("/auth/me"));
    } catch {
      // The session logic handles a real failure on the next request.
    }
  }

  async function create(event: FormEvent) {
    event.preventDefault();
    const name = newName.trim() || "Passkey";
    if (name.length > 64) {
      setNameError("Use 64 characters or fewer.");
      return;
    }
    setCreating(true);
    setNameError(undefined);
    setError(null);
    setNotice(null);
    try {
      const options = await passkeyCreationOptions();
      const credential = await createPasskey(options);
      await addPasskey(credential, name);
      setAdding(false);
      setNewName("");
      setNotice(`Passkey "${name}" added.`);
      await load();
      await refreshUser();
    } catch (failure) {
      if (failure instanceof PasskeyCancelled) {
        return; // The person dismissed the browser prompt: nothing went wrong.
      }
      const errors = toFormErrors(failure, ["name"]);
      if (errors.fields.name) {
        setNameError(errors.fields.name);
      } else {
        setError(errors.general ?? "Something went wrong.");
      }
    } finally {
      setCreating(false);
    }
  }

  async function saveName() {
    if (!renaming) {
      return;
    }
    const name = renameValue.trim();
    if (name === "" || name.length > 64) {
      setRenameError(name === "" ? "Enter a name." : "Use 64 characters or fewer.");
      return;
    }
    setSavingName(true);
    setRenameError(undefined);
    try {
      await renamePasskey(renaming.id, name);
      setRenaming(null);
      setNotice("Passkey renamed.");
      await load();
    } catch (failure) {
      const errors = toFormErrors(failure, ["name"]);
      setRenameError(errors.fields.name ?? errors.general ?? "Something went wrong.");
    } finally {
      setSavingName(false);
    }
  }

  async function remove() {
    if (!removing) {
      return;
    }
    setRemoveBusy(true);
    setError(null);
    try {
      await removePasskey(removing.id);
      setNotice(`Passkey "${removing.name}" removed.`);
      await load();
      await refreshUser();
    } catch (failure) {
      setError(toFormErrors(failure).general ?? "Something went wrong.");
    } finally {
      setRemoveBusy(false);
      setRemoving(null);
    }
  }

  const supported = passkeysAvailable();

  if (loadError) {
    return (
      <Panel title="Passkeys">
        <div className="ar-stack">
          <Alert tone="error" title="Could not load passkeys">
            {loadError}
          </Alert>
          <div>
            <Button onClick={() => void load()}>Try again</Button>
          </div>
        </div>
      </Panel>
    );
  }

  if (!passkeys) {
    return (
      <Panel title="Passkeys">
        <Spinner label="Loading passkeys" />
      </Panel>
    );
  }

  return (
    <Panel
      title="Passkeys"
      actions={
        supported && !adding ? (
          <Button icon={<Fingerprint />} onClick={() => { setAdding(true); setNameError(undefined); setNotice(null); }}>
            Add passkey
          </Button>
        ) : undefined
      }
    >
      <div className="ar-stack">
        {notice && <Alert tone="success">{notice}</Alert>}
        {error && <Alert tone="error">{error}</Alert>}
        {!supported && <Alert tone="info">This browser does not support passkeys, so you cannot add one here. Your existing passkeys are listed below.</Alert>}

        {adding && (
          <form className="ar-form ar-narrow" onSubmit={create} noValidate>
            <TextField
              label="Passkey name"
              autoComplete="off"
              maxLength={64}
              autoFocus
              value={newName}
              onChange={(e) => setNewName(e.target.value)}
              error={nameError}
              helper="For example: Work laptop. Leave empty to use “Passkey”."
            />
            <div className="ar-form__actions">
              <Button type="submit" variant="primary" loading={creating}>
                Continue
              </Button>
              <Button disabled={creating} onClick={() => setAdding(false)}>
                Cancel
              </Button>
            </div>
          </form>
        )}

        {passkeys.length === 0 ? (
          <EmptyState icon={<Fingerprint />} title="No passkeys yet">
            A passkey lets you sign in with your fingerprint, face or device PIN instead of a password.
          </EmptyState>
        ) : (
          <Table
            rows={passkeys}
            rowKey={(row) => row.id}
            emptyText="No passkeys."
            columns={[
              { key: "name", header: "Name", render: (row) => row.name },
              { key: "created", header: "Created", render: (row) => dateFormat.format(new Date(row.createdAt)) },
              {
                key: "actions",
                header: "Actions",
                render: (row) => (
                  <div className="ar-actions">
                    <IconButton label={`Rename ${row.name}`} onClick={() => { setRenaming(row); setRenameValue(row.name); setRenameError(undefined); }}>
                      <Pencil />
                    </IconButton>
                    <IconButton label={`Remove ${row.name}`} onClick={() => setRemoving(row)}>
                      <Trash2 />
                    </IconButton>
                  </div>
                ),
              },
            ]}
          />
        )}
      </div>

      <ConfirmDialog
        open={renaming !== null}
        title="Rename passkey"
        confirmLabel="Save name"
        loading={savingName}
        onConfirm={() => void saveName()}
        onCancel={() => setRenaming(null)}
      >
        <form className="ar-form" onSubmit={(e) => { e.preventDefault(); if (!savingName) void saveName(); }} noValidate>
          <TextField label="Passkey name" autoComplete="off" maxLength={64} value={renameValue} onChange={(e) => setRenameValue(e.target.value)} error={renameError} />
        </form>
      </ConfirmDialog>

      <ConfirmDialog
        open={removing !== null}
        title="Remove this passkey?"
        confirmLabel="Remove passkey"
        tone="danger"
        loading={removeBusy}
        onConfirm={() => void remove()}
        onCancel={() => setRemoving(null)}
      >
        {removing && `“${removing.name}” can no longer be used to sign in. You can add it again later.`}
      </ConfirmDialog>
    </Panel>
  );
}
