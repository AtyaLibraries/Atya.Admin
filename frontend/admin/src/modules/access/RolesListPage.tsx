import { useCallback, useEffect, useState } from "react";
import { Link, useLocation } from "react-router";
import { Plus } from "lucide-react";
import { Can } from "../../auth/Can";
import { Alert } from "../../ui/Alert";
import { Badge } from "../../ui/Badge";
import { DataTable, type DataColumn } from "../../ui/DataTable";
import { Panel } from "../../ui/Panel";
import { listRoles, type Role } from "./api";

const columns: DataColumn<Role>[] = [
  {
    key: "name",
    header: "Name",
    render: (r) => (
      <>
        {r.name} {r.isBuiltIn && <Badge tone="info">Built-in</Badge>}{" "}
        {r.userCount === 0 && !r.isBuiltIn && <Badge tone="neutral">Unused</Badge>}
        {r.description && <span className="ar-muted ar-matrix__id"> {r.description}</span>}
      </>
    ),
  },
  { key: "permissions", header: "Permissions", numeric: true, render: (r) => r.permissions.length },
  { key: "users", header: "Users", numeric: true, render: (r) => r.userCount },
];

export function RolesListPage() {
  const location = useLocation();
  const [roles, setRoles] = useState<Role[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const notice = (location.state as { notice?: string } | null)?.notice ?? null;

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setRoles(await listRoles());
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : "Unknown error");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  return (
    <div className="ar-page">
      <header className="ar-header-row">
        <div className="ar-page__header">
          <p className="ar-page__overline">Access</p>
          <h1 className="ar-page__title">Roles</h1>
          <p className="ar-page__lead">Permissions come only through roles.</p>
        </div>
        <Can permission="access.roles.write">
          <Link to="/roles/new" className="ar-button ar-button--primary">
            <Plus aria-hidden="true" />
            <span>New role</span>
          </Link>
        </Can>
      </header>

      {notice && <Alert tone="success">{notice}</Alert>}

      <Panel>
        <DataTable
          caption="Roles"
          columns={columns}
          rows={roles}
          rowKey={(r) => r.id}
          rowHref={(r) => `/roles/${r.id}`}
          loading={loading}
          error={error}
          onRetry={() => void load()}
          empty={{ title: "No roles yet" }}
        />
      </Panel>
    </div>
  );
}
