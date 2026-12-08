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
  isCustomized: boolean;
  /** 0 = the declared default. */
  version: number;
  /** ISO 8601; null while the default is used. */
  updatedAt: string | null;
  updatedBy: string | null;
}

export interface TemplateContent {
  subject: string;
  html: string;
  text: string;
}

export interface TemplateDetail {
  key: string;
  moduleId: string;
  displayName: string;
  placeholders: string[];
  automaticPlaceholders: string[];
  default: TemplateContent;
  current: TemplateContent;
  isCustomized: boolean;
  version: number;
  updatedAt: string | null;
  updatedBy: string | null;
}

export interface TemplatePreview {
  subject: string;
  text: string;
  previewId: string;
}

export interface TemplateVersionSummary {
  version: number;
  action: "update" | "reset";
  changedAt: string;
  changedBy: string | null;
  subject: string;
}

export interface TemplateVersionPage {
  items: TemplateVersionSummary[];
  pageNumber: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface TemplateVersion extends TemplateContent {
  version: number;
  action: "update" | "reset";
  changedAt: string;
  changedBy: string | null;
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

const templatePath = (key: string) => `${base}/templates/${encodeURIComponent(key)}`;

export const getTemplate = (key: string) => api<TemplateDetail>(templatePath(key));
export const saveTemplate = (key: string, body: TemplateContent & { version: number }) => api<TemplateDetail>(templatePath(key), { method: "PUT", body });
export const resetTemplate = (key: string, version: number) => api<TemplateDetail>(`${templatePath(key)}/reset`, { method: "POST", body: { version } });
export const previewTemplate = (key: string, body: TemplateContent) => api<TemplatePreview>(`${templatePath(key)}/preview`, { method: "POST", body });
export const sendTemplateTest = (key: string, body: TemplateContent & { to: string }) => api<void>(`${templatePath(key)}/test`, { method: "POST", body });
export const listTemplateVersions = (key: string) => api<TemplateVersionPage>(`${templatePath(key)}/versions?page=1&pageSize=50`);
export const getTemplateVersion = (key: string, version: number) => api<TemplateVersion>(`${templatePath(key)}/versions/${version}`);

/** URL of the rendered preview document (served by the API with its own, sandboxing security headers). */
export const previewUrl = (previewId: string) => `/api/admin/email/templates/preview/${encodeURIComponent(previewId)}`;
