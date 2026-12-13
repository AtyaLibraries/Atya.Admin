import type { ReactNode } from "react";
import { Link, useLocation } from "react-router";
import { ArrowLeft } from "lucide-react";
import { useManifest } from "../manifest/ManifestContext";
import { fillText, findParentPage } from "./templates";

/** The link back to the closest declared page above this one, if any. */
export function useParentLink(): { to: string; label: string } | null {
  const { pages } = useManifest();
  const { pathname } = useLocation();
  const parent = findParentPage(pages, pathname);
  if (!parent) {
    return null;
  }
  const title = fillText(parent.page.title, parent.params);
  return { to: parent.path, label: title === null ? "Back" : `Back to ${title}` };
}

/** Overline (module name), title, back link and actions of a declared page. */
export function PageHeader({ moduleId, title, actions }: { moduleId: string; title: string; actions?: ReactNode }) {
  const module = useManifest().modules.find((item) => item.id === moduleId);
  const parent = useParentLink();
  return (
    <header className="ar-header-row">
      <div className="ar-page__header">
        <p className="ar-page__overline">{module?.displayName ?? moduleId}</p>
        <h1 className="ar-page__title">{title}</h1>
        {parent && (
          <p>
            <Link to={parent.to} className="ar-backlink">
              <ArrowLeft aria-hidden="true" /> {parent.label}
            </Link>
          </p>
        )}
      </div>
      {actions && <div className="ar-actions">{actions}</div>}
    </header>
  );
}
