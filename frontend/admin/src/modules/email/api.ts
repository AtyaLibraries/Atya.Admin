import { api } from "../../api/client";

export type DeliveryStatus = "queued" | "sent" | "failed" | "skipped";

export interface EmailStatus {
  enabled: boolean;
  transportConfigured: boolean;
  deliveryEnabled: boolean;
  senderAddress: string;
  senderName: string;
  /** SMTP host only, never credentials. */
  host: string | null;
}

export interface Delivery {
  id: number;
  template: string;
  toAddress: string;
  status: DeliveryStatus;
  attempts: number;
  lastError: string | null;
  /** ISO 8601 */
  createdAt: string;
  sentAt: string | null;
}

export interface DeliveryPage {
  items: Delivery[];
  pageNumber: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface EmailTemplate {
  key: string;
  moduleId: string;
  displayName: string;
  subject: string;
  placeholders: string[];
}

export interface DeliveryQuery {
  page: number;
  pageSize: number;
  status: string;
  template: string;
  search: string;
}

const base = "/email";

export const getEmailStatus = () => api<EmailStatus>(`${base}/status`);
export const listTemplates = () => api<EmailTemplate[]>(`${base}/templates`);
export const sendTestEmail = (to: string) => api<{ deliveryId: number }>(`${base}/test`, { method: "POST", body: { to } });

export function listDeliveries(query: DeliveryQuery): Promise<DeliveryPage> {
  const params = new URLSearchParams({ page: String(query.page), pageSize: String(query.pageSize) });
  if (query.status) params.set("status", query.status);
  if (query.template) params.set("template", query.template);
  if (query.search) params.set("search", query.search);
  return api<DeliveryPage>(`${base}/deliveries?${params}`);
}
