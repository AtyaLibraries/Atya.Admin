import { useEffect, useState } from "react";
import { Link } from "react-router";
import { Panel } from "../../ui/Panel";
import { DataTable, type DataColumn } from "../../ui/DataTable";
import { listAudit, type AuditEntry } from "./api";
import { OutcomeBadge, formatTime } from "./format";
import "./audit.css";

const columns: DataColumn<AuditEntry>[] = [
  { key: "time", header: "Time", render: (e) => <time dateTime={e.occurredAt} title={e.occurredAt}>{formatTime(e.occurredAt)}</time> },
  { key: "actor", header: "Actor", render: (e) => e.actorEmail ?? <span className="ar-muted">—</span> },
  { key: "action", header: "Action", render: (e) => <code className="audit-mono">{e.action}</code> },
  { key: "outcome", header: "Outcome", render: (e) => <OutcomeBadge entry={e} /> },
];

/** Last 10 audit entries whose target is the given object, with a link to the full log. Callers gate on `audit.read`. */
export function AuditTargetSection({ title, targetType, targetId }: { title: string; targetType: string; targetId: string }) {
  const [items, setItems] = useState<AuditEntry[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [reload, setReload] = useState(0);

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    setError(null);
    listAudit({ page: 1, pageSize: 10, targetType, targetId })
      .then((r) => !cancelled && setItems(r.items))
      .catch((failure: unknown) => !cancelled && setError(failure instanceof Error ? failure.message : "Unknown error"))
      .finally(() => !cancelled && setLoading(false));
    return () => {
      cancelled = true;
    };
  }, [targetType, targetId, reload]);

  const filters = new URLSearchParams({ targetType, targetId });
  const viewAll = `/audit?${filters}`;

  return (
    <Panel title={title}>
      <DataTable
        caption={title}
        columns={columns}
        rows={items ?? []}
        rowKey={(e) => String(e.id)}
        rowHref={(e) => `/audit?${new URLSearchParams({ targetType, targetId, entry: String(e.id) })}`}
        loading={loading}
        error={error}
        onRetry={() => setReload((n) => n + 1)}
        empty={{ title: "No activity recorded yet" }}
        footer={
          <Link to={viewAll}>View all in Audit log</Link>
        }
      />
    </Panel>
  );
}
