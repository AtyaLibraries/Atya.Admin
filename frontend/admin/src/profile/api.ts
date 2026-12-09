import { api } from "../api/client";

export type ProfileFieldType = "text" | "number" | "date" | "boolean" | "choice";

export interface ProfileField {
  key: string;
  label: string;
  type: ProfileFieldType;
  required: boolean;
  description: string | null;
  maxLength: number | null;
  min: number | null;
  max: number | null;
  options: string[] | null;
  editableBy: ("admin" | "user")[];
  showInList: boolean;
  order: number;
}

/** A stored value: text/choice string, number, `yyyy-MM-dd` string or boolean; null (or missing) means no value. */
export type ProfileValue = string | number | boolean | null;
export type ProfileValues = Record<string, ProfileValue>;

export interface UserProfile {
  values: ProfileValues;
}

export interface MyProfile extends UserProfile {
  fields: ProfileField[];
}

export const listProfileFields = () => api<ProfileField[]>("/users/profile-fields");
export const getUserProfile = (id: string) => api<UserProfile>(`/users/${encodeURIComponent(id)}/profile`);
export const putUserProfile = (id: string, values: ProfileValues) => api<UserProfile>(`/users/${encodeURIComponent(id)}/profile`, { method: "PUT", body: { values } });
export const getMyProfile = () => api<MyProfile>("/users/me/profile");
export const putMyProfile = (values: ProfileValues) => api<MyProfile>("/users/me/profile", { method: "PUT", body: { values } });

/** The editable draft of a field: booleans stay booleans, everything else is text. */
export type ProfileDraft = string | boolean;

export function toDraft(field: ProfileField, value: ProfileValue | undefined): ProfileDraft {
  if (field.type === "boolean") {
    return value === true;
  }
  return value === null || value === undefined ? "" : String(value);
}

/** The JSON value for a draft per the contract: blank is null; numbers are JSON numbers. */
export function fromDraft(field: ProfileField, draft: ProfileDraft): ProfileValue {
  if (typeof draft === "boolean") {
    return draft;
  }
  const text = draft.trim();
  if (text === "") {
    return null;
  }
  if (field.type === "number") {
    const number = Number(text);
    // A non-number is sent as text so the server answers with the field error.
    return Number.isFinite(number) ? number : text;
  }
  return field.type === "choice" ? draft : text;
}

/** The values of the drafts that differ from the stored ones (what a partial PUT sends). */
export function changedValues(fields: ProfileField[], drafts: Record<string, ProfileDraft>, stored: ProfileValues): ProfileValues {
  const changed: ProfileValues = {};
  for (const field of fields) {
    const draft = drafts[field.key];
    if (draft === undefined) {
      continue;
    }
    const next = fromDraft(field, draft);
    const before = field.type === "boolean" ? stored[field.key] === true : (stored[field.key] ?? null);
    if (next !== before) {
      changed[field.key] = next;
    }
  }
  return changed;
}

/** A display text of a value, for the list column. */
export function formatProfileValue(field: ProfileField, value: ProfileValue | undefined): string {
  if (value === null || value === undefined) {
    return "";
  }
  if (field.type === "boolean") {
    return value === true ? "Yes" : "No";
  }
  return String(value);
}
