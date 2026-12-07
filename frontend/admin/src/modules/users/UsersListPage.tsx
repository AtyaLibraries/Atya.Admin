import { useCallback, useEffect, useState } from "react";
import { Link, useLocation, useSearchParams } from "react-router";
import { Mail, UserPlus } from "lucide-react";
import { Can } from "../../auth/Can";
import { useCan } from "../../auth/AuthContext";
import { listRoles, type Role } from "../access/api";
import "../access/access.css";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { DataTable, type DataColumn } from "../../ui/DataTable";
import { Pagination } from "../../ui/Pagination";
import { Panel } from "../../ui/Panel";
import { SearchInput } from "../../ui/SearchInput";
import { listUsers, type SortDirection, type User, type UserListQuery, type UserPage, type UserSort } from "./api";
import { UserStatusBadge } from "./UserStatusBadge";

const SORTS: readonly UserSort[] = ["email", "displayName", "createdAt", "lastSignInAt"];
const PAGE_SIZE = 20;

const defaultDir = (sort: UserSort): SortDirection => (sort === "createdAt" ? "desc" : "asc");

function readQuery(params: URLSearchParams): UserListQuery {
  const sortParam = params.get("sort") as UserSort | null;
  const sort = sortParam && SORTS.includes(sortParam) ? sortParam : "createdAt";
  const dirParam = params.get("dir");
  const dir = dirParam === "asc" || dirParam === "desc" ? dirParam : defaultDir(sort);
  const page = Number.parseInt(params.get("page") ?? "", 10);
  const pageSize = Number.parseInt(params.get("pageSize") ?? "", 10);
  return {
    page: page >= 1 ? page : 1,
    pageSize: pageSize >= 1 ? Math.min(pageSize, 100) : PAGE_SIZE,
    sort,
    dir,
    search: params.get("search")?.trim() ?? "",
    role: params.get("role")?.trim() ?? "",
  };
}

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

const columns: DataColumn<User>[] = [
  { key: "email", header: "Email", sortable: true, render: (u) => u.email },
  { key: "displayName", header: "Display name", sortable: true, render: (u) => u.displayName },
  { key: "createdAt", header: "Created", sortable: true, render: (u) => dateFormat.format(new Date(u.createdAt)) },
  {
    key: "lastSignInAt",
    header: "Last sign-in",
    sortable: true,
    render: (u) => (u.lastSignInAt ? dateFormat.format(new Date(u.lastSignInAt)) : <span className="ar-muted">Never</span>),
  },
  { key: "status", header: "Status", render: (u) => <UserStatusBadge user={u} /> },
];

export function UsersListPage() {
  const [params, setParams] = useSearchParams();
  const notice = (useLocation().state as { notice?: string } | null)?.notice ?? null;
  const query = readQuery(params);
  const { page, pageSize, sort, dir, search, role } = query;
  const canReadRoles = useCan("access.roles.read");
  const [roleOptions, setRoleOptions] = useState<Role[]>([]);

  useEffect(() => {
    if (!canReadRoles) {
      return;
    }
    let cancelled = false;
    listRoles()
      .then((roles) => !cancelled && setRoleOptions(roles))
      .catch(() => !cancelled && setRoleOptions([]));
    return () => {
      cancelled = true;
    };
  }, [canReadRoles]);

  const [data, setData] = useState<UserPage | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [reloadToken, setReloadToken] = useState(0);

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    setError(null);
    listUsers({ page, pageSize, sort, dir, search, role })
      .then((result) => !cancelled && setData(result))
      .catch((failure: unknown) => {
        if (!cancelled) {
          setData(null);
          setError(failure instanceof Error ? failure.message : "Unknown error");
        }
      })
      .finally(() => !cancelled && setLoading(false));
    return () => {
      cancelled = true;
    };
  }, [page, pageSize, sort, dir, search, role, reloadToken]);

  const update = useCallback(
    (patch: Partial<UserListQuery>) => {
      const next = { ...readQuery(params), ...patch };
      const out = new URLSearchParams();
      if (next.page > 1) out.set("page", String(next.page));
      if (next.pageSize !== PAGE_SIZE) out.set("pageSize", String(next.pageSize));
      if (next.sort !== "createdAt" || next.dir !== defaultDir("createdAt")) {
        out.set("sort", next.sort);
        out.set("dir", next.dir);
      }
      if (next.search) out.set("search", next.search);
      if (next.role) out.set("role", next.role);
      setParams(out);
    },
    [params, setParams],
  );

  const onSortChange = (key: string) => {
    const column = key as UserSort;
    update({ sort: column, dir: column === sort ? (dir === "asc" ? "desc" : "asc") : defaultDir(column), page: 1 });
  };

  const filtered = search !== "" || role !== "";
  const roleNames = roleOptions.some((r) => r.name === role) || !role ? roleOptions.map((r) => r.name) : [role, ...roleOptions.map((r) => r.name)];

  return (
    <div className="ar-page">
      <header className="ar-header-row">
        <div className="ar-page__header">
          <p className="ar-page__overline">Access</p>
          <h1 className="ar-page__title">Users</h1>
          <p className="ar-page__lead">Accounts that can sign in to this admin.</p>
        </div>
        <Can permission="users.write">
          <div className="ar-form__actions">
            <Link to="/users/invite" className="ar-button ar-button--secondary">
              <Mail aria-hidden="true" />
              <span>Invite user</span>
            </Link>
            <Link to="/users/new" className="ar-button ar-button--primary">
              <UserPlus aria-hidden="true" />
              <span>New user</span>
            </Link>
          </div>
        </Can>
      </header>

      {notice && <Alert tone="success">{notice}</Alert>}

      <Panel>
        <DataTable
          caption="Users"
          columns={columns}
          rows={data?.items ?? []}
          rowKey={(u) => u.id}
          rowHref={(u) => `/users/${u.id}`}
          sort={{ key: sort, dir }}
          onSortChange={onSortChange}
          loading={loading}
          error={error}
          onRetry={() => setReloadToken((n) => n + 1)}
          toolbar={
            <div className="ar-filter">
              <SearchInput label="Search users" placeholder="Search by email or name" value={search} onSearch={(term) => update({ search: term, page: 1 })} />
              {canReadRoles && (
                <select className="ar-input ar-filter__select" aria-label="Filter by role" value={role} onChange={(e) => update({ role: e.target.value, page: 1 })}>
                  <option value="">All roles</option>
                  {roleNames.map((name) => (
                    <option key={name} value={name}>
                      {name}
                    </option>
                  ))}
                </select>
              )}
            </div>
          }
          empty={{
            title: filtered ? "No users match your filters" : "No users yet",
            message: filtered ? "Try a different email, name or role." : undefined,
            action: filtered ? <Button onClick={() => update({ search: "", role: "", page: 1 })}>Clear filters</Button> : undefined,
          }}
          footer={data && data.totalCount > 0 && <Pagination page={data.pageNumber} totalPages={data.totalPages} totalCount={data.totalCount} noun={data.totalCount === 1 ? "user" : "users"} onPageChange={(p) => update({ page: p })} />}
        />
      </Panel>
    </div>
  );
}
