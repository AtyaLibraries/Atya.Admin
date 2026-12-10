import type { ReactNode } from "react";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { Spinner } from "../../ui/Spinner";
import type { PanelData } from "./usePanelData";

/** Loading, error (with Retry) or content of one dashboard panel. */
export function PanelState<T>({ state, label, children }: { state: PanelData<T>; label: string; children: (data: T) => ReactNode }) {
  if (state.error) {
    return (
      <div className="ar-stack">
        <Alert tone="error" title={`Could not load ${label}`}>
          {state.error}
        </Alert>
        <div>
          <Button onClick={state.retry}>Try again</Button>
        </div>
      </div>
    );
  }
  if (!state.data) return <Spinner label={`Loading ${label}`} />;
  return <>{children(state.data)}</>;
}
