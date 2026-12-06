import { ApiError } from "../api/client";

export interface FormErrors {
  /** Messages by field key (camelCase request property name). */
  fields: Record<string, string>;
  /** Message for anything that is not tied to a field. */
  general?: string;
}

/**
 * Turns a failed call into form errors.
 * A 400 ValidationProblemDetails `errors` object becomes per-field messages (several messages are joined);
 * `detail` (or `title`) of the problem becomes the general message. Keys not in `knownFields`
 * (when given) are appended to the general message so nothing is lost.
 */
export function toFormErrors(error: unknown, knownFields?: readonly string[]): FormErrors {
  if (!(error instanceof ApiError)) {
    return { fields: {}, general: error instanceof Error ? error.message : "Something went wrong." };
  }

  const fields: Record<string, string> = {};
  const stray: string[] = [];
  for (const [key, messages] of Object.entries(error.problem.errors ?? {})) {
    const name = key.charAt(0).toLowerCase() + key.slice(1);
    const text = messages.join(" ");
    if (!text) {
      continue;
    }
    if (!knownFields || knownFields.includes(name)) {
      fields[name] = text;
    } else {
      stray.push(text);
    }
  }

  const hasFieldErrors = Object.keys(fields).length > 0 || stray.length > 0;
  const base = error.problem.detail ?? (hasFieldErrors ? undefined : (error.problem.title ?? error.message));
  const general = [base, ...stray].filter(Boolean).join(" ") || undefined;
  return { fields, general };
}
