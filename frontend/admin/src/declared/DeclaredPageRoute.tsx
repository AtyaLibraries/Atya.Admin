import { useLocation } from "react-router";
import { useCan } from "../auth/AuthContext";
import { useManifest } from "../manifest/ManifestContext";
import { NoAccessPage } from "../pages/NoAccessPage";
import { NotFoundPage } from "../pages/NotFoundPage";
import { DetailPage } from "./DetailPage";
import { FormPage } from "./FormPage";
import { ListPage } from "./ListPage";
import { findPage } from "./templates";

/** Every location no built-in route handles: a page a module declared, "No access", or "Not found". */
export function DeclaredPageRoute() {
  const { pages } = useManifest();
  const { pathname } = useLocation();
  const match = findPage(pages, pathname);
  const allowed = useCan(match?.page.permission);

  if (!match) {
    return <NotFoundPage />;
  }
  const { page, params } = match;
  if (!allowed) {
    return <NoAccessPage permission={page.permission} />;
  }

  // Keyed by location, so nothing of one item's page is carried to the next.
  switch (page.type) {
    case "list":
      return <ListPage key={pathname} page={page} params={params} />;
    case "detail":
      return <DetailPage key={pathname} page={page} params={params} />;
    default:
      return <FormPage key={pathname} page={page} params={params} />;
  }
}
