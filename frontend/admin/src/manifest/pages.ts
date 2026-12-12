/** Pages a module declares in C#, as `GET /api/admin/manifest` returns them (Step 12 contract, section 3). */
export type Tone = "neutral" | "info" | "success" | "warning" | "danger";

export interface ValueFormat {
  kind: "text" | "number" | "money" | "date" | "dateTime" | "yesNo" | "badge" | "link" | "user";
  decimals?: number | null;
  currency?: string | null;
  tones?: Record<string, Tone> | null;
  route?: string | null;
  labelKey?: string | null;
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
  options?: string[] | null;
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
}

export interface ListPageSpec extends ListSpec {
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
}

export interface DetailSpec {
  endpoint: string;
  fields: PageField[];
  actions: PageAction[];
  edit: { route: string; permission: string } | null;
  sections: { title: string; list: ListSpec }[];
}

export interface FormField {
  key: string;
  label: string;
  kind: "text" | "textarea" | "number" | "money" | "date" | "boolean" | "choice";
  required: boolean;
  maxLength?: number | null;
  min?: number | null;
  max?: number | null;
  options?: string[] | null;
  description?: string | null;
  currency?: string | null;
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
  | (PageBase & { type: "list"; list: ListPageSpec })
  | (PageBase & { type: "detail"; detail: DetailSpec })
  | (PageBase & { type: "form"; form: FormSpec });
