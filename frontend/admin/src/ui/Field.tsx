import { useId, type InputHTMLAttributes } from "react";

interface TextFieldProps extends Omit<InputHTMLAttributes<HTMLInputElement>, "id"> {
  label: string;
  error?: string;
  helper?: string;
}

/** Arcline input.text with field.label, field.helper and field.error. */
export function TextField({ label, error, helper, required, ...rest }: TextFieldProps) {
  const id = useId();
  const describedBy = error ? `${id}-error` : helper ? `${id}-helper` : undefined;
  return (
    <div className="ar-field">
      <label className="ar-field__label" htmlFor={id}>
        {label}
        {required && <span className="ar-field__required" aria-hidden="true"> *</span>}
      </label>
      <input
        id={id}
        className="ar-input"
        required={required}
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy}
        {...rest}
      />
      {error ? (
        <p id={`${id}-error`} className="ar-field__error">
          {error}
        </p>
      ) : (
        helper && (
          <p id={`${id}-helper`} className="ar-field__helper">
            {helper}
          </p>
        )
      )}
    </div>
  );
}

interface CheckboxProps extends Omit<InputHTMLAttributes<HTMLInputElement>, "id" | "type"> {
  label: string;
}

/** Arcline checkbox with an inline label. */
export function Checkbox({ label, ...rest }: CheckboxProps) {
  const id = useId();
  return (
    <div className="ar-checkbox">
      <input id={id} type="checkbox" className="ar-checkbox__input" {...rest} />
      <label htmlFor={id}>{label}</label>
    </div>
  );
}
