import type { SettingValue } from "./api";

export function formatDate(iso: string): string {
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? iso : date.toLocaleString();
}

/** Display text of a stored value; null means the default applies. */
export function formatValue(value: SettingValue): string {
  if (value === null) {
    return "Default";
  }
  if (typeof value === "boolean") {
    return value ? "On" : "Off";
  }
  return String(value);
}
