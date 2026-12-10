import { useEffect, useRef, useState } from "react";
import { Link, useLocation } from "react-router";
import { ShieldCheck } from "lucide-react";
import { useCan } from "../../auth/AuthContext";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { Pagination } from "../../ui/Pagination";
import { EmptyState, Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { Table, type Column } from "../../ui/Table";
import {
  getSecurityReport,
  getSecuritySection,
  type SecurityPage,
  type SecurityReportCounts,
  type SecurityRoleRow,
  type SecuritySection,
  type SecurityUserRow,
} from "./api";
import "../../pages/home/home.css";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });
const when = (iso: string | null, empty: string) => (iso ? dateFormat.format(new Date(iso)) : <span className="ar-muted">{empty}</span>);

interface SectionDef {
  id: SecuritySection;
  title: string;
  /** What this list means and what to do about it. */
  explain: (counts: SecurityReportCounts) => string;
  empty: string;
  kind: "user" | "role";
  count: (c: SecurityReportCounts) => number;
}

const SECTIONS: SectionDef[] = [
  {
    id: "admins-without-two-factor",
    title: "Admins without two-factor",
    explain: () => "Admins who can sign in with a password alone. Ask them to turn on two-factor or add a passkey.",
    empty: "Every admin uses two-factor or a passkey.",
    kind: "user",
    count: (c) => c.adminsWithoutTwoFactor,
  },
  {
    id: "unused-accounts",
    title: "Unused accounts",
    explain: (c) => `Enabled accounts that have not signed in for ${c.unusedDays} days. Disable or delete the ones nobody needs.`,
    empty: "Every account has been used recently.",
    kind: "user",
    count: (c) => c.unusedAccounts,
  },
  {
    id: "locked-accounts",
    title: "Locked accounts",
    explain: () => "Accounts locked after failed sign-ins. Unlock a person who is locked out, or look into repeated failures.",
    empty: "No account is locked right now.",
    kind: "user",
    count: (c) => c.lockedAccounts,
  },
  {
    id: "unused-roles",
    title: "Unused roles",
    explain: () => "Roles without members. Delete the ones you no longer need so permissions stay easy to review.",
    empty: "Every role has at least one member.",
    kind: "role",
    count: (c) => c.unusedRoles,
  },
];

