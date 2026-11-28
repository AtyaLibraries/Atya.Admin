import { Blocks } from "lucide-react";
import { useAuth } from "../auth/AuthContext";
import { EmptyState, Panel } from "../ui/Panel";

export function HomePage() {
  const { session } = useAuth();
  const name = session.status === "authenticated" ? session.user.displayName : "";

  return (
    <div className="ar-page">
      <header className="ar-page__header">
        <p className="ar-page__overline">Overview</p>
        <h1 className="ar-page__title">Home</h1>
        <p className="ar-page__lead">Welcome back, {name}.</p>
      </header>

      <Panel title="Modules">
        <EmptyState icon={<Blocks />} title="No modules installed yet">
          Modules you add to the platform appear in the sidebar and on this page.
        </EmptyState>
      </Panel>
    </div>
  );
}
