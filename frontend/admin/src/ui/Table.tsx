import type { ReactNode } from "react";

export interface Column<T> {
  key: string;
  header: string;
  render: (row: T) => ReactNode;
  /** Right-aligned with tabular figures. */
  numeric?: boolean;
}

/** Arcline table.basic: uppercase muted headers, hairline row borders, tabular numbers. */
export function Table<T>({ columns, rows, rowKey, emptyText }: { columns: Column<T>[]; rows: T[]; rowKey: (row: T) => string; emptyText: string }) {
  if (rows.length === 0) {
    return <p className="ar-muted">{emptyText}</p>;
  }

  return (
    <div className="ar-table-wrap">
      <table className="ar-table">
        <thead>
          <tr>
            {columns.map((column) => (
              <th key={column.key} scope="col" className={column.numeric ? "ar-table__num" : undefined}>
                {column.header}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={rowKey(row)}>
              {columns.map((column) => (
                <td key={column.key} className={column.numeric ? "ar-table__num" : undefined}>
                  {column.render(row)}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
