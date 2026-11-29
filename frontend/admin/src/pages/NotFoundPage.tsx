import { Link, useLocation } from "react-router";
import { MapPinOff, PackageOpen } from "lucide-react";
import { useManifest } from "../manifest/ManifestContext";
import { EmptyState, Panel } from "../ui/Panel";

export function NotFoundPage() {
  const { navigation } = useManifest();
  const { pathname } = useLocation();
  const declared = navigation.find((item) => item.route === pathname);

  return (
    <div className="ar-page">
      <Panel>
        {declared ? (
          <EmptyState icon={<PackageOpen />} title={`${declared.label} has no page yet`} action={<Link to="/">Go to Home</Link>}>
            The server reports this module, but this admin UI does not include its page. Add the module's UI to the UI module registry.
          </EmptyState>
        ) : (
          <EmptyState icon={<MapPinOff />} title="Page not found" action={<Link to="/">Go to Home</Link>}>
            This page does not exist or the module that provides it is not installed.
          </EmptyState>
        )}
      </Panel>
    </div>
  );
}
