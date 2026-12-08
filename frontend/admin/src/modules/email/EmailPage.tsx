import { useCallback, useEffect, useState, type FormEvent } from "react";
import { Link, useSearchParams } from "react-router";
import { Send } from "lucide-react";
import { Can } from "../../auth/Can";
import { Alert } from "../../ui/Alert";
import { Badge, type BadgeTone } from "../../ui/Badge";
import { Button } from "../../ui/Button";
import { DataTable, type DataColumn } from "../../ui/DataTable";
import { TextField } from "../../ui/Field";
import { Pagination } from "../../ui/Pagination";
import { Panel } from "../../ui/Panel";
import { SearchInput } from "../../ui/SearchInput";
import { Spinner } from "../../ui/Spinner";
import { Table, type Column } from "../../ui/Table";
import { toFormErrors, type FormErrors } from "../../ui/formErrors";
import { getEmailStatus, listDeliveries, listTemplates, sendTestEmail, type Delivery, type DeliveryPage, type DeliveryStatus, type EmailStatus, type EmailTemplate } from "./api";
import "../access/access.css";

const PAGE_SIZE = 50;
const STATUSES: readonly DeliveryStatus[] = ["queued", "sent", "failed", "skipped"];
const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "medium" });

const tones: Record<DeliveryStatus, BadgeTone> = { sent: "success", failed: "error", queued: "info", skipped: "neutral" };
const labels: Record<DeliveryStatus, string> = { sent: "Sent", failed: "Failed", queued: "Queued", skipped: "Skipped" };

const columns: DataColumn<Delivery>[] = [
  { key: "status", header: "Status", render: (d) => <Badge tone={tones[d.status] ?? "neutral"}>{labels[d.status] ?? d.status}</Badge> },
  { key: "template", header: "Template", render: (d) => <code>{d.template}</code> },
  { key: "to", header: "To", render: (d) => d.toAddress },
  { key: "attempts", header: "Attempts", numeric: true, render: (d) => d.attempts },
  { key: "error", header: "Error", render: (d) => d.lastError ?? <span className="ar-muted">—</span> },
  { key: "time", header: "Time", render: (d) => <time dateTime={d.createdAt}>{dateFormat.format(new Date(d.createdAt))}</time> },
];

const templateColumns: Column<EmailTemplate>[] = [
  { key: "key", header: "Key", render: (t) => <code>{t.key}</code> },
  {
    key: "name",
    header: "Name",
    render: (t) => (
      <>
        {t.displayName} {t.isCustomized && <Badge tone="info">Customised</Badge>}
      </>
    ),
  },
  { key: "subject", header: "Subject", render: (t) => t.subject },
  {
    key: "placeholders",
    header: "Placeholders",
    render: (t) => (t.placeholders.length ? t.placeholders.map((p) => <code key={p}>{`{{${p}}}`} </code>) : <span className="ar-muted">None</span>),
  },
  {
    key: "updated",
    header: "Updated",
    render: (t) =>
      t.isCustomized && t.updatedAt ? (
        <>
          <time dateTime={t.updatedAt}>{dateFormat.format(new Date(t.updatedAt))}</time>
          {t.updatedBy && <span className="ar-muted"> by {t.updatedBy}</span>}
        </>
      ) : (
        <span className="ar-muted">Default</span>
      ),
  },
  {
    key: "actions",
    header: "Actions",
    render: (t) => (
      <Link to={`/email/templates/${encodeURIComponent(t.key)}`} aria-label={`Edit ${t.displayName}`}>
        Edit
      </Link>
    ),
  },
];

