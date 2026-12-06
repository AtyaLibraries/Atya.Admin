import { api } from "../../api/client";

export type SettingValue = string | number | boolean | null;

export interface Setting {
  key: string;
  moduleId: string;
  moduleName: string;
  group: string;
  displayName: string;
  description: string | null;
  type: "string" | "text" | "integer" | "boolean" | "choice";
  required: boolean;
  maxLength: number | null;
  min: number | null;
  max: number | null;
  options: string[] | null;
  defaultValue: SettingValue;
  /** Effective value. */
  value: SettingValue;
  /** No stored value. */
  isDefault: boolean;
  /** 0 when default. */
  version: number;
  updatedAt: string | null;
  /** Email of the last editor. */
  updatedBy: string | null;
  canEdit: boolean;
}

export interface SettingChange {
  changedAt: string;
  changedBy: string;
  oldValue: SettingValue;
  /** null = reset to default. */
  newValue: SettingValue;
}

export interface SettingHistoryPage {
  items: SettingChange[];
  pageNumber: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

const base = "/settings";
const settingPath = (key: string) => `${base}/${encodeURIComponent(key)}`;

export const listSettings = () => api<Setting[]>(base);
export const getSetting = (key: string) => api<Setting>(settingPath(key));
export const putSetting = (key: string, value: SettingValue, version: number) => api<Setting>(settingPath(key), { method: "PUT", body: { value, version } });
export const resetSetting = (key: string, version: number) => api<Setting>(`${settingPath(key)}/reset`, { method: "POST", body: { version } });
export const getSettingHistory = (key: string, page: number, pageSize: number) => api<SettingHistoryPage>(`${settingPath(key)}/history?page=${page}&pageSize=${pageSize}`);
