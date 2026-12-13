import type { ReactNode } from "react";
import { Link, useNavigate } from "react-router";
import { ArrowDown, ArrowUp, ArrowUpDown, SearchX } from "lucide-react";
import { Alert } from "./Alert";
import { Button } from "./Button";
import { EmptyState } from "./Panel";
import { Spinner } from "./Spinner";

export interface DataColumn<T> {
  key: string;
  header: string;
  render: (row: T) => ReactNode;
  numeric?: boolean;
  /** Makes the header a sort button. The value passed to `onSortChange` is `sortKey ?? key`. */
  sortable?: boolean;
  sortKey?: string;
}

export interface SortState {
  key: string;
  dir: "asc" | "desc";
}

interface DataTableProps<T> {
  columns: DataColumn<T>[];
  rows: T[];
  rowKey: (row: T) => string;
  /** Accessible name of the table. */
  caption: string;
  sort?: SortState;
  onSortChange?: (key: string) => void;
  loading?: boolean;
  /** Message of a failed load; shows an error alert with a retry button. */
  error?: string | null;
  onRetry?: () => void;
  /** Shown when there are no rows. */
  empty?: { title: string; message?: string; action?: ReactNode };
  /** Search box and actions above the table. */
  toolbar?: ReactNode;
  /** Makes each row a link: the first cell becomes an anchor, and a click anywhere on the row follows it. */
  rowHref?: (row: T) => string | undefined;
  /** Rendered under the table (typically <Pagination>). */
  footer?: ReactNode;
}

function ariaSort(active: boolean, dir: "asc" | "desc"): "ascending" | "descending" | "none" {
  return active ? (dir === "asc" ? "ascending" : "descending") : "none";
}

/** Generic Arcline data table with sortable headers, toolbar slot and loading / empty / error states. */
export function DataTable<T>({ columns, rows, rowKey, caption, sort, onSortChange, loading, error, onRetry, empty, toolbar, rowHref, footer }: DataTableProps<T>) {
  const navigate = useNavigate();

  let body: ReactNode;
  if (error) {
    body = (
      <div className="ar-stack">
        <Alert tone="error" title="Could not load data">
          {error}
        </Alert>
        {onRetry && (
          <div>
            <Button onClick={onRetry}>Try again</Button>
          </div>
        )}
      </div>
    );
  } else if (loading && rows.length === 0) {
    body = <Spinner label="Loading" />;
  } else if (rows.length === 0) {
    body = <EmptyState icon={<SearchX />} title={empty?.title ?? "Nothing to show"} action={empty?.action}>{empty?.message}</EmptyState>;
  } else {
    body = (
      <div className="ar-table-wrap" aria-busy={loading || undefined}>
        <table className={`ar-table${loading ? " ar-table--loading" : ""}`}>
          <caption className="ar-visually-hidden">{caption}</caption>
          <thead>
            <tr>
              {columns.map((column) => {
                const id = column.sortKey ?? column.key;
                const active = sort?.key === id;
                const className = column.numeric ? "ar-table__num" : undefined;
                if (!column.sortable || !onSortChange) {
                  return (
                    <th key={column.key} scope="col" className={className}>
                      {column.header}
                    </th>
                  );
                }
                const Icon = active ? (sort.dir === "asc" ? ArrowUp : ArrowDown) : ArrowUpDown;
                return (
                  <th key={column.key} scope="col" className={className} aria-sort={ariaSort(active, sort?.dir ?? "asc")}>
                    <button type="button" className="ar-table__sort" onClick={() => onSortChange(id)}>
                      {column.header}
                      <Icon aria-hidden="true" />
                    </button>
                  </th>
                );
              })}
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => {
              const href = rowHref?.(row);
              return (
                <tr
                  key={rowKey(row)}
                  className={href ? "ar-table__row--link" : undefined}
                  onClick={href ? (event) => { if (!(event.target as HTMLElement).closest("a,button")) navigate(href); } : undefined}
                >
                  {columns.map((column, index) => (
                    <td key={column.key} className={column.numeric ? "ar-table__num" : undefined}>
                      {href && index === 0 ? <Link to={href}>{column.render(row)}</Link> : column.render(row)}
                    </td>
                  ))}
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    );
  }

  return (
    <div className="ar-datatable">
      {toolbar && <div className="ar-datatable__toolbar">{toolbar}</div>}
      {body}
      {footer && !error && <div className="ar-datatable__footer">{footer}</div>}
    </div>
  );
}
