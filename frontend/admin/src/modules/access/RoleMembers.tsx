import { useEffect, useState } from "react";
import { Link } from "react-router";
import { useCan } from "../../auth/AuthContext";
import { Alert } from "../../ui/Alert";
import { Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { listUsers, type UserPage } from "../users/api";

const PAGE_SIZE = 10;

/** First users holding a role. Needs `users.read` for the list; without it only the count is shown. */
export function RoleMembers({ roleName, userCount }: { roleName: string; userCount: number }) {
  const canReadUsers = useCan("users.read");
  const [page, setPage] = useState<UserPage | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!canReadUsers) {
      return;
    }
    let cancelled = false;
    setPage(null);
    setError(null);
    listUsers({ page: 1, pageSize: PAGE_SIZE, sort: "email", dir: "asc", search: "", role: roleName })
      .then((result) => !cancelled && setPage(result))
      .catch((failure: unknown) => !cancelled && setError(failure instanceof Error ? failure.message : "Unknown error"));
    return () => {
      cancelled = true;
    };
  }, [canReadUsers, roleName, userCount]);

  const count = `${userCount} ${userCount === 1 ? "user holds" : "users hold"} this role.`;
  let body;
  if (!canReadUsers) {
    body = <p>{count}</p>;
  } else if (error) {
    body = (
      <Alert tone="error" title="Could not load members">
        {error}
      </Alert>
    );
  } else if (!page) {
    body = <Spinner label="Loading members" />;
  } else if (page.items.length === 0) {
    body = <p className="ar-muted">No users hold this role.</p>;
  } else {
    body = (
      <div className="ar-stack">
        <p>{count}</p>
        <ul className="ar-matrix__list">
          {page.items.map((u) => (
            <li key={u.id}>
              <Link to={`/users/${u.id}`}>{u.displayName}</Link> <span className="ar-muted">{u.email}</span>
            </li>
          ))}
        </ul>
        <p>
          <Link to={`/users?role=${encodeURIComponent(roleName)}`}>View all in Users</Link>
        </p>
      </div>
    );
  }

  return <Panel title="Members">{body}</Panel>;
}
