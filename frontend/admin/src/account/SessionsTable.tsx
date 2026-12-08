import { Button } from "../ui/Button";
import { Badge } from "../ui/Badge";
import "./account.css";

/** A signed-in session as the API returns it (`GET /account/sessions`, `GET /users/{id}/sessions`). */
export interface SessionInfo {
  id: string;
  /** ISO 8601 */
  createdAt: string;
  /** ISO 8601 */
  lastSeenAt: string;
  /** ISO 8601 */
  expiresAt: string;
  ip: string | null;
  browser: string;
  userAgent: string | null;
  signInMethod: "password" | "two-factor" | "recovery-code" | "passkey" | string;
  rememberMe: boolean;
  isCurrent: boolean;
}

const methodLabels: Record<string, string> = {
  password: "Password",
  "two-factor": "Password and two-factor code",
  "recovery-code": "Recovery code",
  passkey: "Passkey",
};

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });
const relativeFormat = new Intl.RelativeTimeFormat(undefined, { numeric: "auto" });

/** "3 minutes ago", "just now". */
export function relativeTime(iso: string, now: number = Date.now()): string {
  const seconds = Math.round((new Date(iso).getTime() - now) / 1000);
  if (Math.abs(seconds) < 60) {
    return "just now";
  }
  const steps: [Intl.RelativeTimeFormatUnit, number][] = [
    ["minute", 60],
    ["hour", 3600],
    ["day", 86400],
    ["month", 2592000],
    ["year", 31536000],
  ];
  let [unit, size] = steps[0]!;
  for (const [candidate, candidateSize] of steps) {
    if (Math.abs(seconds) >= candidateSize) {
      [unit, size] = [candidate, candidateSize];
    }
  }
  return relativeFormat.format(Math.round(seconds / size), unit);
}

/**
 * Active sessions: a table on wide screens, stacked rows on narrow ones (labels come from `data-label`).
 * `onSignOut` is omitted when the viewer cannot end sessions; the current session never has the action.
 */
export function SessionsTable({ sessions, label, emptyText, onSignOut }: { sessions: SessionInfo[]; label: string; emptyText: string; onSignOut?: (session: SessionInfo) => void }) {
  if (sessions.length === 0) {
    return <p className="ar-muted">{emptyText}</p>;
  }

  return (
    <div className="ar-table-wrap">
      <table className="ar-table ar-sessions" aria-label={label}>
        <thead>
          <tr>
            <th scope="col">Browser</th>
            <th scope="col">IP address</th>
            <th scope="col">Sign-in method</th>
            <th scope="col">Signed in</th>
            <th scope="col">Last active</th>
            {onSignOut && <th scope="col">Actions</th>}
          </tr>
        </thead>
        <tbody>
          {sessions.map((session) => (
            <tr key={session.id}>
              <td data-label="Browser">
                <span className="ar-session-browser">
                  {session.browser}
                  {session.isCurrent && <Badge tone="info">This device</Badge>}
                  {session.rememberMe && <span className="ar-muted">Stays signed in</span>}
                </span>
              </td>
              <td data-label="IP address">{session.ip ?? "Unknown"}</td>
              <td data-label="Sign-in method">{methodLabels[session.signInMethod] ?? session.signInMethod}</td>
              <td data-label="Signed in">{dateFormat.format(new Date(session.createdAt))}</td>
              <td data-label="Last active">{relativeTime(session.lastSeenAt)}</td>
              {onSignOut && (
                <td data-label="Actions">
                  {!session.isCurrent && (
                    <Button aria-label={`Sign out ${session.browser}, ${session.ip ?? "unknown IP"}`} onClick={() => onSignOut(session)}>
                      Sign out
                    </Button>
                  )}
                </td>
              )}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
