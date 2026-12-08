import { useCallback, useEffect, useState } from "react";
import { SessionsTable, type SessionInfo } from "../../account/SessionsTable";
import { ApiError } from "../../api/client";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { toFormErrors } from "../../ui/formErrors";
import { listUserSessions, revokeUserSession } from "./api";

/** A user's active sessions: list and sign out one. Needs `users.advanced`; ending one also needs the caller to manage the user (403 hides the action). */
export function UserSessionsSection({ userId }: { userId: string }) {
  const [sessions, setSessions] = useState<SessionInfo[] | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [canManage, setCanManage] = useState(true);
  const [ending, setEnding] = useState<SessionInfo | null>(null);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    try {
      setSessions(await listUserSessions(userId));
      setLoadError(null);
    } catch (failure) {
      setLoadError(failure instanceof Error ? failure.message : "Unknown error");
    }
  }, [userId]);

  useEffect(() => {
    setSessions(null);
    setCanManage(true);
    void load();
  }, [load]);

  async function signOut() {
    if (!ending) {
      return;
    }
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      await revokeUserSession(userId, ending.id);
      setNotice(`Signed out ${ending.browser}.`);
      await load();
    } catch (failure) {
      if (failure instanceof ApiError && failure.status === 403) {
        setCanManage(false);
      }
      setError(toFormErrors(failure).general ?? "Something went wrong.");
    } finally {
      setBusy(false);
      setEnding(null);
    }
  }

  if (loadError) {
    return (
      <Panel title="Active sessions">
        <div className="ar-stack">
          <Alert tone="error" title="Could not load sessions">
            {loadError}
          </Alert>
          <div>
            <Button onClick={() => void load()}>Try again</Button>
          </div>
        </div>
      </Panel>
    );
  }

  if (!sessions) {
    return (
      <Panel title="Active sessions">
        <Spinner label="Loading sessions" />
      </Panel>
    );
  }

  return (
    <Panel title="Active sessions">
      <div className="ar-stack">
        {notice && <Alert tone="success">{notice}</Alert>}
        {error && <Alert tone="error">{error}</Alert>}
        <SessionsTable sessions={sessions} label="Active sessions" emptyText="No active sessions." onSignOut={canManage ? setEnding : undefined} />
      </div>

      <ConfirmDialog
        open={ending !== null}
        title="Sign out this session?"
        confirmLabel="Sign out"
        tone="danger"
        loading={busy}
        onConfirm={() => void signOut()}
        onCancel={() => setEnding(null)}
      >
        {ending && `${ending.browser}${ending.ip ? ` (${ending.ip})` : ""} is signed out on its next request.`}
      </ConfirmDialog>
    </Panel>
  );
}
