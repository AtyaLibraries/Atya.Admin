import { useCallback, useEffect, useState } from "react";

export interface PanelData<T> {
  data: T | null;
  error: string | null;
  loading: boolean;
  retry: () => void;
}

/** Loads one dashboard panel on its own: it fails and retries without touching the others. */
export function usePanelData<T>(load: () => Promise<T>, enabled: boolean): PanelData<T> {
  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(enabled);
  const [token, setToken] = useState(0);

  useEffect(() => {
    if (!enabled) return;
    let cancelled = false;
    setLoading(true);
    setError(null);
    load()
      .then((result) => !cancelled && setData(result))
      .catch((failure: unknown) => !cancelled && setError(failure instanceof Error ? failure.message : "Unknown error"))
      .finally(() => !cancelled && setLoading(false));
    return () => {
      cancelled = true;
    };
    // `load` is a fresh closure each render; the panel reloads only when enabled or retried.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [enabled, token]);

  const retry = useCallback(() => setToken((n) => n + 1), []);
  return { data, error, loading, retry };
}
