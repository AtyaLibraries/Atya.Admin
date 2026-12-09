import { useCallback, useEffect, useState, type FormEvent } from "react";
import { Link, useLocation, useNavigate, useParams } from "react-router";
import { ArrowLeft, Ban, CircleCheck, LockOpen, LogOut, Mail, Trash2, UserX } from "lucide-react";
import { Can } from "../../auth/Can";
import { useAuth, useCan } from "../../auth/AuthContext";
import { ApiError } from "../../api/client";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { TextField } from "../../ui/Field";
import { EmptyState, Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { toFormErrors, type FormErrors } from "../../ui/formErrors";
import { deleteUser, disableUser, enableUser, getUser, resendInvitation, resetUserPassword, revokeInvitation, revokeUserSessions, sendUserVerification, unlockUser, updateUser, type User } from "./api";
import { EffectivePermissionsSection } from "../access/EffectivePermissionsSection";
import { UserRolesSection } from "../access/UserRolesSection";
import { UserActivitySection } from "../audit/UserActivitySection";
import { UserAccountSection } from "./UserAccountSection";
import { UserPasskeysSection } from "./UserPasskeysSection";
import { UserSessionsSection } from "./UserSessionsSection";
import { UserProfileSection } from "./UserProfileSection";
import { UserClaimsSection } from "./UserClaimsSection";
import { UserStatusBadge } from "./UserStatusBadge";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "long", timeStyle: "short" });

