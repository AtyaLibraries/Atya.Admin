import type { ReactNode } from "react";
import { Badge } from "../../ui/Badge";
import type { AuditEntry } from "./api";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "medium" });

export const formatTime = (iso: string) => dateFormat.format(new Date(iso));

export function targetText(entry: AuditEntry): string | null {
  if (entry.targetLabel) return entry.targetLabel;
  if (entry.targetType && entry.targetId) return `${entry.targetType} ${entry.targetId}`;
  return entry.targetType ?? entry.targetId;
}

export function OutcomeBadge({ entry }: { entry: AuditEntry }) {
  return entry.outcome === "succeeded" ? <Badge tone="success">Succeeded</Badge> : <Badge tone="error">Failed ({entry.statusCode})</Badge>;
}

/** Primitives as text, arrays of primitives as a comma list, anything else as pretty JSON. */
export function ChangeValue({ value }: { value: unknown }): ReactNode {
  if (value === null || value === undefined) return <span className="ar-muted">—</span>;
  if (typeof value === "string") return value === "" ? <span className="ar-muted">(empty)</span> : value;
  if (typeof value === "number" || typeof value === "boolean") return String(value);
  if (Array.isArray(value) && value.every((v) => v === null || ["string", "number", "boolean"].includes(typeof v))) {
    return value.length === 0 ? <span className="ar-muted">(none)</span> : value.map(String).join(", ");
  }
  return <pre className="audit-json">{JSON.stringify(value, null, 2)}</pre>;
}
