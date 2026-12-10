import { Link } from "react-router";
import { Blocks } from "lucide-react";
import { useAuth, useCan } from "../auth/AuthContext";
import { useIsModuleInstalled, useManifest, type AdminModuleInfo } from "../manifest/ManifestContext";
import { getSignInReport, listAudit, type SignInReport } from "../modules/audit/api";
import { formatTime } from "../modules/audit/format";
import { getSecurityReport, getUserSummary } from "../modules/users/api";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";
import { EmptyState, Panel } from "../ui/Panel";
import { Table, type Column } from "../ui/Table";
import { PanelState } from "./home/PanelState";
import { SignInChart } from "./home/SignInChart";
import { usePanelData } from "./home/usePanelData";
import "./home/home.css";

const DAYS = 14;
const timeZone = () => Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";

function Card({ to, label, value, hint }: { to: string; label: string; value: number; hint?: string }) {
  return (
    <Link to={to} className="dash-card">
      <span className="dash-card__label">{label}</span>
      <span className="dash-card__value">{value}</span>
      {hint && <span className="dash-card__hint">{hint}</span>}
    </Link>
  );
}

function CardError({ label, message, onRetry }: { label: string; message: string; onRetry: () => void }) {
  return (
    <div className="dash-card">
      <Alert tone="error" title={`Could not load ${label}`}>
        {message}
      </Alert>
      <div>
        <Button onClick={onRetry}>Try again</Button>
      </div>
    </div>
  );
}

function UserCards() {
  const state = usePanelData(getUserSummary, true);
  if (state.error) return <CardError label="user numbers" message={state.error} onRetry={state.retry} />;
  if (!state.data) return <div className="dash-card"><span className="dash-card__label">Users</span><span className="ar-muted" role="status">Loading</span></div>;
  const s = state.data;
  return <Card to="/users" label="Users" value={s.total} hint={`${s.disabled} disabled · ${s.pendingInvitations} pending`} />;
}

function SecurityCards() {
  const state = usePanelData(getSecurityReport, true);
  if (state.error) return <CardError label="security numbers" message={state.error} onRetry={state.retry} />;
  if (!state.data) return <div className="dash-card"><span className="dash-card__label">Security</span><span className="ar-muted" role="status">Loading</span></div>;
  const r = state.data;
  return (
    <>
      <Card to="/security-report#admins-without-two-factor" label="Admins without two-factor" value={r.adminsWithoutTwoFactor} />
      <Card to="/security-report#unused-accounts" label="Unused accounts" value={r.unusedAccounts} hint={`Not used for ${r.unusedDays} days`} />
    </>
  );
}

function SignInCards({ report }: { report: SignInReport }) {
  const today = report.days[report.days.length - 1];
  const from = today?.date ?? "";
  return (
    <>
      <Card to={`/audit?search=auth.login&outcome=succeeded&from=${from}`} label="Sign-ins today" value={today?.signIns ?? 0} />
      <Card to={`/audit?search=auth.login&outcome=failed&from=${from}`} label="Failed sign-ins today" value={today?.failed ?? 0} />
    </>
  );
}

function RecentActivity() {
  const state = usePanelData(() => listAudit({ page: 1, pageSize: 5 }), true);
  return (
    <Panel title="Recent activity" actions={<Link to="/audit">Open audit log</Link>}>
      <PanelState state={state} label="recent activity">
        {(page) =>
          page.items.length === 0 ? (
            <p className="ar-muted">No activity yet.</p>
          ) : (
            <ul className="dash-list">
              {page.items.map((e) => (
                <li key={e.id}>
                  <span>
                    <Link to={`/audit?entry=${e.id}`}>
                      <code>{e.action}</code>
                    </Link>{" "}
                    <span className="dash-list__meta">{e.actorEmail ?? "anonymous"}</span>
                  </span>
                  <time className="dash-list__meta" dateTime={e.occurredAt}>
                    {formatTime(e.occurredAt)}
                  </time>
                </li>
              ))}
            </ul>
          )
        }
      </PanelState>
    </Panel>
  );
}

