import { useCallback, useEffect, useState } from "react";
import { Fingerprint, Trash2 } from "lucide-react";
import { Alert } from "../../ui/Alert";
import { Button, IconButton } from "../../ui/Button";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { Table } from "../../ui/Table";
import { toFormErrors } from "../../ui/formErrors";
import "../../account/account.css";
import { listUserPasskeys, removeUserPasskey, type UserPasskey } from "./api";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "long", timeStyle: "short" });

/** A user's passkeys: list and remove. Needs `users.advanced`; the parent decides whether to render it. */
export function UserPasskeysSection({ userId }: { userId: string }) {
  const [passkeys, setPasskeys] = useState<UserPasskey[] | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [removing, setRemoving] = useState<UserPasskey | null>(null);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    try {
      setPasskeys(await listUserPasskeys(userId));
      setLoadError(null);
    } catch (failure) {
      setLoadError(failure instanceof Error ? failure.message : "Unknown error");
    }
  }, [userId]);

  useEffect(() => {
    setPasskeys(null);
    void load();
  }, [load]);

  async function remove() {
    if (!removing) {
      return;
    }
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      await removeUserPasskey(userId, removing.id);
      setNotice(`Passkey "${removing.name}" removed.`);
      await load();
    } catch (failure) {
      setError(toFormErrors(failure).general ?? "Something went wrong.");
    } finally {
      setBusy(false);
      setRemoving(null);
    }
  }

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
    <Panel title="Passkeys">
      <div className="ar-stack">
        {notice && <Alert tone="success">{notice}</Alert>}
        {error && <Alert tone="error">{error}</Alert>}
        <Table
          rows={passkeys}
          rowKey={(row) => row.id}
          emptyText="This user has no passkeys."
          columns={[
            {
              key: "name",
              header: "Name",
              render: (row) => (
                <span className="ar-passkey-name">
                  <Fingerprint aria-hidden="true" width="16" height="16" /> {row.name}
                </span>
              ),
            },
            { key: "created", header: "Created", render: (row) => dateFormat.format(new Date(row.createdAt)) },
            {
              key: "actions",
              header: "Actions",
              render: (row) => (
                <IconButton label={`Remove passkey ${row.name}`} onClick={() => setRemoving(row)}>
                  <Trash2 />
                </IconButton>
              ),
            },
          ]}
        />
      </div>

      <ConfirmDialog
        open={removing !== null}
        title="Remove this passkey?"
        confirmLabel="Remove passkey"
        tone="danger"
        loading={busy}
        onConfirm={() => void remove()}
        onCancel={() => setRemoving(null)}
      >
        {removing && `“${removing.name}” can no longer be used by this user to sign in.`}
      </ConfirmDialog>
    </Panel>
  );
}
