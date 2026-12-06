import { api } from "../../api/client";

export type AuditOutcome = "succeeded" | "failed";

export interface AuditChange {
  field: string;
  old: unknown;
  new: unknown;
}

export interface AuditEntry {
  id: number;
  /** ISO 8601 */
  occurredAt: string;
  action: string;
  moduleId: string | null;
  outcome: AuditOutcome;
  statusCode: number;
  actorId: string | null;
  actorEmail: string | null;
  targetType: string | null;
  targetId: string | null;
  targetLabel: string | null;
  changes: AuditChange[] | null;
  note: string | null;
  ip: string | null;
  userAgent: string | null;
  traceId: string | null;
}

export interface AuditPage {
  items: AuditEntry[];
  pageNumber: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface AuditQuery {
  page?: number;
  pageSize?: number;
  search?: string;
  action?: string;
  outcome?: AuditOutcome | "";
  actorId?: string;
  targetType?: string;
  targetId?: string;
  /** ISO 8601 */
  from?: string;
  /** ISO 8601 */
  to?: string;
}

const base = "/audit";

export function listAudit(query: AuditQuery): Promise<AuditPage> {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (value !== undefined && value !== "") {
      params.set(key, String(value));
    }
  }
  const qs = params.toString();
  return api<AuditPage>(qs ? `${base}?${qs}` : base);
}

export const getAuditEntry = (id: number) => api<AuditEntry>(`${base}/${id}`);
export const listAuditActions = () => api<string[]>(`${base}/actions`);
