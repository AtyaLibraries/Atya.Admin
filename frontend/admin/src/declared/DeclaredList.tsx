import { useEffect, useState } from "react";
import { useSearchParams } from "react-router";
import { api } from "../api/client";
import "../modules/access/access.css";
import type { ListSpec } from "../manifest/pages";
import { Button } from "../ui/Button";
import { DataTable, type DataColumn } from "../ui/DataTable";
import { Pagination } from "../ui/Pagination";
import { SearchInput } from "../ui/SearchInput";
import { ListFilter } from "./ListFilter";
import { listRequestQuery, readListState, writeListState, type ListState } from "./listState";
import { fillPath, type RouteParams } from "./templates";
import { Value } from "./Value";
import "./declared.css";

type Row = Record<string, unknown>;

interface PagedRows {
  items: Row[];
  pageNumber: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

interface DeclaredListProps {
  list: ListSpec;
  /** The list's endpoint with its placeholders already filled. */
  endpoint: string;
  /** Accessible name of the table and the search box. */
  name: string;
  params: RouteParams;
  /** The detail object around a section; its fields fill row links after the row's own. */
  parent?: object;
  /** Prefix of this list's query parameters in the page URL. */
  prefix?: string;
  /** Changing it loads the rows again. */
  refreshKey?: number;
}

/** A declared list: search, filters, sort and paging kept in the URL. */
export function DeclaredList({ list, endpoint, name, params, parent, prefix = "", refreshKey = 0 }: DeclaredListProps) {
  const [searchParams, setSearchParams] = useSearchParams();
  const state = readListState(searchParams, list, prefix);
  const request = `${endpoint}?${listRequestQuery(state)}`;

  const [data, setData] = useState<PagedRows | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [retry, setRetry] = useState(0);

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    setError(null);
    api<PagedRows>(request)
      .then((result) => !cancelled && setData(result))
      .catch((failure: unknown) => {
        if (!cancelled) {
          setData(null);
          setError(failure instanceof Error ? failure.message : "Unknown error");
        }
      })
      .finally(() => !cancelled && setLoading(false));
    return () => {
      cancelled = true;
    };
  }, [request, retry, refreshKey]);

  // Any change but paging starts again at the first page.
  const update = (patch: Partial<ListState>) => setSearchParams((current) => writeListState(current, list, prefix, { ...readListState(current, list, prefix), page: 1, ...patch }));

  const rows = data?.items ?? [];
  const rowHref = (row: Row) => (list.rowLink ? (fillPath(list.rowLink, params, row, parent) ?? undefined) : undefined);

  const columns = list.columns.map(
    (column, index): DataColumn<Row> => ({
      key: column.key,
      header: column.label,
      sortable: column.sortable,
      numeric: column.format.kind === "number" || column.format.kind === "money",
      // The first cell of a linked row is already the row's link, so it holds text only.
      render: (row) => <Value format={column.format} value={row[column.key]} record={row} sources={[params, row, parent]} plain={index === 0 && rowHref(row) !== undefined} />,
    }),
  );

  const filtered = state.search !== "" || Object.keys(state.filters).length > 0;
  const toolbar =
    list.search || list.filters.length > 0 ? (
      <div className="ar-filter">
        {list.search && <SearchInput label={`Search ${name}`} placeholder={list.search.placeholder ?? undefined} value={state.search} onSearch={(term) => update({ search: term })} />}
        {list.filters.map((filter) => (
          <ListFilter key={filter.key} filter={filter} values={state.filters} onChange={(parameter, value) => update({ filters: { ...state.filters, [parameter]: value } })} />
        ))}
      </div>
    ) : undefined;

  return (
    <DataTable
      caption={name}
      columns={columns}
      rows={rows}
      rowKey={(row) => String(row.id ?? rows.indexOf(row))}
      rowHref={list.rowLink ? rowHref : undefined}
      sort={state.sort ?? undefined}
      onSortChange={(key) => update({ sort: { key, dir: state.sort?.key === key && state.sort.dir === "asc" ? "desc" : "asc" } })}
      loading={loading}
      error={error}
      onRetry={() => setRetry((n) => n + 1)}
      toolbar={toolbar}
      empty={{
        title: filtered ? "Nothing matches your filters" : "Nothing here yet",
        action: filtered ? <Button onClick={() => update({ search: "", filters: {} })}>Clear filters</Button> : undefined,
      }}
      footer={
        data && data.totalCount > 0 && <Pagination page={data.pageNumber} totalPages={data.totalPages} totalCount={data.totalCount} noun={data.totalCount === 1 ? "item" : "items"} onPageChange={(page) => update({ page })} />
      }
    />
  );
}
