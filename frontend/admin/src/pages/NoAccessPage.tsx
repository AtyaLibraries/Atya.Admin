import { Link } from "react-router";
import { ShieldX } from "lucide-react";
import { EmptyState, Panel } from "../ui/Panel";

/** A page exists but the user lacks its permission. */
export function NoAccessPage({ permission }: { permission?: string }) {
  return (
    <div className="ar-page">
      <Panel>
        <EmptyState icon={<ShieldX />} title="You don't have access to this page" action={<Link to="/">Go to Home</Link>}>
          {permission ? (
            <>
              It requires the <code>{permission}</code> permission. Ask an administrator to grant it to one of your roles.
            </>
          ) : (
            "Ask an administrator for access."
          )}
        </EmptyState>
      </Panel>
    </div>
  );
}
