import { Link } from "react-router";
import { Blocks } from "lucide-react";
import { useAuth } from "../auth/AuthContext";
import { useManifest, type AdminModuleInfo } from "../manifest/ManifestContext";
import { EmptyState, Panel } from "../ui/Panel";
import { Table, type Column } from "../ui/Table";

export function HomePage() {
  const { session } = useAuth();
  const { modules, navigation } = useManifest();
  const name = session.status === "authenticated" ? session.user.displayName : "";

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