export function EmailPage() {
  const [params, setParams] = useSearchParams();
  const status = STATUSES.includes(params.get("status") as DeliveryStatus) ? (params.get("status") as string) : "";
  const template = params.get("template")?.trim() ?? "";
  const search = params.get("search")?.trim() ?? "";
  const page = Math.max(1, Number.parseInt(params.get("page") ?? "", 10) || 1);

  const [emailStatus, setEmailStatus] = useState<EmailStatus | null>(null);
  const [statusError, setStatusError] = useState<string | null>(null);
  const [templates, setTemplates] = useState<EmailTemplate[] | null>(null);
  const [templatesError, setTemplatesError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    getEmailStatus()
      .then((s) => !cancelled && setEmailStatus(s))
      .catch((f: unknown) => !cancelled && setStatusError(f instanceof Error ? f.message : "Unknown error"));
    listTemplates()
      .then((t) => !cancelled && setTemplates(t))
      .catch((f: unknown) => !cancelled && setTemplatesError(f instanceof Error ? f.message : "Unknown error"));
    return () => {
      cancelled = true;
    };
  }, []);

  const [data, setData] = useState<DeliveryPage | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [reloadToken, setReloadToken] = useState(0);

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    setError(null);
    listDeliveries({ page, pageSize: PAGE_SIZE, status, template, search })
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
  }, [page, status, template, search, reloadToken]);

  const update = useCallback(
    (patch: { status?: string; template?: string; search?: string; page?: number }) => {
      const next = { status, template, search, page, ...patch };
      const out = new URLSearchParams();
      if (next.status) out.set("status", next.status);
      if (next.template) out.set("template", next.template);
      if (next.search) out.set("search", next.search);
      if (next.page > 1) out.set("page", String(next.page));
      setParams(out);
    },
    [status, template, search, page, setParams],
  );

  const [to, setTo] = useState("");
  const [sending, setSending] = useState(false);
  const [testErrors, setTestErrors] = useState<FormErrors>({ fields: {} });
  const [testNotice, setTestNotice] = useState<string | null>(null);

  async function sendTest(event: FormEvent) {
    event.preventDefault();
    setSending(true);
    setTestErrors({ fields: {} });
    setTestNotice(null);
    try {
      await sendTestEmail(to.trim());
      setTestNotice(`Test email queued for ${to.trim()}. It appears in the deliveries below.`);
      setTo("");
      setReloadToken((n) => n + 1);
    } catch (failure) {
      setTestErrors(toFormErrors(failure, ["to"]));
    } finally {
      setSending(false);
    }
  }

  const filtered = status !== "" || template !== "" || search !== "";
  const templateKeys = (templates ?? []).map((t) => t.key);
  const templateOptions = template && !templateKeys.includes(template) ? [template, ...templateKeys] : templateKeys;

  let statusBody;
  if (statusError) {
    statusBody = (
      <Alert tone="error" title="Could not load the email status">
        {statusError}
      </Alert>
    );
  } else if (!emailStatus) {
    statusBody = <Spinner label="Loading email status" />;
  } else {
    statusBody = (
      <div className="ar-stack">
        {!emailStatus.transportConfigured ? (
          <Alert tone="warning" title="Email is not configured">
            No SMTP server is set up, so no email is sent. Configure <code>Admin:Email:Smtp</code> (Host, Port, Security, UserName, Password) and restart the app.
          </Alert>
        ) : !emailStatus.deliveryEnabled ? (
          <Alert tone="warning" title="Email delivery is turned off">
            Messages are recorded as skipped. Turn on “email.delivery.enabled” in Settings to send them.
          </Alert>
        ) : (
          <Alert tone="success">Email is enabled.</Alert>
        )}
        <dl className="ar-facts">
          <div>
            <dt>Status</dt>
            <dd>{emailStatus.enabled ? <Badge tone="success">Enabled</Badge> : <Badge tone="warning">Not sending</Badge>}</dd>
          </div>
          <div>
            <dt>SMTP host</dt>
            <dd>{emailStatus.host ?? <span className="ar-muted">Not configured</span>}</dd>
          </div>
          <div>
            <dt>Sender</dt>
            <dd>
              {emailStatus.senderName} &lt;{emailStatus.senderAddress}&gt;
            </dd>
          </div>
        </dl>
      </div>
    );
  }

  return (
    <div className="ar-page">
      <header className="ar-page__header">
        <p className="ar-page__overline">Platform</p>
        <h1 className="ar-page__title">Email</h1>
        <p className="ar-page__lead">Outgoing email: status, a delivery log and the templates in use.</p>
      </header>

      <Panel title="Status">{statusBody}</Panel>

      <Can permission="email.write">
        <Panel title="Send test email">
          <form className="ar-form ar-narrow" onSubmit={sendTest} noValidate>
            {testNotice && <Alert tone="success">{testNotice}</Alert>}
            {testErrors.general && (
              <Alert tone="error" title="Could not send the test email">
                {testErrors.general}
              </Alert>
            )}
            <TextField label="Send to" type="email" autoComplete="off" required value={to} onChange={(e) => setTo(e.target.value)} error={testErrors.fields.to} helper="A short test message to check that delivery works." />
            <div className="ar-form__actions">
              <Button type="submit" variant="primary" icon={<Send />} loading={sending}>
                Send test email
              </Button>
            </div>
          </form>
        </Panel>
      </Can>

      <Panel title="Deliveries">
        <DataTable
          caption="Email deliveries"
          columns={columns}
          rows={data?.items ?? []}
          rowKey={(d) => String(d.id)}
          loading={loading}
          error={error}
          onRetry={() => setReloadToken((n) => n + 1)}
          toolbar={
            <div className="ar-filter">
              <SearchInput label="Search deliveries" placeholder="Search by address" value={search} onSearch={(term) => update({ search: term, page: 1 })} />
              <select className="ar-input ar-filter__select" aria-label="Filter by status" value={status} onChange={(e) => update({ status: e.target.value, page: 1 })}>
                <option value="">Any status</option>
                {STATUSES.map((s) => (
                  <option key={s} value={s}>
                    {labels[s]}
                  </option>
                ))}
              </select>
              <select className="ar-input ar-filter__select" aria-label="Filter by template" value={template} onChange={(e) => update({ template: e.target.value, page: 1 })}>
                <option value="">All templates</option>
                {templateOptions.map((key) => (
                  <option key={key} value={key}>
                    {key}
                  </option>
                ))}
              </select>
            </div>
          }
          empty={{
            title: filtered ? "No deliveries match your filters" : "No emails sent yet",
            message: filtered ? "Try different filters." : "Sent and failed messages will appear here.",
            action: filtered ? <Button onClick={() => setParams(new URLSearchParams())}>Clear filters</Button> : undefined,
          }}
          footer={data && data.totalCount > 0 ? <Pagination page={data.pageNumber} totalPages={data.totalPages} totalCount={data.totalCount} noun={data.totalCount === 1 ? "delivery" : "deliveries"} onPageChange={(p) => update({ page: p })} /> : undefined}
        />
      </Panel>

      <Panel title="Templates">
        {templatesError ? (
          <Alert tone="error" title="Could not load the templates">
            {templatesError}
          </Alert>
        ) : templates === null ? (
          <Spinner label="Loading templates" />
        ) : (
          <Table columns={templateColumns} rows={templates} rowKey={(t) => t.key} emptyText="No email templates are registered." />
        )}
      </Panel>
    </div>
  );
}
