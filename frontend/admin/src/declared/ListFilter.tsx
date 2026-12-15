import { useEffect, useId, useState } from "react";
import type { PageFilter } from "../manifest/pages";

function DateFilter({ label, value, onChange }: { label: string; value: string; onChange: (value: string) => void }) {
  const id = useId();
  // Local state, so typing in the date box is not reset while the URL catches up.
  const [text, setText] = useState(value);
  useEffect(() => setText(value), [value]);
  return (
    <span className="ar-declared__date">
      <label className="ar-field__label" htmlFor={id}>
        {label}
      </label>
      <input
        id={id}
        type="date"
        className="ar-input"
        value={text}
        onChange={(event) => {
          setText(event.target.value);
          onChange(event.target.value);
        }}
      />
    </span>
  );
}

/** The control of one declared filter. `onChange` receives a query parameter value; "" clears it. */
export function ListFilter({ filter, values, onChange }: { filter: PageFilter; values: Record<string, string>; onChange: (name: string, value: string) => void }) {
  if (filter.kind === "dateRange") {
    return (
      <>
        <DateFilter label={`${filter.label} from`} value={values[`${filter.key}From`] ?? ""} onChange={(value) => onChange(`${filter.key}From`, value)} />
        <DateFilter label={`${filter.label} to`} value={values[`${filter.key}To`] ?? ""} onChange={(value) => onChange(`${filter.key}To`, value)} />
      </>
    );
  }

  const options = filter.kind === "boolean" ? [{ value: "true", label: "Yes" }, { value: "false", label: "No" }] : (filter.options ?? []);
  return (
    <select className="ar-input ar-filter__select" aria-label={filter.label} value={values[filter.key] ?? ""} onChange={(event) => onChange(filter.key, event.target.value)}>
      <option value="">{`${filter.label}: any`}</option>
      {options.map(({ value, label }) => (
        <option key={value} value={value}>
          {label}
        </option>
      ))}
    </select>
  );
}