function SectionPanel({ def, counts, canUsers, canRoles, onLoaded }: { def: SectionDef; counts: SecurityReportCounts; canUsers: boolean; canRoles: boolean; onLoaded: () => void }) {
  const [page, setPage] = useState(1);
  const [data, setData] = useState<SecurityPage<SecurityUserRow | SecurityRoleRow> | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [token, setToken] = useState(0);
  const firstLoad = useRef(true);

  useEffect(() => {
    let cancelled = false;
    setError(null);
    getSecuritySection<SecurityUserRow | SecurityRoleRow>(def.id, page)
      .then((r) => {
        if (!cancelled) {
          setData(r);
          // Only a section's first load can move the layout under the anchor; paging must not re-scroll.
          if (firstLoad.current) {
            firstLoad.current = false;
            onLoaded();
          }
        }
      })
      .catch((f: unknown) => !cancelled && setError(f instanceof Error ? f.message : "Unknown error"));
    return () => {
      cancelled = true;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [def.id, page, token]);

  const userColumns: Column<SecurityUserRow>[] = [
    { key: "email", header: "Email", render: (u) => (canUsers ? <Link to={`/users/${u.id}`}>{u.email}</Link> : u.email) },
    { key: "name", header: "Display name", render: (u) => u.displayName },
    { key: "roles", header: "Roles", render: (u) => (u.roles.length ? u.roles.join(", ") : <span className="ar-muted">—</span>) },
    { key: "last", header: "Last sign-in", render: (u) => when(u.lastSignInAt, "Never") },
    ...(def.id === "locked-accounts" ? [{ key: "lock", header: "Locked until", render: (u: SecurityUserRow) => when(u.lockoutEnd, "—") }] : []),
  ];
  const roleColumns: Column<SecurityRoleRow>[] = [
    { key: "name", header: "Role", render: (r) => (canRoles ? <Link to={`/roles/${r.id}`}>{r.name}</Link> : r.name) },
    { key: "description", header: "Description", render: (r) => r.description || <span className="ar-muted">—</span> },
  ];

  let body;
  if (error) {
    body = (
      <div className="ar-stack">
        <Alert tone="error" title={`Could not load ${def.title.toLowerCase()}`}>{error}</Alert>
        <div><Button onClick={() => setToken((n) => n + 1)}>Try again</Button></div>
      </div>
    );
  } else if (!data) {
    body = <Spinner label={`Loading ${def.title.toLowerCase()}`} />;
  } else if (data.totalCount === 0) {
    body = <EmptyState icon={<ShieldCheck />} title={def.empty} />;
  } else {
    body = (
      <>
        {def.kind === "user" ? (
          <Table columns={userColumns} rows={data.items as SecurityUserRow[]} rowKey={(u) => u.id} emptyText={def.empty} />
        ) : (
          <Table columns={roleColumns} rows={data.items as SecurityRoleRow[]} rowKey={(r) => r.id} emptyText={def.empty} />
        )}
        <Pagination page={data.pageNumber} totalPages={data.totalPages} totalCount={data.totalCount} noun={def.kind === "user" ? (data.totalCount === 1 ? "account" : "accounts") : data.totalCount === 1 ? "role" : "roles"} onPageChange={setPage} />
      </>
    );
  }

  return (
    <div id={def.id} className="dash-section">
      <Panel title={`${def.title} · ${def.count(counts)}`}>
        <div className="ar-stack">
          <p className="ar-muted">{def.explain(counts)}</p>
          {body}
        </div>
      </Panel>
    </div>
  );
}

export function SecurityReportPage() {
  const canUsers = useCan("users.read");
  const canRoles = useCan("access.roles.read");
  const { hash } = useLocation();
  const [counts, setCounts] = useState<SecurityReportCounts | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [token, setToken] = useState(0);
  const [loadedCount, setLoadedCount] = useState(0);

  useEffect(() => {
    let cancelled = false;
    setError(null);
    getSecurityReport()
      .then((r) => !cancelled && setCounts(r))
      .catch((f: unknown) => !cancelled && setError(f instanceof Error ? f.message : "Unknown error"));
    return () => {
      cancelled = true;
    };
  }, [token]);

  // Content above the target changes height while sections load, so scroll again after each section's first load,
  // until the user scrolls or interacts. A new hash always scrolls.
  const interacted = useRef(false);
  const lastHash = useRef<string | null>(null);
  useEffect(() => {
    const mark = () => {
      interacted.current = true;
    };
    const events = ["wheel", "touchstart", "keydown", "pointerdown"] as const;
    events.forEach((e) => window.addEventListener(e, mark, { passive: true }));
    return () => events.forEach((e) => window.removeEventListener(e, mark));
  }, []);
  useEffect(() => {
    if (lastHash.current !== hash) {
      lastHash.current = hash;
      interacted.current = false;
    }
    if (interacted.current) return;
    const id = decodeURIComponent(hash.replace(/^#/, ""));
    if (id) document.getElementById(id)?.scrollIntoView({ block: "start" });
  }, [hash, counts, loadedCount]);

  return (
    <div className="ar-page">
      <header className="ar-page__header">
        <p className="ar-page__overline">Access</p>
        <h1 className="ar-page__title">Security report</h1>
        <p className="ar-page__lead">Accounts and roles that need attention.</p>
      </header>
      {error && (
        <div className="ar-stack">
          <Alert tone="error" title="Could not load the security report">{error}</Alert>
          <div><Button onClick={() => setToken((n) => n + 1)}>Try again</Button></div>
        </div>
      )}
      {!counts && !error && <Spinner label="Loading security report" />}
      {counts &&
        SECTIONS.map((def) => (
          <SectionPanel key={def.id} def={def} counts={counts} canUsers={canUsers} canRoles={canRoles} onLoaded={() => setLoadedCount((n) => n + 1)} />
        ))}
    </div>
  );
}
