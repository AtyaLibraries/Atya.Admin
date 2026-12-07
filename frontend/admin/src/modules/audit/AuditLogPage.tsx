import { useCallback, useEffect, useMemo, useState } from "react";
import { useSearchParams } from "react-router";
import { Button } from "../../ui/Button";
import { DataTable, type DataColumn } from "../../ui/DataTable";
import { Pagination } from "../../ui/Pagination";
import { Panel } from "../../ui/Panel";
import { SearchInput } from "../../ui/SearchInput";
import { listAudit, listAuditActions, type AuditEntry, type AuditOutcome, type AuditPage } from "./api";
import { AuditEntryDialog } from "./AuditEntryDialog";
import { OutcomeBadge, formatTime, targetText } from "./format";
import "../access/access.css";
import "./audit.css";

const PAGE_SIZE = 50;
const KEYS = ["search", "action", "outcome", "from", "to", "actorId", "targetType", "targetId"] as const;
type Key = (typeof KEYS)[number];
type Filters = Record<Key, string>;

const DATE = /^\d{4}-\d{2}-\d{2}$/;

function readFilters(params: URLSearchParams): Filters {
  const f = {} as Filters;
  for (const key of KEYS) f[key] = params.get(key)?.trim() ?? "";
  if (f.outcome !== "succeeded" && f.outcome !== "failed") f.outcome = "";
  if (!DATE.test(f.from)) f.from = "";
  if (!DATE.test(f.to)) f.to = "";
  return f;
}

/** `from` = start of the local day, `to` = end of the local day, both sent as ISO instants. */
const startOfDay = (d: string) => new Date(`${d}T00:00:00`).toISOString();
const endOfDay = (d: string) => new Date(`${d}T23:59:59.999`).toISOString();

export const columns: DataColumn<AuditEntry>[] = [
  { key: "time", header: "Time", render: (e) => <time dateTime={e.occurredAt} title={e.occurredAt}>{formatTime(e.occurredAt)}</time> },
  { key: "actor", header: "Actor", render: (e) => e.actorEmail ?? <span className="ar-muted">—</span> },
  { key: "action", header: "Action", render: (e) => <code className="audit-mono">{e.action}</code> },
  { key: "target", header: "Target", render: (e) => targetText(e) ?? <span className="ar-muted">—</span> },
  { key: "outcome", header: "Outcome", render: (e) => <OutcomeBadge entry={e} /> },
  { key: "ip", header: "IP", render: (e) => (e.ip ? <span className="audit-mono">{e.ip}</span> : <span className="ar-muted">—</span>) },
];

