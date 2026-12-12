import { Link, useLocation } from "react-router";
import { Plus } from "lucide-react";
import { useCan } from "../auth/AuthContext";
import type { DeclaredPage } from "../manifest/pages";
import { Alert } from "../ui/Alert";
import { Panel } from "../ui/Panel";
import { DeclaredList } from "./DeclaredList";
import { PageHeader } from "./PageHeader";
import { fillPath, fillText, type RouteParams } from "./templates";

export function ListPage({ page, params }: { page: Extract<DeclaredPage, { type: "list" }>; params: RouteParams }) {
  const { list } = page;
  const notice = (useLocation().state as { notice?: string } | null)?.notice;
  const canCreate = useCan(list.create?.permission);
  const title = fillText(page.title, params) ?? page.title;
  const endpoint = fillPath(list.endpoint, params);
  const create = list.create && canCreate ? list.create : null;
  const createRoute = create ? fillPath(create.route, params) : null;

  return (
    <div className="ar-page">
      <PageHeader
        moduleId={page.moduleId}
        title={title}
        actions={
          create &&
          createRoute && (
            <Link to={createRoute} className="ar-button ar-button--primary">
              <Plus aria-hidden="true" />
              <span>{create.label}</span>
            </Link>
          )
        }
      />
      {notice && <Alert tone="success">{notice}</Alert>}
      {create && !createRoute && <Alert tone="error">The link to create an item could not be built.</Alert>}
      <Panel>
        {endpoint ? (
          <DeclaredList list={list} endpoint={endpoint} name={title} params={params} />
        ) : (
          <Alert tone="error" title="Could not load data">
            The address of this list could not be built.
          </Alert>
        )}
      </Panel>
    </div>
  );
}
