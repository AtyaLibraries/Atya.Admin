/** Pages a module declares in C#, as `GET /api/admin/manifest` returns them (Step 12 contract, section 3). */
export type Tone = "neutral" | "info" | "success" | "warning" | "danger";

export interface ValueFormat {
  kind: "text" | "number" | "money" | "date" | "dateTime" | "yesNo" | "badge" | "link" | "user" | "template";
  decimals?: number | null;
  currency?: string | null;
  tones?: Record<string, Tone> | null;
  route?: string | null;
  labelKey?: string | null;
  /** Badge: the label of each value. */
  options?: Choice[] | null;
  /** Template: text with `{name}` placeholders. */
  template?: string | null;
}

/** A value and the text shown for it; the value is what is sent. */
export interface Choice {
  value: string;
  label: string;
}

export interface PageColumn {
  key: string;
  label: string;
  sortable: boolean;
  format: ValueFormat;
}

export interface PageFilter {
  key: string;
  label: string;
  kind: "choice" | "boolean" | "dateRange";
  options?: Choice[] | null;
}

export interface SortSpec {
  key: string;
  dir: "asc" | "desc";
}

/** A list, either a whole page or a section of a detail page. */
export interface ListSpec {
  endpoint: string;
  columns: PageColumn[];
  search: { placeholder?: string | null } | null;
  filters: PageFilter[];
  defaultSort: SortSpec | null;
  rowLink: string | null;
  /** The "new" button of a list page or a section. */
  create: { label: string; route: string; permission: string } | null;
}

export interface PageField {
  key: string;
  label: string;
  format: ValueFormat;
}

export interface PageAction {
  label: string;
  method: string;
  endpoint: string;
  permission: string;
  confirm: string | null;
  dangerous: boolean;
  after: { kind: "reload" } | { kind: "route"; route: string };
  /** A boolean property of the object; the button shows only when it is true. */
  visibleWhen?: string | null;
}

export interface PageLink {
  label: string;
  route: string;
  permission: string;
  visibleWhen?: string | null;
}

export interface DetailSpec {
  endpoint: string;
  fields: PageField[];
  actions: PageAction[];
  edit: { route: string; permission: string } | null;
  sections: { title: string; list: ListSpec }[];
  links: PageLink[];
}

export interface FormField {
  key: string;
  label: string;
  kind: "text" | "textarea" | "number" | "money" | "date" | "boolean" | "choice" | "user";
  required: boolean;
  maxLength?: number | null;
  min?: number | null;
  max?: number | null;
  options?: Choice[] | null;
  description?: string | null;
  currency?: string | null;
  /** The starting value of a new form. */
  defaultValue?: string | number | boolean | null;
  /** User: only users holding this permission are offered. */
  userPermission?: string | null;
}

export interface FormSpec {
  load: string | null;
  submit: { method: string; endpoint: string };
  fields: FormField[];
  afterSave: string | null;
}

interface PageBase {
  id: string;
  moduleId: string;
  /** Admin route with `{name}` placeholders, one segment each. */
  route: string;
  title: string;
  permission: string;
}

export type DeclaredPage =
  | (PageBase & { type: "list"; list: ListSpec })
  | (PageBase & { type: "detail"; detail: DetailSpec })
  | (PageBase & { type: "form"; form: FormSpec });