export function AuditLogPage() {
  const [params, setParams] = useSearchParams();
  const filters = readFilters(params);
  const { search, action, outcome, from, to, actorId, targetType, targetId } = filters;
  const page = Math.max(1, Number.parseInt(params.get("page") ?? "", 10) || 1);
  const entryParam = Number.parseInt(params.get("entry") ?? "", 10);
  const entryId = Number.isFinite(entryParam) && entryParam > 0 ? entryParam : null;

  const [actions, setActions] = useState<string[]>([]);
  useEffect(() => {
    let cancelled = false;
    listAuditActions()
      .then((a) => !cancelled && setActions(a))
      .catch(() => !cancelled && setActions([]));
    return () => {
      cancelled = true;
    };
  }, []);

  const [data, setData] = useState<AuditPage | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [reloadToken, setReloadToken] = useState(0);

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    setError(null);
    listAudit({
      page,
      pageSize: PAGE_SIZE,
      search,
      action,
      outcome: outcome as AuditOutcome | "",
      actorId,
      targetType,
      targetId,
      from: from ? startOfDay(from) : undefined,
      to: to ? endOfDay(to) : undefined,
    })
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
  }, [page, search, action, outcome, from, to, actorId, targetType, targetId, reloadToken]);

  const update = useCallback(
    (patch: Partial<Filters> & { page?: number; entry?: number | null }) => {
      const next = { ...readFilters(params), ...patch };
      const out = new URLSearchParams();
      for (const key of KEYS) if (next[key]) out.set(key, next[key]);
      const nextPage = patch.page ?? page;
      if (nextPage > 1) out.set("page", String(nextPage));
      const nextEntry = patch.entry === undefined ? entryId : patch.entry;
      if (nextEntry) out.set("entry", String(nextEntry));
      setParams(out);
    },
    [params, page, entryId, setParams],
  );

  const actionOptions = useMemo(() => (action && !actions.includes(action) ? [action, ...actions] : actions), [actions, action]);
  const scoped = targetType !== "" || actorId !== "";
  const filtered = search !== "" || action !== "" || outcome !== "" || from !== "" || to !== "" || scoped;

  const rowHref = (e: AuditEntry) => {
    const out = new URLSearchParams(params);
    out.set("entry", String(e.id));
    return `?${out}`;
  };

  return (
    <div className="ar-page">
      <header className="ar-page__header">
        <p className="ar-page__overline">Platform</p>
        <h1 className="ar-page__title">Audit log</h1>
        <p className="ar-page__lead">Who did what, to whom, when and with what result. Entries cannot be edited or deleted.</p>
      </header>

      <Panel>
        <DataTable
          caption="Audit log"
          columns={columns}
          rows={data?.items ?? []}
          rowKey={(e) => String(e.id)}
          rowHref={rowHref}
          loading={loading}
          error={error}
          onRetry={() => setReloadToken((n) => n + 1)}
          toolbar={
            <div className="ar-stack">
              <div className="ar-filter">
                <SearchInput label="Search audit log" placeholder="Actor, target or action" value={search} onSearch={(term) => update({ search: term, page: 1 })} />
                <select className="ar-input ar-filter__select" aria-label="Filter by action" value={action} onChange={(e) => update({ action: e.target.value, page: 1 })}>
                  <option value="">All actions</option>
                  {actionOptions.map((a) => (
                    <option key={a} value={a}>
                      {a}
                    </option>
                  ))}
                </select>
                <select className="ar-input ar-filter__select" aria-label="Filter by outcome" value={outcome} onChange={(e) => update({ outcome: e.target.value, page: 1 })}>
                  <option value="">Any outcome</option>
                  <option value="succeeded">Succeeded</option>
                  <option value="failed">Failed</option>
                </select>
                <div className="audit-dates">
                  <div className="ar-field">
                    <label className="ar-field__label" htmlFor="audit-from">
                      From
                    </label>
                    <input id="audit-from" type="date" className="ar-input" value={from} max={to || undefined} onChange={(e) => update({ from: e.target.value, page: 1 })} />
                  </div>
                  <div className="ar-field">
                    <label className="ar-field__label" htmlFor="audit-to">
                      To
                    </label>
                    <input id="audit-to" type="date" className="ar-input" value={to} min={from || undefined} onChange={(e) => update({ to: e.target.value, page: 1 })} />
                  </div>
                </div>
              </div>
              {scoped && (
                <p className="ar-muted">
                  Showing entries for {targetType ? `${targetType} ${targetId}` : `actor ${actorId}`}.{" "}
                  <Button onClick={() => update({ targetType: "", targetId: "", actorId: "", page: 1 })}>Show all entries</Button>
                </p>
              )}
            </div>
          }
          empty={{
            title: filtered ? "No entries match your filters" : "No audit entries yet",
            message: filtered ? "Try different filters or a wider date range." : "Admin actions will appear here as they happen.",
            action: filtered ? (
              <Button onClick={() => setParams(new URLSearchParams())}>Clear filters</Button>
            ) : undefined,
          }}
          footer={
            data && data.totalCount > 0 ? (
              <Pagination page={data.pageNumber} totalPages={data.totalPages} totalCount={data.totalCount} noun={data.totalCount === 1 ? "entry" : "entries"} onPageChange={(p) => update({ page: p })} />
            ) : undefined
          }
        />
      </Panel>

      {entryId !== null && <AuditEntryDialog entryId={entryId} initial={data?.items.find((e) => e.id === entryId)} onClose={() => update({ entry: null })} />}
    </div>
  );
}