function SignInPanels({ state }: { state: ReturnType<typeof usePanelData<SignInReport>> }) {
  return (
    <div className="dash-grid2">
      <Panel title={`Sign-ins per day · last ${state.data?.days.length ?? DAYS} days`}>
        <PanelState state={state} label="sign-ins">
          {(report) => <SignInChart days={report.days} />}
        </PanelState>
      </Panel>
      <Panel title="Most failed sign-ins">
        <PanelState state={state} label="failed sign-ins">
          {(report) =>
            report.topFailed.length === 0 ? (
              <p className="ar-muted">No failed sign-ins in this period.</p>
            ) : (
              <ol className="dash-list">
                {report.topFailed.map((f) => (
                  <li key={f.email}>
                    <span>
                      <Link to={`/audit?outcome=failed&search=${encodeURIComponent(f.email)}`}>{f.email}</Link>
                      <br />
                      <span className="dash-list__meta">Last attempt {formatTime(f.lastAt)}</span>
                    </span>
                    <span className="dash-list__num">{f.count}</span>
                  </li>
                ))}
              </ol>
            )
          }
        </PanelState>
      </Panel>
    </div>
  );
}

export function HomePage() {
  const { session } = useAuth();
  const { modules, navigation } = useManifest();
  const name = session.status === "authenticated" ? session.user.displayName : "";

  const hasUsers = useIsModuleInstalled("users");
  const hasAudit = useIsModuleInstalled("audit");
  const canUsers = useCan("users.read");
  const canSecurity = useCan("users.security.read");
  const canAudit = useCan("audit.read");
  const showUsers = hasUsers && canUsers;
  const showSecurity = hasUsers && canSecurity;
  const showAudit = hasAudit && canAudit;

  const signIns = usePanelData(() => getSignInReport(DAYS, timeZone()), showAudit);

  const columns: Column<AdminModuleInfo>[] = [
    {
      key: "name",
      header: "Module",
      render: (m) => {
        const page = navigation.find((item) => item.id.startsWith(`${m.id}.`));
        return page ? <Link to={page.route}>{m.displayName}</Link> : m.displayName;
      },
    },
    { key: "id", header: "ID", render: (m) => <code>{m.id}</code> },
    { key: "version", header: "Version", render: (m) => <code>{m.version}</code>, numeric: true },
  ];

  return (
    <div className="ar-page">
      <header className="ar-page__header">
        <p className="ar-page__overline">Overview</p>
        <h1 className="ar-page__title">Home</h1>
        <p className="ar-page__lead">Welcome back, {name}.</p>
      </header>

      {(showUsers || showSecurity || showAudit) && (
        <section className="dash-cards" aria-label="Key numbers">
          {showUsers && <UserCards />}
          {showAudit &&
            (signIns.data ? (
              <SignInCards report={signIns.data} />
            ) : signIns.error ? (
              <CardError label="sign-in numbers" message={signIns.error} onRetry={signIns.retry} />
            ) : (
              <div className="dash-card"><span className="dash-card__label">Sign-ins today</span><span className="ar-muted" role="status">Loading</span></div>
            ))}
          {showSecurity && <SecurityCards />}
        </section>
      )}

      {showAudit && <SignInPanels state={signIns} />}
      {showAudit && <RecentActivity />}

      <Panel title={`Installed modules · ${modules.length}`}>
        {modules.length === 0 ? (
          <EmptyState icon={<Blocks />} title="No modules installed yet">
            Modules you add to the platform appear in the sidebar and on this page.
          </EmptyState>
        ) : (
          <Table columns={columns} rows={modules} rowKey={(m) => m.id} emptyText="No modules installed." />
        )}
      </Panel>
    </div>
  );
}
