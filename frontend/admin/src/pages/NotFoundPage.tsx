import { Link } from "react-router";
import { MapPinOff } from "lucide-react";
import { EmptyState, Panel } from "../ui/Panel";

export function NotFoundPage() {
  return (
    <div className="ar-page">
      <Panel>
        <EmptyState icon={<MapPinOff />} title="Page not found" action={<Link to="/">Go to Home</Link>}>
          This page does not exist or the module that provides it is not installed.
        </EmptyState>
      </Panel>
    </div>
  );
}
