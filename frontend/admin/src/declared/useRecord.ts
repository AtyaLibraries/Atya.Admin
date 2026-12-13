import { useCallback, useEffect, useState } from "react";
import { api, ApiError } from "../api/client";

export type LoadedRecord = Record<string, unknown>;

export interface LoadError {
  status: number;
  message: string;
}

/** Loads one object. `endpoint` null means its address could not be built; that is reported as an error. */
export function useRecord(endpoint: string | null) {
  const [record, setRecord] = useState<LoadedRecord | null>(null);
  const [error, setError] = useState<LoadError | null>(null);
  const [version, setVersion] = useState(0);

  useEffect(() => {
    if (endpoint === null) {
      setError({ status: 0, message: "The address of this item could not be built." });
      return;
    }
    let cancelled = false;
    setError(null);
    api<LoadedRecord>(endpoint)
      .then((result) => !cancelled && setRecord(result ?? {}))
      .catch((failure: unknown) => {
        if (!cancelled) {
          setError({ status: failure instanceof ApiError ? failure.status : 0, message: failure instanceof Error ? failure.message : "Unknown error" });
        }
      });
    return () => {
      cancelled = true;
    };
  }, [endpoint, version]);

  /** Loads again, keeping what is shown until the answer arrives. */
  const reload = useCallback(() => setVersion((n) => n + 1), []);
  return { record, error, version, reload };
}
