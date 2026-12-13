import { useEffect, useRef, useState, type FormEvent } from "react";
import { useBlocker, useLocation, useNavigate } from "react-router";
import { api, ApiError } from "../api/client";
import type { DeclaredPage, FormField } from "../manifest/pages";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";
import { ConfirmDialog } from "../ui/ConfirmDialog";
import type { FormErrors } from "../ui/formErrors";
import { Panel } from "../ui/Panel";
import { Spinner } from "../ui/Spinner";
import { FormInput } from "./FormInput";
import { isMissing, toBody, toDrafts, type Drafts } from "./formValues";
import { LoadFailed } from "./LoadFailed";
import { PageHeader, useParentLink } from "./PageHeader";
import { fillPath, fillText, type RouteParams } from "./templates";
import { useRecord, type LoadedRecord } from "./useRecord";

type FormPageProps = { page: Extract<DeclaredPage, { type: "form" }>; params: RouteParams };

/** A 400's messages go under their fields (names compared ignoring case); the rest goes into the alert. */
function serverErrors(failure: unknown, fields: readonly FormField[]): FormErrors {
  if (!(failure instanceof ApiError)) {
    return { fields: {}, general: failure instanceof Error ? failure.message : "Something went wrong." };
  }
  const errors: Record<string, string> = {};
  const other: string[] = [];
  for (const [key, messages] of Object.entries(failure.problem.errors ?? {})) {
    const field = fields.find((item) => item.key.toLowerCase() === key.toLowerCase());
    if (field) {
      errors[field.key] = messages.join(" ");
    } else {
      other.push(...messages);
    }
  }
  const explained = Object.keys(errors).length > 0 || other.length > 0;
  const detail = failure.problem.detail ?? (explained ? undefined : failure.message);
  return { fields: errors, general: [detail, ...other].filter(Boolean).join(" ") || undefined };
}

export function FormPage({ page, params }: FormPageProps) {
  // Without a load endpoint the form starts empty.
  return page.form.load === null ? <DeclaredForm page={page} params={params} record={{}} /> : <LoadedForm page={page} params={params} load={page.form.load} />;
}

function LoadedForm({ load, ...props }: FormPageProps & { load: string }) {
  const { record, error, reload } = useRecord(fillPath(load, props.params));
  if (error) {
    return <LoadFailed error={error} onRetry={reload} />;
  }
  return record ? <DeclaredForm {...props} record={record} /> : <Spinner label="Loading" />;
}

function DeclaredForm({ page, params, record }: FormPageProps & { record: LoadedRecord }) {
  const { form } = page;
  const navigate = useNavigate();
  const location = useLocation();
  const parent = useParentLink();
  const [initial, setInitial] = useState<Drafts>(() => toDrafts(form.fields, record));
  const [drafts, setDrafts] = useState<Drafts>(initial);
  const [errors, setErrors] = useState<FormErrors>({ fields: {} });
  const [saving, setSaving] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const formRef = useRef<HTMLFormElement>(null);

  const dirty = form.fields.some((field) => drafts[field.key] !== initial[field.key]);
  // Read by the blocker when navigating; a save clears it before the state has re-rendered.
  const unsaved = useRef(false);
  unsaved.current = dirty;

  // An ended session must still reach the login page.
  const blocker = useBlocker(({ currentLocation, nextLocation }) => unsaved.current && nextLocation.pathname !== currentLocation.pathname && nextLocation.pathname !== "/login");
  useEffect(() => {
    if (!dirty) return;
    const handler = (event: BeforeUnloadEvent) => event.preventDefault();
    window.addEventListener("beforeunload", handler);
    return () => window.removeEventListener("beforeunload", handler);
  }, [dirty]);

  // Move to the first field the server or the check rejected.
  useEffect(() => {
    formRef.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus();
  }, [errors]);

  /** Problems the browser knows before sending: unreadable numbers and dates, and empty required ones. */
  function inputErrors(): Record<string, string> {
    const found: Record<string, string> = {};
    for (const field of form.fields) {
      const input = formRef.current?.elements.namedItem(field.key);
      if (input instanceof HTMLInputElement && input.validity.badInput) {
        found[field.key] = field.kind === "date" ? "Enter a complete date." : "Enter a number.";
      } else if (isMissing(field, drafts[field.key] ?? "")) {
        found[field.key] = `${field.label} is required.`;
      }
    }
    return found;
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    setNotice(null);
    const invalid = inputErrors();
    if (Object.keys(invalid).length > 0) {
      setErrors({ fields: invalid });
      return;
    }
    const endpoint = fillPath(form.submit.endpoint, params, record);
    if (endpoint === null) {
      setErrors({ fields: {}, general: "The address to save to could not be built." });
      return;
    }

    setSaving(true);
    setErrors({ fields: {} });
    let response: unknown;
    try {
      response = await api<unknown>(endpoint, { method: form.submit.method, body: toBody(form.fields, drafts, record) });
    } catch (failure) {
      setErrors(serverErrors(failure, form.fields));
      return;
    } finally {
      setSaving(false);
    }

    unsaved.current = false;
    setInitial(drafts);
    if (form.afterSave === null) {
      setNotice("Saved.");
      return;
    }
    const to = fillPath(form.afterSave, params, typeof response === "object" ? response : null);
    if (to === null) {
      setErrors({ fields: {}, general: "Saved, but the address of the next page could not be built." });
    } else {
      setNotice("Saved.");
      navigate(to, { replace: true, state: { notice: "Saved." } });
    }
  }

  // "default" is the first entry of the history: there is no previous page to go back to.
  const cancel = () => (location.key === "default" ? navigate(parent?.to ?? "/") : navigate(-1));

  return (
    <div className="ar-page">
      <PageHeader moduleId={page.moduleId} title={fillText(page.title, params, record) ?? page.title} />

      <Panel>
        <form ref={formRef} className="ar-form ar-narrow" onSubmit={submit} noValidate>
          {notice && <Alert tone="success">{notice}</Alert>}
          {errors.general && (
            <Alert tone="error" title="Could not save">
              {errors.general}
            </Alert>
          )}
          {form.fields.map((field) => (
            <FormInput
              key={field.key}
              field={field}
              draft={drafts[field.key] ?? ""}
              disabled={saving}
              error={errors.fields[field.key]}
              onChange={(value) => {
                setDrafts((current) => ({ ...current, [field.key]: value }));
                setNotice(null);
              }}
            />
          ))}
          <div className="ar-form__actions">
            <Button type="submit" variant="primary" loading={saving}>
              Save
            </Button>
            <Button variant="ghost" disabled={saving} onClick={cancel}>
              Cancel
            </Button>
          </div>
        </form>
      </Panel>

      <ConfirmDialog
        open={blocker.state === "blocked"}
        title="Leave without saving?"
        confirmLabel="Discard changes"
        cancelLabel="Keep editing"
        tone="danger"
        onConfirm={() => blocker.proceed?.()}
        onCancel={() => blocker.reset?.()}
      >
        Your changes to this form are not saved.
      </ConfirmDialog>
    </div>
  );
}
