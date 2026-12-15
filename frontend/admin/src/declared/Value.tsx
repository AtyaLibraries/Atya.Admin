import { Link } from "react-router";
import type { Tone, ValueFormat } from "../manifest/pages";
import { Badge, type BadgeTone } from "../ui/Badge";
import { fillPath, fillText, type Sources } from "./templates";

const dateOnly = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeZone: "UTC" });
const date = new Intl.DateTimeFormat(undefined, { dateStyle: "medium" });
const dateTime = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

const badgeTones: Record<Tone, BadgeTone> = { neutral: "neutral", info: "info", success: "success", warning: "warning", danger: "error" };

function asText(value: unknown): string {
  return typeof value === "object" ? JSON.stringify(value) : String(value);
}

function formatNumber(value: unknown, format: ValueFormat): string {
  const number = Number(value);
  if (!Number.isFinite(number)) {
    return asText(value);
  }
  if (format.kind === "money" && format.currency) {
    return new Intl.NumberFormat(undefined, { style: "currency", currency: format.currency }).format(number);
  }
  const digits = format.decimals;
  return new Intl.NumberFormat(undefined, digits == null ? { maximumFractionDigits: 20 } : { minimumFractionDigits: digits, maximumFractionDigits: digits }).format(number);
}

function formatDate(value: unknown, withTime: boolean): string {
  const text = asText(value);
  const parsed = new Date(text);
  if (Number.isNaN(parsed.getTime())) {
    return text;
  }
  // A date without a time is a calendar day: format it in UTC so no time zone can move it.
  if (/^\d{4}-\d{2}-\d{2}$/.test(text)) {
    return dateOnly.format(parsed);
  }
  return (withTime ? dateTime : date).format(parsed);
}

interface ValueProps {
  format: ValueFormat;
  value: unknown;
  /** Where link placeholders come from: route parameters, then the row or object. */
  sources: Sources;
  /** The row or object holding the value. */
  record: object;
  /** Text only, for a cell that is already inside a link. */
  plain?: boolean;
}

/** One declared value, always as text; links are router links to admin routes. */
export function Value({ format, value, sources, record, plain }: ValueProps) {
  if (value === null || value === undefined || value === "") {
    return <span className="ar-muted">—</span>;
  }

  switch (format.kind) {
    case "number":
    case "money":
      return formatNumber(value, format);
    case "date":
      return formatDate(value, false);
    case "dateTime":
      return formatDate(value, true);
    case "yesNo":
      return value === true || value === "true" ? "Yes" : "No";
    case "badge": {
      const text = asText(value);
      const tone = format.tones && Object.hasOwn(format.tones, text) ? format.tones[text] : undefined;
      const label = format.options?.find((option) => option.value === text)?.label ?? text;
      return <Badge tone={tone ? badgeTones[tone] : "neutral"}>{label}</Badge>;
    }
    case "template": {
      const text = format.template ? fillText(format.template, ...sources) : null;
      return text ?? <span className="ar-muted">—</span>;
    }
    case "link": {
      const to = format.route ? fillPath(format.route, ...sources) : null;
      return to && !plain ? <Link to={to}>{asText(value)}</Link> : asText(value);
    }
    case "user": {
      const label = format.labelKey ? (record as Record<string, unknown>)[format.labelKey] : null;
      const text = typeof label === "string" && label !== "" ? label : asText(value);
      const to = fillPath("/users/{id}", { id: value });
      return to && !plain ? <Link to={to}>{text}</Link> : text;
    }
    default:
      return asText(value);
  }
}
