import { useEffect, useId, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { Spinner } from "../../ui/Spinner";
import { getAuditEntry, type AuditEntry } from "./api";
import { ChangeValue, OutcomeBadge, formatTime, targetText } from "./format";
import "./audit.css";

const FOCUSABLE = 'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

const dash = <span className="ar-muted">—</span>;

/** Modal with every field of one audit entry. Loads the entry by id (so it can be opened from a URL). */
export function AuditEntryDialog({ entryId, initial, onClose }: { entryId: number; initial?: AuditEntry; onClose: () => void }) {
  const titleId = useId();
  const dialogRef = useRef<HTMLDivElement>(null);
  const closeRef = useRef<HTMLButtonElement>(null);
  const closeHandler = useRef(onClose);
  closeHandler.current = onClose;
  const [entry, setEntry] = useState<AuditEntry | null>(initial ?? null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    setError(null);
    getAuditEntry(entryId)
      .then((e) => !cancelled && setEntry(e))
      .catch((failure: unknown) => !cancelled && setError(failure instanceof Error ? failure.message : "Unknown error"));
    return () => {
      cancelled = true;
    };
  }, [entryId]);

  useEffect(() => {
    const opener = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    closeRef.current?.focus();

    function onKeyDown(event: KeyboardEvent) {
      if (event.key === "Escape") {
        event.stopPropagation();
        closeHandler.current();
        return;
      }
      if (event.key !== "Tab" || !dialogRef.current) return;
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

  const facts: [string, React.ReactNode][] = entry
    ? [
        ["Time", <span title={entry.occurredAt}>{formatTime(entry.occurredAt)} <span className="ar-muted">({entry.occurredAt})</span></span>],
        ["Action", <code className="audit-mono">{entry.action}</code>],
        ["Module", entry.moduleId ?? dash],
        ["Outcome", <OutcomeBadge entry={entry} />],
        ["Status code", String(entry.statusCode)],
        ["Actor", entry.actorEmail ?? dash],
        ["Actor id", entry.actorId ? <code className="audit-mono">{entry.actorId}</code> : dash],
        ["Target", targetText(entry) ?? dash],
        ["Target type", entry.targetType ?? dash],
        ["Target id", entry.targetId ? <code className="audit-mono">{entry.targetId}</code> : dash],
        ["Note", entry.note ?? dash],
        ["IP", entry.ip ?? dash],
        ["User agent", entry.userAgent ? <span className="audit-ua">{entry.userAgent}</span> : dash],
        ["Trace id", entry.traceId ? <code className="audit-mono">{entry.traceId}</code> : dash],
      ]
    : [];

  return createPortal(
    <div
      className="ar-modal-backdrop"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose();
      }}
    >
      <div ref={dialogRef} className="ar-modal audit-modal" role="dialog" aria-modal="true" aria-labelledby={titleId}>
        <h2 id={titleId} className="ar-modal__title">
          Audit entry #{entryId}
        </h2>
        {error && !entry && (
          <Alert tone="error" title="Could not load the entry">
            {error}
          </Alert>
        )}
        {!entry && !error && <Spinner label="Loading entry" />}
        {entry && (
          <>
            <dl className="ar-facts audit-facts">
              {facts.map(([label, value]) => (
                <div key={label}>
                  <dt>{label}</dt>
                  <dd>{value}</dd>
                </div>
              ))}
            </dl>
            <h3 className="ar-panel__title">Changes</h3>
            {entry.changes && entry.changes.length > 0 ? (
              <div className="ar-table-wrap">
                <table className="ar-table">
                  <caption className="ar-visually-hidden">Changes made by this action</caption>
                  <thead>
                    <tr>
                      <th scope="col">Field</th>
                      <th scope="col">Old → new</th>
                    </tr>
                  </thead>
                  <tbody>
                    {entry.changes.map((c, i) => (
                      <tr key={`${c.field}-${i}`}>
                        <td>
                          <code className="audit-mono">{c.field}</code>
                        </td>
                        <td>
                          <ChangeValue value={c.old} /> → <ChangeValue value={c.new} />
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : (
              <p className="ar-muted">No field changes recorded.</p>
            )}
          </>
        )}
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
