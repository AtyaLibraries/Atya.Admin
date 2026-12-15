import { useState } from "react";
import { Link, useLocation, useNavigate } from "react-router";
import { Pencil, Plus } from "lucide-react";
import { api } from "../api/client";
import { useAuth } from "../auth/AuthContext";
import type { DeclaredPage, PageAction } from "../manifest/pages";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";
import { ConfirmDialog } from "../ui/ConfirmDialog";
import { Panel } from "../ui/Panel";
import { Spinner } from "../ui/Spinner";
import { DeclaredList } from "./DeclaredList";
import { LoadFailed } from "./LoadFailed";
import { PageHeader } from "./PageHeader";
import { fillPath, fillText, type RouteParams } from "./templates";
import { useRecord, type LoadedRecord } from "./useRecord";
import { Value } from "./Value";
import "./declared.css";

const isMultiline = (kind: string, value: unknown) => kind === "text" && typeof value === "string" && value.includes("\n");

export function DetailPage({ page, params }: { page: Extract<DeclaredPage, { type: "detail" }>; params: RouteParams }) {
  const { detail } = page;
  const { record, error, version, reload } = useRecord(fillPath(detail.endpoint, params));
  const { session } = useAuth();
  const permissions = session.status === "authenticated" ? session.user.permissions : [];
  const navigate = useNavigate();
  const [notice, setNotice] = useState((useLocation().state as { notice?: string } | null)?.notice ?? null);
  const [failure, setFailure] = useState<{ title: string; message: string } | null>(null);
  const [confirming, setConfirming] = useState<PageAction | null>(null);
  const [running, setRunning] = useState<PageAction | null>(null);

  if (error) {
    return <LoadFailed error={error} onRetry={reload} />;
  }
  if (!record) {
    return <Spinner label="Loading" />;
  }

  async function run(action: PageAction, loaded: LoadedRecord) {
    setRunning(action);
    setNotice(null);
    setFailure(null);
    const title = `Could not ${action.label.toLowerCase()}`;
    try {
      const endpoint = fillPath(action.endpoint, params, loaded);
      if (endpoint === null) {
        setFailure({ title, message: "The address of this action could not be built." });
        return;
      }
      await api(endpoint, { method: action.method });
      const done = `${action.label}: done.`;
      setNotice(done);
      reload();
      if (action.after.kind === "route") {
        const to = fillPath(action.after.route, params, loaded);
        if (to === null) {
          setFailure({ title: "Could not open the next page", message: "Its address could not be built." });
        } else {
          navigate(to, { state: { notice: done } });
        }
      }
    } catch (problem) {
      setFailure({ title, message: problem instanceof Error ? problem.message : "Something went wrong." });
    } finally {
      setRunning(null);
      setConfirming(null);
    }
  }

  const title = fillText(page.title, params, record);
  // Shown with the permission and, when the page names a property, only while it is true.
  const visible = (item: { permission: string; visibleWhen?: string | null }) =>
    permissions.includes(item.permission) && (!item.visibleWhen || record[item.visibleWhen] === true);
  const actions = detail.actions.filter(visible);
  const links = detail.links.filter(visible).map((link) => ({ label: link.label, to: fillPath(link.route, params, record) }));
  const edit = detail.edit && permissions.includes(detail.edit.permission) ? detail.edit : null;
  const editRoute = edit ? fillPath(edit.route, params, record) : null;

  return (
    <div className="ar-page">
      <PageHeader
        moduleId={page.moduleId}
        title={title ?? "—"}
        actions={
          (editRoute || actions.length > 0 || links.some((link) => link.to)) && (
            <>
              {editRoute && (
                <Link to={editRoute} className="ar-button ar-button--secondary">
                  <Pencil aria-hidden="true" />
                  <span>Edit</span>
                </Link>
              )}
              {links.map(
                (link, index) =>
                  link.to && (
                    <Link key={index} to={link.to} className="ar-button ar-button--secondary">
                      <span>{link.label}</span>
                    </Link>
                  ),
              )}
              {actions.map((action, index) => (
                <Button
                  key={index}
                  variant={action.dangerous ? "danger" : "secondary"}
                  loading={running === action}
                  disabled={running !== null}
                  onClick={() => (action.confirm ? setConfirming(action) : void run(action, record))}
                >
                  {action.label}
                </Button>
              ))}
            </>
          )
        }
      />

      {title === null && <Alert tone="error">The title of this page could not be built from the item.</Alert>}
      {edit && !editRoute && <Alert tone="error">The link to edit this item could not be built.</Alert>}
      {links.some((link) => !link.to) && <Alert tone="error">A link of this page could not be built.</Alert>}
      {notice && <Alert tone="success">{notice}</Alert>}
      {failure && (
        <Alert tone="error" title={failure.title}>
          {failure.message}
        </Alert>
      )}

      <Panel title="Details">
        <dl className="ar-facts">
          {detail.fields.map((field) => (
            <div key={field.key}>
              <dt>{field.label}</dt>
              <dd className={isMultiline(field.format.kind, record[field.key]) ? "ar-declared__multiline" : undefined}>
                <Value format={field.format} value={record[field.key]} record={record} sources={[params, record]} />
              </dd>
            </div>
          ))}
        </dl>
      </Panel>

      {detail.sections.map((section, index) => {
        const endpoint = fillPath(section.list.endpoint, params, record);
        const create = section.list.create && permissions.includes(section.list.create.permission) ? section.list.create : null;
        const createRoute = create ? fillPath(create.route, params, record) : null;
        return (
          <Panel
            key={section.title}
            title={section.title}
            actions={
              create &&
              createRoute && (
                <Link to={createRoute} className="ar-button ar-button--secondary">
                  <Plus aria-hidden="true" />
                  <span>{create.label}</span>
                </Link>
              )
            }
          >
            {create && !createRoute && <Alert tone="error">The link to create an item could not be built.</Alert>}
            {endpoint ? (
              <DeclaredList list={section.list} endpoint={endpoint} name={section.title} params={params} parent={record} prefix={`s${index}.`} refreshKey={version} />
            ) : (
              <Alert tone="error" title="Could not load data">
                The address of this list could not be built.
              </Alert>
            )}
          </Panel>
        );
      })}

      <ConfirmDialog
        open={confirming !== null}
        title={`${confirming?.label ?? ""}?`}
        confirmLabel={confirming?.label ?? ""}
        tone={confirming?.dangerous ? "danger" : "primary"}
        loading={running !== null}
        onConfirm={() => confirming && void run(confirming, record)}
        onCancel={() => setConfirming(null)}
      >
        {confirming?.confirm}
      </ConfirmDialog>
    </div>
  );
}
