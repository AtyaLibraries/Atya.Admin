import { useId } from "react";
import "../modules/settings/settings.css";
import type { FormField } from "../manifest/pages";
import type { Draft } from "./formValues";
import { UserInput } from "./UserInput";
import "./declared.css";

interface FormInputProps {
  field: FormField;
  draft: Draft;
  disabled: boolean;
  error?: string;
  onChange: (value: Draft) => void;
}

/** One form input by field kind, with its description and error. */
export function FormInput({ field, draft, disabled, error, onChange }: FormInputProps) {
  const id = useId();
  const describedBy = [error ? `${id}-error` : null, field.currency ? `${id}-currency` : null, field.description ? `${id}-desc` : null].filter(Boolean).join(" ") || undefined;
  const common = { id, name: field.key, disabled, "aria-invalid": error ? true : undefined, "aria-describedby": describedBy } as const;
  const messages = (
    <>
      {field.currency && (
        <p id={`${id}-currency`} className="ar-field__helper">
          Amount in {field.currency}
        </p>
      )}
      {field.description && (
        <p id={`${id}-desc`} className="ar-field__helper">
          {field.description}
        </p>
      )}
      {error && (
        <p id={`${id}-error`} className="ar-field__error">
          {error}
        </p>
      )}
    </>
  );

  if (field.kind === "boolean") {
    return (
      <div className="ar-field">
        <label className="ar-switch" htmlFor={id}>
          <input {...common} type="checkbox" role="switch" className="ar-switch__input" checked={draft === true} onChange={(event) => onChange(event.target.checked)} />
          <span className="ar-switch__track" aria-hidden="true" />
          <span>{field.label}</span>
        </label>
        {messages}
      </div>
    );
  }

  const value = String(draft);
  const text = { ...common, required: field.required, value, onChange: (event: { target: { value: string } }) => onChange(event.target.value) };
  let control;
  switch (field.kind) {
    case "user":
      control = <UserInput {...common} required={field.required} permission={field.userPermission ?? null} value={value} onChange={onChange} />;
      break;
    case "choice": {
      const options = field.options ?? [];
      control = (
        <select {...text} className="ar-input">
          {!field.required && <option value="">(none)</option>}
          {field.required && value === "" && <option value="">Select…</option>}
          {/* A stored value that is no longer an option stays selectable, so saving does not change it silently. */}
          {(value === "" || options.some((option) => option.value === value) ? options : [{ value, label: value }, ...options]).map((option) => (
            <option key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
        </select>
      );
      break;
    }
    case "textarea":
      control = <textarea {...text} className="ar-input ar-declared__textarea" rows={4} maxLength={field.maxLength ?? undefined} />;
      break;
    case "number":
    case "money":
      control = <input {...text} type="number" step="any" className="ar-input" min={field.min ?? undefined} max={field.max ?? undefined} />;
      break;
    case "date":
      control = <input {...text} type="date" className="ar-input" />;
      break;
    default:
      control = <input {...text} type="text" className="ar-input" autoComplete="off" maxLength={field.maxLength ?? undefined} />;
  }

  return (
    <div className="ar-field">
      <label className="ar-field__label" htmlFor={id}>
        {field.label}
        {field.required && (
          <span className="ar-field__required" aria-hidden="true">
            {" "}
            *
          </span>
        )}
      </label>
      {control}
      {messages}
    </div>
  );
}
