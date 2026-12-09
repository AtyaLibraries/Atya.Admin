import { useEffect, useId, useState } from "react";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";
import { Panel } from "../ui/Panel";
import { toFormErrors, type FormErrors } from "../ui/formErrors";
import { changedValues, toDraft, type ProfileDraft, type ProfileField, type ProfileValues } from "./api";

interface ProfileFormProps {
  title: string;
  fields: ProfileField[];
  values: ProfileValues;
  /** True when the field can be changed here; others are shown read-only. */
  isEditable: (field: ProfileField) => boolean;
  /** Sends the changed keys only; resolves to the stored values afterwards. */
  onSave: (changed: ProfileValues) => Promise<ProfileValues>;
}

function FieldInput({ field, draft, disabled, error, onChange }: { field: ProfileField; draft: ProfileDraft; disabled: boolean; error?: string; onChange: (value: ProfileDraft) => void }) {
  const id = useId();
  const describedBy = [error ? `${id}-error` : null, field.description ? `${id}-desc` : null].filter(Boolean).join(" ") || undefined;
  const common = { id, disabled, "aria-invalid": error ? true : undefined, "aria-describedby": describedBy } as const;
  const messages = (
    <>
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

  if (field.type === "boolean") {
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

  let control;
  switch (field.type) {
    case "choice":
      control = (
        <select {...common} className="ar-input" value={String(draft)} onChange={(event) => onChange(event.target.value)}>
          {!field.required && <option value="">(none)</option>}
          {field.required && draft === "" && <option value="">Select…</option>}
          {(field.options ?? []).map((option) => (
            <option key={option} value={option}>
              {option}
            </option>
          ))}
        </select>
      );
      break;
    case "number":
      control = <input {...common} type="number" step="any" className="ar-input" min={field.min ?? undefined} max={field.max ?? undefined} value={String(draft)} onChange={(event) => onChange(event.target.value)} />;
      break;
    case "date":
      control = <input {...common} type="date" className="ar-input" value={String(draft)} onChange={(event) => onChange(event.target.value)} />;
      break;
    default:
      control = <input {...common} type="text" className="ar-input" maxLength={field.maxLength ?? undefined} value={String(draft)} onChange={(event) => onChange(event.target.value)} />;
  }

  return (
    <div className="ar-field">
      <label className="ar-field__label" htmlFor={id}>
        {field.label}
        {field.required && <span className="ar-field__required" aria-hidden="true"> *</span>}
      </label>
      {control}
      {messages}
    </div>
  );
}

/** Typed inputs for declared profile fields with a partial Save (changed keys only). */
export function ProfileForm({ title, fields, values, isEditable, onSave }: ProfileFormProps) {
  const [drafts, setDrafts] = useState<Record<string, ProfileDraft>>({});
  const [errors, setErrors] = useState<FormErrors>({ fields: {} });
  const [saving, setSaving] = useState(false);
  const [notice, setNotice] = useState(false);

  // Follow the stored values (first load, after a save).
  useEffect(() => {
    setDrafts(Object.fromEntries(fields.map((field) => [field.key, toDraft(field, values[field.key])])));
  }, [fields, values]);

  const editable = fields.filter(isEditable);
  const changed = changedValues(editable, drafts, values);
  const dirty = Object.keys(changed).length > 0;

  async function save() {
    setSaving(true);
    setErrors({ fields: {} });
    setNotice(false);
    try {
      await onSave(changed);
      setNotice(true);
    } catch (failure) {
      setErrors(toFormErrors(failure, fields.map((field) => field.key)));
    } finally {
      setSaving(false);
    }
  }

  return (
    <Panel title={title}>
      <form
        className="ar-form ar-narrow"
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          if (dirty && !saving) {
            void save();
          }
        }}
      >
        {notice && <Alert tone="success">Profile saved.</Alert>}
        {errors.general && <Alert tone="error" title="Could not save the profile">{errors.general}</Alert>}
        {fields.map((field) => (
          <FieldInput
            key={field.key}
            field={field}
            draft={drafts[field.key] ?? toDraft(field, values[field.key])}
            disabled={!isEditable(field) || saving}
            error={errors.fields[field.key]}
            onChange={(value) => {
              setDrafts((current) => ({ ...current, [field.key]: value }));
              setNotice(false);
            }}
          />
        ))}
        {editable.length > 0 && dirty && (
          <div className="ar-form__actions">
            <Button type="submit" variant="primary" loading={saving}>
              Save
            </Button>
          </div>
        )}
      </form>
    </Panel>
  );
}
