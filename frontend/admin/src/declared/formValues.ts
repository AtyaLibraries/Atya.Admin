import type { FormField } from "../manifest/pages";

/** What the inputs hold: text for everything except yes/no. */
export type Draft = string | boolean;
export type Drafts = Record<string, Draft>;

/** The inputs' starting values: the loaded record's, or for a new form the field's default. */
export function toDrafts(fields: readonly FormField[], record: object): Drafts {
  return Object.fromEntries(
    fields.map((field): [string, Draft] => {
      // Only a new form (no record) carries defaults in the manifest.
      const value = (record as Record<string, unknown>)[field.key] ?? field.defaultValue;
      if (field.kind === "boolean") {
        return [field.key, value === true];
      }
      const text = value === null || value === undefined ? "" : String(value);
      return [field.key, field.kind === "date" ? text.slice(0, 10) : text];
    }),
  );
}

/** Kinds that have no empty value of their own, so a required one is checked before sending. */
export function isMissing(field: FormField, draft: Draft): boolean {
  return field.required && draft === "" && field.kind !== "text" && field.kind !== "textarea";
}

/** The JSON to submit: an empty optional field is null, dates stay `yyyy-MM-dd`. */
export function toBody(fields: readonly FormField[], drafts: Drafts, record: object): Record<string, string | number | boolean | null> {
  return Object.fromEntries(
    fields.map((field): [string, string | number | boolean | null] => {
      const draft = drafts[field.key] ?? "";
      if (typeof draft === "boolean") {
        // An optional yes/no that has no value and was not switched on stays without one.
        const unset = !field.required && !draft && (record as Record<string, unknown>)[field.key] === null;
        return [field.key, unset ? null : draft];
      }
      if (draft.trim() === "") {
        return [field.key, field.required ? draft : null];
      }
      return [field.key, field.kind === "number" || field.kind === "money" ? Number(draft) : draft];
    }),
  );
}
