import { useEffect, useId, useState } from "react";
import { History, RotateCcw } from "lucide-react";
import { ApiError } from "../../api/client";
import { Alert } from "../../ui/Alert";
import { Badge } from "../../ui/Badge";
import { Button } from "../../ui/Button";
import { toFormErrors } from "../../ui/formErrors";
import { putSetting, resetSetting, type Setting, type SettingValue } from "./api";
import { formatDate } from "./format";
import "./settings.css";

interface SettingRowProps {
  setting: Setting;
  onChanged: (setting: Setting) => void;
  onReload: () => void;
  onHistory: (setting: Setting) => void;
}

/** The editable text of a stored value. */
function toDraft(value: SettingValue): string | boolean {
  if (typeof value === "boolean") {
    return value;
  }
  return value === null ? "" : String(value);
}

/** The value to send for a draft. Whitespace is trimmed (as the server does); an empty optional value is null. */
function fromDraft(setting: Setting, draft: string | boolean): SettingValue {
  if (typeof draft === "boolean") {
    return draft;
  }
  const text = setting.type === "text" ? draft : draft.trim();
  if (text.trim() === "" && !setting.required && setting.type !== "choice") {
    return null;
  }
  if (setting.type === "integer" && /^-?\d+$/.test(text.trim())) {
    return Number(text.trim());
  }
  return text;
}

export function SettingRow({ setting, onChanged, onReload, onHistory }: SettingRowProps) {
  const id = useId();
  const [draft, setDraft] = useState<string | boolean>(toDraft(setting.value));
  const [busy, setBusy] = useState<"save" | "reset" | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [general, setGeneral] = useState<string | null>(null);
  const [conflict, setConflict] = useState(false);
  const [saved, setSaved] = useState<string | null>(null);

  // Follow the stored value when it changes (after a save, reset or reload).
  useEffect(() => setDraft(toDraft(setting.value)), [setting.value, setting.version]);

  const readOnly = !setting.canEdit;
  const dirty = fromDraft(setting, draft) !== setting.value;
  const describedBy = [error ? `${id}-error` : null, setting.description ? `${id}-desc` : null].filter(Boolean).join(" ") || undefined;

  async function run(kind: "save" | "reset") {
    setBusy(kind);
    setError(null);
    setGeneral(null);
    setConflict(false);
    setSaved(null);
    try {
      const updated = kind === "save" ? await putSetting(setting.key, fromDraft(setting, draft), setting.version) : await resetSetting(setting.key, setting.version);
      onChanged(updated);
      setDraft(toDraft(updated.value));
      setSaved(kind === "save" ? "Saved." : "Reset to default.");
    } catch (failure) {
      if (failure instanceof ApiError && failure.status === 409) {
        setConflict(true);
      } else {
        const errors = toFormErrors(failure, ["value"]);
        setError(errors.fields.value ?? null);
        setGeneral(errors.general ?? null);
      }
    } finally {
      setBusy(null);
    }
  }

  const common = {
    id,
    disabled: readOnly || busy !== null,
    "aria-invalid": error ? true : undefined,
    "aria-describedby": describedBy,
  } as const;
  const onText = (value: string) => {
    setDraft(value);
    setSaved(null);
  };

  let control;
  switch (setting.type) {
    case "boolean":
      control = (
        <label className="ar-switch" htmlFor={id}>
          <input
            {...common}
            type="checkbox"
            role="switch"
            className="ar-switch__input"
            checked={draft === true}
            onChange={(event) => {
              setDraft(event.target.checked);
              setSaved(null);
            }}
          />
          <span className="ar-switch__track" aria-hidden="true" />
          <span>{draft === true ? "On" : "Off"}</span>
        </label>
      );
      break;
    case "text":
      control = <textarea {...common} className="ar-input ar-setting__control ar-setting__textarea" rows={4} maxLength={setting.maxLength ?? undefined} value={String(draft)} onChange={(event) => onText(event.target.value)} />;
      break;
    case "integer":
      control = <input {...common} type="number" step={1} className="ar-input ar-setting__control" min={setting.min ?? undefined} max={setting.max ?? undefined} value={String(draft)} onChange={(event) => onText(event.target.value)} />;
      break;
    case "choice":
      control = (
        <select {...common} className="ar-input ar-setting__control" value={String(draft)} onChange={(event) => onText(event.target.value)}>
          {!setting.required && <option value="">(none)</option>}
          {(setting.options ?? []).map((option) => (
            <option key={option} value={option}>
              {option}
            </option>
          ))}
        </select>
      );
      break;
    default:
      control = <input {...common} type="text" className="ar-input ar-setting__control" maxLength={setting.maxLength ?? undefined} value={String(draft)} onChange={(event) => onText(event.target.value)} />;
  }

  return (
    <div className="ar-setting" role="group" aria-label={setting.displayName}>
      <div className="ar-field">
        <label className="ar-field__label" htmlFor={id}>
          {setting.displayName}
        </label>
        {setting.description && (
          <p id={`${id}-desc`} className="ar-field__helper">
            {setting.description}
          </p>
        )}
        {control}
        {error && (
          <p id={`${id}-error`} className="ar-field__error">
            {error}
          </p>
        )}
      </div>

      {general && <Alert tone="error">{general}</Alert>}
      {conflict && (
        <Alert tone="warning" title="Someone else changed this setting.">
          Reload and try again.
          <div className="ar-setting__alert-actions">
            <Button onClick={onReload}>Reload</Button>
          </div>
        </Alert>
      )}

      <div className="ar-setting__meta">
        {setting.isDefault ? <Badge tone="neutral">Default</Badge> : <span>Changed by {setting.updatedBy ?? "unknown"}{setting.updatedAt && ` · ${formatDate(setting.updatedAt)}`}</span>}
        <code className="ar-setting__key">{setting.key}</code>
      </div>

      <div className="ar-setting__actions">
        {setting.canEdit && (
          <Button variant="primary" disabled={!dirty || busy === "reset"} loading={busy === "save"} onClick={() => void run("save")}>
            Save
          </Button>
        )}
        {setting.canEdit && !setting.isDefault && (
          <Button icon={<RotateCcw aria-hidden="true" />} disabled={busy === "save"} loading={busy === "reset"} onClick={() => void run("reset")}>
            Reset to default
          </Button>
        )}
        <Button variant="ghost" icon={<History aria-hidden="true" />} onClick={() => onHistory(setting)}>
          History
        </Button>
        <span className="ar-setting__ok" role="status">
          {saved}
        </span>
      </div>
    </div>
  );
}
