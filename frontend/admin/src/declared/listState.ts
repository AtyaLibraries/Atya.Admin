import type { ListSpec, PageFilter, SortSpec } from "../manifest/pages";

export const PAGE_SIZE = 20;

/** What a list shows, as kept in the URL query. */
export interface ListState {
  page: number;
  pageSize: number;
  search: string;
  /** Null = the server's order. */
  sort: SortSpec | null;
  /** By query parameter: the filter key, or `{key}From` / `{key}To` for a date range. */
  filters: Record<string, string>;
}

export function filterParameters(filter: PageFilter): string[] {
  return filter.kind === "dateRange" ? [`${filter.key}From`, `${filter.key}To`] : [filter.key];
}

function isValid(filter: PageFilter, value: string): boolean {
  switch (filter.kind) {
    case "choice":
      return (filter.options ?? []).some((option) => option.value === value);
    case "boolean":
      return value === "true" || value === "false";
    default:
      return /^\d{4}-\d{2}-\d{2}$/.test(value);
  }
}

/** Reads the list's state; anything the list does not declare is ignored. `prefix` keeps sections of one page apart. */
export function readListState(params: URLSearchParams, list: ListSpec, prefix: string): ListState {
  const get = (name: string) => params.get(prefix + name)?.trim() ?? "";
  const page = Number.parseInt(get("page"), 10);
  const pageSize = Number.parseInt(get("pageSize"), 10);

  const sortKey = get("sort");
  let sort = list.defaultSort;
  if (list.columns.some((column) => column.sortable && column.key === sortKey)) {
    sort = { key: sortKey, dir: get("dir") === "desc" ? "desc" : "asc" };
  }

  const filters: Record<string, string> = {};
  for (const filter of list.filters) {
    for (const name of filterParameters(filter)) {
      const value = get(name);
      if (value && isValid(filter, value)) {
        filters[name] = value;
      }
    }
  }

  return {
    page: page >= 1 ? page : 1,
    pageSize: pageSize >= 1 ? Math.min(pageSize, 100) : PAGE_SIZE,
    search: list.search ? get("search") : "",
    sort,
    filters,
  };
}

/** A copy of `params` with this list's state replaced; defaults are left out of the URL. */
export function writeListState(params: URLSearchParams, list: ListSpec, prefix: string, state: ListState): URLSearchParams {
  const out = new URLSearchParams(params);
  for (const name of ["page", "pageSize", "search", "sort", "dir", ...list.filters.flatMap(filterParameters)]) {
    out.delete(prefix + name);
  }

  if (state.page > 1) out.set(prefix + "page", String(state.page));
  if (state.pageSize !== PAGE_SIZE) out.set(prefix + "pageSize", String(state.pageSize));
  if (state.search) out.set(prefix + "search", state.search);
  if (state.sort && (state.sort.key !== list.defaultSort?.key || state.sort.dir !== list.defaultSort.dir)) {
    out.set(prefix + "sort", state.sort.key);
    out.set(prefix + "dir", state.sort.dir);
  }
  for (const [name, value] of Object.entries(state.filters)) {
    if (value) out.set(prefix + name, value);
  }
  return out;
}

/** The query string of the list request. */
export function listRequestQuery(state: ListState): string {
  const query = new URLSearchParams({ page: String(state.page), pageSize: String(state.pageSize), ...state.filters });
  if (state.search) query.set("search", state.search);
  if (state.sort) {
    query.set("sort", state.sort.key);
    query.set("dir", state.sort.dir);
  }
  return query.toString();
}