export function UserDetailsPage() {
  const { id = "" } = useParams();
  const location = useLocation();
  const canWrite = useCan("users.write");
  const canAdvanced = useCan("users.advanced");
  const canReadRoles = useCan("access.roles.read");
  const canDelete = useCan("users.delete");
  const canAudit = useCan("audit.read");
  const navigate = useNavigate();
  const { session, logout, reload: reloadSession } = useAuth();
  const currentUserId = session.status === "authenticated" ? session.user.id : null;

  const [user, setUser] = useState<User | null>(null);
  const [loadError, setLoadError] = useState<{ status: number; message: string } | null>(null);
  const [notice, setNotice] = useState<string | null>((location.state as { notice?: string } | null)?.notice ?? null);

  const [email, setEmail] = useState("");
  const [displayName, setDisplayName] = useState("");
  const [editErrors, setEditErrors] = useState<FormErrors>({ fields: {} });
  const [saving, setSaving] = useState(false);

  const [statusError, setStatusError] = useState<string | null>(null);
  const [confirmDisable, setConfirmDisable] = useState(false);
  const [statusBusy, setStatusBusy] = useState(false);

  const [confirmRevoke, setConfirmRevoke] = useState(false);
  const [revoking, setRevoking] = useState(false);
  const [unlocking, setUnlocking] = useState(false);

  const [newPassword, setNewPassword] = useState("");
  const [resetErrors, setResetErrors] = useState<FormErrors>({ fields: {} });
  const [resetting, setResetting] = useState(false);

  const [mailBusy, setMailBusy] = useState(false);
  const [confirmRevokeInvite, setConfirmRevokeInvite] = useState(false);

  const [rolesVersion, setRolesVersion] = useState(0);

  const [confirmDelete, setConfirmDelete] = useState(false);
  const [deleteEmail, setDeleteEmail] = useState("");
  const [deleting, setDeleting] = useState(false);
  const [deleteError, setDeleteError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      const loaded = await getUser(id);
      setUser(loaded);
      setEmail(loaded.email);
      setDisplayName(loaded.displayName);
      setLoadError(null);
    } catch (failure) {
      const status = failure instanceof ApiError ? failure.status : 0;
      setLoadError({ status, message: failure instanceof Error ? failure.message : "Unknown error" });
    }
  }, [id]);

  useEffect(() => {
    setUser(null);
    setLoadError(null);
    void load();
  }, [load]);

  async function save(event: FormEvent) {
    event.preventDefault();
    setSaving(true);
    setEditErrors({ fields: {} });
    setNotice(null);
    try {
      await updateUser(id, { email: email.trim(), displayName: displayName.trim() });
      await load();
      setNotice("Changes saved.");
    } catch (failure) {
      setEditErrors(toFormErrors(failure, ["email", "displayName"]));
    } finally {
      setSaving(false);
    }
  }

  async function changeStatus(disable: boolean) {
    setStatusBusy(true);
    setStatusError(null);
    setNotice(null);
    try {
      await (disable ? disableUser(id) : enableUser(id));
      await load();
      setNotice(disable ? "User disabled. Their sessions end shortly." : "User enabled.");
    } catch (failure) {
      setStatusError(toFormErrors(failure).general ?? "Something went wrong.");
    } finally {
      setStatusBusy(false);
      setConfirmDisable(false);
    }
  }

  async function unlock() {
    setUnlocking(true);
    setStatusError(null);
    setNotice(null);
    try {
      await unlockUser(id);
      await load();
      setNotice("User unlocked.");
    } catch (failure) {
      setStatusError(toFormErrors(failure).general ?? "Something went wrong.");
    } finally {
      setUnlocking(false);
    }
  }

  async function revoke() {
    setRevoking(true);
    setStatusError(null);
    setNotice(null);
    try {
      await revokeUserSessions(id);
      if (currentUserId !== null && currentUserId.toLowerCase() === id.toLowerCase()) {
        // Your own session just ended: leave the admin and go to the login page.
        try {
          await logout();
        } catch {
          reloadSession();
        }
        navigate("/login", { replace: true });
        return;
      }
      setNotice("Signed out everywhere. The user's sessions end shortly.");
    } catch (failure) {
      setStatusError(toFormErrors(failure).general ?? "Something went wrong.");
    } finally {
      setRevoking(false);
      setConfirmRevoke(false);
    }
  }

  async function runMail(action: () => Promise<void>, success: string) {
    setMailBusy(true);
    setStatusError(null);
    setNotice(null);
    try {
      await action();
      setNotice(success);
    } catch (failure) {
      setStatusError(toFormErrors(failure).general ?? "Something went wrong.");
    } finally {
      setMailBusy(false);
    }
  }

  async function revokeInvite() {
    setMailBusy(true);
    setStatusError(null);
    try {
      await revokeInvitation(id);
      navigate("/users", { replace: true, state: { notice: `Invitation for ${user?.email ?? ""} revoked.` } });
    } catch (failure) {
      setStatusError(toFormErrors(failure).general ?? "Something went wrong.");
      setConfirmRevokeInvite(false);
      setMailBusy(false);
    }
  }

  async function remove() {
    setDeleting(true);
    setDeleteError(null);
    try {
      await deleteUser(id);
      navigate("/users", { replace: true, state: { notice: `User ${user?.email ?? ""} deleted.` } });
    } catch (failure) {
      setDeleteError(toFormErrors(failure).general ?? "Something went wrong.");
      setConfirmDelete(false);
    } finally {
      setDeleting(false);
    }
  }

  async function reset(event: FormEvent) {
    event.preventDefault();
    setResetting(true);
    setResetErrors({ fields: {} });
    setNotice(null);
    try {
      await resetUserPassword(id, newPassword);
      setNewPassword("");
      await load();
      setNotice("Password reset. The user must sign in with the new password.");
    } catch (failure) {
      setResetErrors(toFormErrors(failure, ["newPassword"]));
    } finally {
      setResetting(false);
    }
  }

  if (loadError) {
    return (
      <div className="ar-page">
        <Panel>
          {loadError.status === 404 ? (
            <EmptyState icon={<UserX />} title="User not found" action={<Link to="/users">Back to users</Link>}>
              This user does not exist or was removed.
            </EmptyState>
          ) : (
            <div className="ar-stack">
              <Alert tone="error" title="Could not load the user">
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

  if (!user) {
    return <Spinner label="Loading user" />;
  }

  return (
    <div className="ar-page">
      <header className="ar-header-row">
        <div className="ar-page__header">
          <p className="ar-page__overline">Access</p>
          <h1 className="ar-page__title">{user.displayName}</h1>
          <p>
            <Link to="/users" className="ar-backlink">
              <ArrowLeft aria-hidden="true" /> Back to users
            </Link>
          </p>
        </div>
        <Can permission="users.write">
          {user.isDisabled ? (
            <Button icon={<CircleCheck />} loading={statusBusy} onClick={() => void changeStatus(false)}>
              Enable user
            </Button>
          ) : (
            <Button variant="danger" icon={<Ban />} onClick={() => setConfirmDisable(true)}>
              Disable user
            </Button>
          )}
        </Can>
      </header>

      {notice && (
        <Alert tone="success">{notice}</Alert>
      )}
      {statusError && (
        <Alert tone="error" title="Could not change the account status">
          {statusError}
        </Alert>
      )}

      <Panel title="Details">
        {canWrite ? (
          <form className="ar-form ar-narrow" onSubmit={save} noValidate>
            {editErrors.general && <Alert tone="error" title="Could not save changes">{editErrors.general}</Alert>}
            <TextField label="Email" type="email" autoComplete="off" required value={email} onChange={(e) => setEmail(e.target.value)} error={editErrors.fields.email} />
            <TextField label="Display name" autoComplete="off" required value={displayName} onChange={(e) => setDisplayName(e.target.value)} error={editErrors.fields.displayName} />
            <div className="ar-form__actions">
              <Button type="submit" variant="primary" loading={saving}>
                Save changes
              </Button>
            </div>
          </form>
        ) : (
          <dl className="ar-facts">
            <div>
              <dt>Email</dt>
              <dd>{user.email}</dd>
            </div>
            <div>
              <dt>Display name</dt>
              <dd>{user.displayName}</dd>
            </div>
          </dl>
        )}
      </Panel>

      <Panel title="Account">
        <dl className="ar-facts">
          <div>
            <dt>Status</dt>
            <dd>
              <UserStatusBadge user={user} />
            </dd>
          </div>
          <div>
            <dt>Created</dt>
            <dd>{dateFormat.format(new Date(user.createdAt))}</dd>
          </div>
          {user.isInvited && user.invitedAt && (
            <div>
              <dt>Invited since</dt>
              <dd>{dateFormat.format(new Date(user.invitedAt))}</dd>
            </div>
          )}
          <div>
            <dt>Last sign-in</dt>
            <dd>{user.lastSignInAt ? dateFormat.format(new Date(user.lastSignInAt)) : <span className="ar-muted">Never</span>}</dd>
          </div>
          <div>
            <dt>Roles</dt>
            <dd>{user.roles.length ? user.roles.join(", ") : <span className="ar-muted">None</span>}</dd>
          </div>
        </dl>
      </Panel>

      <UserProfileSection userId={id} />

      {canReadRoles && (
        <>
          <UserRolesSection
            userId={id}
            onSaved={async () => {
              setRolesVersion((n) => n + 1);
              await load();
            }}
          />
          <EffectivePermissionsSection userId={id} refreshKey={rolesVersion} />
        </>
      )}

      <Can permission="users.write">
        {user.isInvited ? (
          <Panel title="Invitation">
            <div className="ar-form ar-narrow">
              <p>This person has not accepted the invitation yet, so they have no password. Resending sends a new link and invalidates the earlier ones.</p>
              <div className="ar-form__actions">
                <Button icon={<Mail />} loading={mailBusy} onClick={() => void runMail(() => resendInvitation(id), "Invitation sent again.")}>
                  Resend invitation
                </Button>
                <Button variant="danger" icon={<Trash2 />} onClick={() => setConfirmRevokeInvite(true)}>
                  Revoke invitation
                </Button>
              </div>
            </div>
          </Panel>
        ) : (
          user.emailConfirmed !== true && (
            <Panel title="Email verification">
              <div className="ar-form ar-narrow">
                <p>Send {user.email} a link to confirm this address.</p>
                <div className="ar-form__actions">
                  <Button icon={<Mail />} loading={mailBusy} onClick={() => void runMail(() => sendUserVerification(id), "Verification email sent.")}>
                    Send verification email
                  </Button>
                </div>
              </div>
            </Panel>
          )
        )}

        <Panel title="Sessions">
          <div className="ar-form ar-narrow">
            <p>Ends every session this user has open, on all devices. They can sign in again.</p>
            <div className="ar-form__actions">
              <Button icon={<LogOut />} onClick={() => setConfirmRevoke(true)}>
                Sign out everywhere
              </Button>
              {user.isLockedOut && (
                <Button icon={<LockOpen />} loading={unlocking} onClick={() => void unlock()}>
                  Unlock
                </Button>
              )}
            </div>
          </div>
        </Panel>

        <Panel title="Reset password">
          <form className="ar-form ar-narrow" onSubmit={reset} noValidate>
            {resetErrors.general && <Alert tone="error" title="Could not reset the password">{resetErrors.general}</Alert>}
            <TextField
              label="New password"
              type="password"
              autoComplete="new-password"
              required
              value={newPassword}
              onChange={(e) => setNewPassword(e.target.value)}
              error={resetErrors.fields.newPassword}
              helper="At least 12 characters, with at least 4 different characters. Ends the user's current sessions."
            />
            <div className="ar-form__actions">
              <Button type="submit" loading={resetting}>
                Reset password
              </Button>
            </div>
          </form>
        </Panel>
      </Can>

      {canAdvanced && (
        <>
          <UserAccountSection userId={id} onSaved={load} />
          <UserSessionsSection userId={id} />
          <UserPasskeysSection userId={id} />
          <UserClaimsSection userId={id} />
        </>
      )}

      {canAudit && <UserActivitySection userId={id} />}

      {canDelete && (
        <Panel title="Danger zone">
          <div className="ar-form ar-narrow">
            {deleteError && (
              <Alert tone="error" title="Could not delete the user">
                {deleteError}
              </Alert>
            )}
            <p>Permanently deletes this user with their claims, roles, logins and tokens. This cannot be undone. To keep the account but block sign-in, disable it instead.</p>
            <div className="ar-form__actions">
              <Button variant="danger" icon={<Trash2 />} onClick={() => { setDeleteError(null); setDeleteEmail(""); setConfirmDelete(true); }}>
                Delete user
              </Button>
            </div>
          </div>
        </Panel>
      )}

      <ConfirmDialog
        open={confirmDelete}
        title="Delete this user?"
        confirmLabel="Delete user"
        tone="danger"
        loading={deleting}
        confirmDisabled={deleteEmail !== user.email}
        onConfirm={() => void remove()}
        onCancel={() => setConfirmDelete(false)}
      >
        <form className="ar-form" onSubmit={(e) => { e.preventDefault(); if (deleteEmail === user.email && !deleting) void remove(); }} noValidate>
          <p>
            {user.displayName} will be deleted permanently. This cannot be undone. Type <strong>{user.email}</strong> to confirm.
          </p>
          <TextField label="User email" autoComplete="off" value={deleteEmail} onChange={(e) => setDeleteEmail(e.target.value)} />
        </form>
      </ConfirmDialog>

      <ConfirmDialog
        open={confirmRevoke}
        title="Sign out everywhere?"
        confirmLabel="Sign out everywhere"
        tone="danger"
        loading={revoking}
        onConfirm={() => void revoke()}
        onCancel={() => setConfirmRevoke(false)}
      >
        {currentUserId !== null && currentUserId.toLowerCase() === id.toLowerCase()
          ? "This is your own account: all your sessions, including this one, end and you return to the login page."
          : `${user.displayName} (${user.email}) will be signed out on every device within a minute.`}
      </ConfirmDialog>

      <ConfirmDialog
        open={confirmRevokeInvite}
        title="Revoke this invitation?"
        confirmLabel="Revoke invitation"
        tone="danger"
        loading={mailBusy}
        onConfirm={() => void revokeInvite()}
        onCancel={() => setConfirmRevokeInvite(false)}
      >
        The invitation link stops working and {user.email} is removed, because they never accepted it. You can invite them again later.
      </ConfirmDialog>

      <ConfirmDialog
        open={confirmDisable}
        title="Disable this user?"
        confirmLabel="Disable user"
        tone="danger"
        loading={statusBusy}
        onConfirm={() => void changeStatus(true)}
        onCancel={() => setConfirmDisable(false)}
      >
        {user.displayName} ({user.email}) will no longer be able to sign in, and their current sessions end. You can enable the account again later.
      </ConfirmDialog>
    </div>
  );
}
