import { Link } from "react-router";
import { SearchX } from "lucide-react";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";
import { EmptyState, Panel } from "../ui/Panel";
import { useParentLink } from "./PageHeader";
import type { LoadError } from "./useRecord";

/** A page whose object could not be loaded: "Not found" for a 404, otherwise the message and a retry. */
export function LoadFailed({ error, onRetry }: { error: LoadError; onRetry: () => void }) {
  const parent = useParentLink() ?? { to: "/", label: "Go to Home" };
  return (
    <div className="ar-page">
      <Panel>
        {error.status === 404 ? (
          <EmptyState icon={<SearchX />} title="Not found" action={<Link to={parent.to}>{parent.label}</Link>}>
            This item does not exist or was removed.
          </EmptyState>
        ) : (
          <div className="ar-stack">
            <Alert tone="error" title="Could not load data">
              {error.message}
            </Alert>
            <div className="ar-actions">
              <Button onClick={onRetry}>Try again</Button>
              <Link to={parent.to}>{parent.label}</Link>
            </div>
          </div>
        )}
      </Panel>
    </div>
  );
}
