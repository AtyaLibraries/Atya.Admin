import { useCallback, useEffect, useId, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { Button } from "../../ui/Button";
import { DataTable, type DataColumn } from "../../ui/DataTable";
import { Pagination } from "../../ui/Pagination";
import { getSettingHistory, type Setting, type SettingChange, type SettingHistoryPage } from "./api";
import { formatDate, formatValue } from "./format";
import "./settings.css";

const PAGE_SIZE = 10;
const FOCUSABLE = 'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

const columns: DataColumn<SettingChange>[] = [
  { key: "when", header: "When", render: (c) => formatDate(c.changedAt) },
  { key: "who", header: "Who", render: (c) => c.changedBy },
  {
    key: "change",
    header: "Change",
    render: (c) => (
      <>
        <span className={c.oldValue === null ? "ar-muted" : undefined}>{formatValue(c.oldValue)}</span> → <span className={c.newValue === null ? "ar-muted" : undefined}>{formatValue(c.newValue)}</span>
      </>
    ),
  },
];

/** Modal list of a setting's changes, newest first. Esc or the Close button dismisses it. */
export function SettingHistoryDialog({ setting, onClose }: { setting: Setting; onClose: () => void }) {
  const titleId = useId();
  const dialogRef = useRef<HTMLDivElement>(null);
  const closeRef = useRef<HTMLButtonElement>(null);
  const closeHandler = useRef(onClose);
  closeHandler.current = onClose;
  const [page, setPage] = useState(1);
  const [data, setData] = useState<SettingHistoryPage | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setData(await getSettingHistory(setting.key, page, PAGE_SIZE));
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : "Unknown error");
    } finally {
      setLoading(false);
    }
  }, [setting.key, page]);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    const opener = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    closeRef.current?.focus();

    function onKeyDown(event: KeyboardEvent) {
      if (event.key === "Escape") {
        event.stopPropagation();
        closeHandler.current();
        return;
      }
      if (event.key !== "Tab" || !dialogRef.current) {
        return;
      }
      const items = Array.from(dialogRef.current.querySelectorAll<HTMLElement>(FOCUSABLE));
      const first = items[0];
      const last = items[items.length - 1];
      if (!first || !last) {
        event.preventDefault();
      } else if (!dialogRef.current.contains(document.activeElement) || (event.shiftKey && document.activeElement === first)) {
        event.preventDefault();
        last.focus();
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        first.focus();
      }
    }

    document.addEventListener("keydown", onKeyDown, true);
    return () => {
      document.removeEventListener("keydown", onKeyDown, true);
      opener?.focus();
    };
  }, []);

  return createPortal(
    <div
      className="ar-modal-backdrop"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) {
          onClose();
        }
      }}
    >
      <div ref={dialogRef} className="ar-modal ar-modal--wide" role="dialog" aria-modal="true" aria-labelledby={titleId}>
        <h2 id={titleId} className="ar-modal__title">
          History: {setting.displayName}
        </h2>
        <DataTable
          caption={`Change history of ${setting.displayName}`}
          columns={columns}
          rows={data?.items ?? []}
          rowKey={(c) => `${c.changedAt}|${c.changedBy}|${String(c.oldValue)}|${String(c.newValue)}`}
          loading={loading}
          error={error}
          onRetry={() => void load()}
          empty={{ title: "No changes yet", message: "This setting has always had its default value." }}
          footer={data && data.totalCount > 0 ? <Pagination page={page} totalPages={data.totalPages} totalCount={data.totalCount} onPageChange={setPage} noun="changes" /> : undefined}
        />
        <div className="ar-modal__actions">
          <Button ref={closeRef} onClick={onClose}>
            Close
          </Button>
        </div>
      </div>
    </div>,
    document.body,
  );
}
