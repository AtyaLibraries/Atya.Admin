import { useCallback, useEffect, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { Link, useBlocker, useParams } from "react-router";
import { ArrowLeft, FileText, History, RotateCcw, Save, Send } from "lucide-react";
import { ApiError } from "../../api/client";
import { useAuth, useCan } from "../../auth/AuthContext";
import { Alert } from "../../ui/Alert";
import { Badge } from "../../ui/Badge";
import { Button } from "../../ui/Button";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { TextField } from "../../ui/Field";
import { EmptyState, Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { toFormErrors, type FormErrors } from "../../ui/formErrors";
import {
  getTemplate,
  getTemplateVersion,
  listTemplateVersions,
  previewTemplate,
  previewUrl,
  resetTemplate,
  saveTemplate,
  sendTemplateTest,
  type TemplateContent,
  type TemplateDetail,
  type TemplatePreview,
  type TemplateVersion,
  type TemplateVersionSummary,
} from "./api";
import { HtmlEditor, type HtmlEditorHandle } from "./HtmlEditor";
import "../access/access.css";
import "./email.css";

const FIELDS = ["subject", "html", "text"] as const;
const PREVIEW_DELAY = 600;
const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });
const noErrors: FormErrors = { fields: {} };

type Tab = "html" | "text";
type PreviewMode = "html" | "text";

export function TemplateEditorPage() {
  const { key = "" } = useParams();
  const canWrite = useCan("email.templates.write");
  const { session } = useAuth();
  const myEmail = session.status === "authenticated" ? session.user.email : "";

  const [detail, setDetail] = useState<TemplateDetail | null>(null);
  const [loadError, setLoadError] = useState<{ status: number; message: string } | null>(null);

  const [subject, setSubject] = useState("");
  const [html, setHtml] = useState("");
  const [text, setText] = useState("");
  const [tab, setTab] = useState<Tab>("html");

  const [errors, setErrors] = useState<FormErrors>(noErrors);
  const [notice, setNotice] = useState<string | null>(null);
  const [conflict, setConflict] = useState(false);
  const [saving, setSaving] = useState(false);
  const [actionError, setActionError] = useState<string | null>(null);

  const [preview, setPreview] = useState<TemplatePreview | null>(null);
  const [previewMode, setPreviewMode] = useState<PreviewMode>("html");

  const htmlEditor = useRef<HtmlEditorHandle>(null);
  const textArea = useRef<HTMLTextAreaElement>(null);

  const [confirmReset, setConfirmReset] = useState(false);
  const [resetting, setResetting] = useState(false);
  const [showDefault, setShowDefault] = useState(false);

  const [testTo, setTestTo] = useState(myEmail);
  const [testErrors, setTestErrors] = useState<FormErrors>(noErrors);
  const [testNotice, setTestNotice] = useState<string | null>(null);
  const [testing, setTesting] = useState(false);

  const [historyOpen, setHistoryOpen] = useState(false);
  const [versions, setVersions] = useState<TemplateVersionSummary[] | null>(null);
  const [versionsError, setVersionsError] = useState<string | null>(null);
  const [selected, setSelected] = useState<TemplateVersion | null>(null);
  const [selecting, setSelecting] = useState<number | null>(null);

  const apply = useCallback((loaded: TemplateDetail) => {
    setDetail(loaded);
    setSubject(loaded.current.subject);
    setHtml(loaded.current.html);
    setText(loaded.current.text);
    setConflict(false);
  }, []);

  const load = useCallback(async () => {
    try {
      apply(await getTemplate(key));
      setLoadError(null);
    } catch (failure) {
      setLoadError({ status: failure instanceof ApiError ? failure.status : 0, message: failure instanceof Error ? failure.message : "Unknown error" });
    }
  }, [key, apply]);

  useEffect(() => {
    setDetail(null);
    setLoadError(null);
    setErrors(noErrors);
    setNotice(null);
    void load();
  }, [load]);

  const dirty = detail !== null && (subject !== detail.current.subject || html !== detail.current.html || text !== detail.current.text);

  // Live preview: the draft is posted shortly after typing stops.
  const previewRun = useRef(0);
  useEffect(() => {
    if (!detail) return;
    const run = ++previewRun.current;
    const timer = window.setTimeout(() => {
      previewTemplate(key, { subject, html, text })
        .then((result) => {
          if (run !== previewRun.current) return;
          setPreview(result);
          setErrors((current) => (current.fields.subject || current.fields.html || current.fields.text || current.general ? noErrors : current));
        })
        .catch((failure: unknown) => {
          if (run !== previewRun.current) return;
          setErrors(toFormErrors(failure, FIELDS));
        });
    }, preview === null ? 0 : PREVIEW_DELAY);
    return () => window.clearTimeout(timer);
    // `preview` is deliberately not a dependency: it only decides the first, immediate request.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [detail, key, subject, html, text]);

  // Unsaved changes: warn on in-app navigation and on closing the tab.
  const blocker = useBlocker(dirty);
  useEffect(() => {
    if (!dirty) return;
    const handler = (event: BeforeUnloadEvent) => event.preventDefault();
    window.addEventListener("beforeunload", handler);
    return () => window.removeEventListener("beforeunload", handler);
  }, [dirty]);

  function describeFailure(failure: unknown): FormErrors {
    if (failure instanceof ApiError && failure.status === 409) {
      setConflict(true);
    }
    return toFormErrors(failure, FIELDS);
  }

  async function save(event?: FormEvent) {
    event?.preventDefault();
    if (!detail) return;
    setSaving(true);
    setErrors(noErrors);
    setNotice(null);
    setConflict(false);
    try {
      apply(await saveTemplate(key, { subject, html, text, version: detail.version }));
      setNotice("Template saved.");
    } catch (failure) {
      setErrors(describeFailure(failure));
    } finally {
      setSaving(false);
    }
  }

  async function reset() {
    if (!detail) return;
    setResetting(true);
    setActionError(null);
    setNotice(null);
    try {
      apply(await resetTemplate(key, detail.version));
      setErrors(noErrors);
      setNotice("Template reset to the default.");
    } catch (failure) {
      const form = describeFailure(failure);
      setActionError(form.general ?? "Something went wrong.");
    } finally {
      setResetting(false);
      setConfirmReset(false);
    }
  }

  async function sendTest(event: FormEvent) {
    event.preventDefault();
    setTesting(true);
    setTestErrors(noErrors);
    setTestNotice(null);
    try {
      await sendTemplateTest(key, { to: testTo.trim(), subject, html, text });
      setTestNotice(`Test email sent to ${testTo.trim()}.`);
    } catch (failure) {
      setTestErrors(toFormErrors(failure, ["to", ...FIELDS]));
    } finally {
      setTesting(false);
    }
  }

  function loadContent(content: TemplateContent) {
    setSubject(content.subject);
    setHtml(content.html);
    setText(content.text);
    setNotice(null);
  }

  async function openHistory() {
    setHistoryOpen(true);
    setSelected(null);
    setVersions(null);
    setVersionsError(null);
    try {
      setVersions((await listTemplateVersions(key)).items);
    } catch (failure) {
      setVersionsError(failure instanceof Error ? failure.message : "Unknown error");
    }
  }

  async function selectVersion(version: number) {
    setSelecting(version);
    try {
      setSelected(await getTemplateVersion(key, version));
    } catch (failure) {
      setVersionsError(failure instanceof Error ? failure.message : "Unknown error");
    } finally {
      setSelecting(null);
    }
  }

  function insertPlaceholder(name: string) {
    const token = `{{${name}}}`;
    if (tab === "html") {
      htmlEditor.current?.insertAtCursor(token);
      return;
    }
    const area = textArea.current;
    const start = area?.selectionStart ?? text.length;
    const end = area?.selectionEnd ?? text.length;
    setText(text.slice(0, start) + token + text.slice(end));
    window.requestAnimationFrame(() => {
      area?.focus();
      area?.setSelectionRange(start + token.length, start + token.length);
    });
  }

  function onTabKey(event: KeyboardEvent) {
    if (event.key === "ArrowRight" || event.key === "ArrowLeft") {
      event.preventDefault();
      const next: Tab = tab === "html" ? "text" : "html";
      setTab(next);
      window.requestAnimationFrame(() => document.getElementById(`mail-tab-${next}`)?.focus());
    }
  }

  if (loadError) {
    return (
      <div className="ar-page">
        <Panel>
          {loadError.status === 404 ? (
            <EmptyState icon={<FileText />} title="Template not found" action={<Link to="/email">Back to email</Link>}>
              This email template does not exist.
            </EmptyState>
          ) : (
            <div className="ar-stack">
              <Alert tone="error" title="Could not load the template">
                {loadError.message}
              </Alert>
              <div>
                <Button onClick={() => void load()}>Try again</Button>
              </div>
            </div>
          )}
        </Panel>
      </div>
    );
  }

  if (!detail) {
    return <Spinner label="Loading template" />;
  }

  const placeholderNames = [...detail.placeholders, ...detail.automaticPlaceholders.filter((p) => !detail.placeholders.includes(p))];
  const htmlErrorId = "mail-html-error";
  const textErrorId = "mail-text-error";

  return (
    <div className="ar-page">
      <header className="ar-header-row">
        <div className="ar-page__header">
          <p className="ar-page__overline">Email</p>
          <h1 className="ar-page__title">{detail.displayName}</h1>
          <p>
            <Link to="/email" className="ar-backlink">
              <ArrowLeft aria-hidden="true" /> Back to email
            </Link>
          </p>
          <p className="ar-muted">
            <code>{detail.key}</code>{" "}
            {detail.isCustomized ? (
              <>
                <Badge tone="info">Customised</Badge>{" "}
                {detail.updatedAt && (
                  <span>
                    Version {detail.version}, updated {dateFormat.format(new Date(detail.updatedAt))}
                    {detail.updatedBy ? ` by ${detail.updatedBy}` : ""}
                  </span>
                )}
              </>
            ) : (
              <Badge tone="neutral">Default</Badge>
            )}
          </p>
        </div>
        <div className="ar-form__actions">
          <Button icon={<FileText />} onClick={() => setShowDefault(true)}>
            View default
          </Button>
          <Button icon={<History />} onClick={() => void openHistory()}>
            History
          </Button>
          {canWrite && detail.isCustomized && (
            <Button icon={<RotateCcw />} onClick={() => setConfirmReset(true)}>
              Reset to default
            </Button>
          )}
        </div>
      </header>

      {notice && <Alert tone="success">{notice}</Alert>}
      {actionError && (
        <Alert tone="error" title="Could not reset the template">
          {actionError}
        </Alert>
      )}
      {conflict && (
        <Alert tone="warning" title="This template changed">
          <p>{errors.general ?? "Someone else changed this template. Reload and try again."}</p>
          <Button onClick={() => void load()}>Reload</Button>
        </Alert>
      )}
      {!canWrite && <Alert tone="info">You can view this template but not change it.</Alert>}
      {errors.general && !conflict && (
        <Alert tone="error" title="Could not save the template">
          {errors.general}
        </Alert>
      )}

      <div className="mail-editor">
        <form className="mail-editor__col" onSubmit={save} noValidate>
          <TextField label="Subject" autoComplete="off" required readOnly={!canWrite} value={subject} onChange={(e) => setSubject(e.target.value)} error={errors.fields.subject} />

          {canWrite && (
            <div className="ar-stack">
              <p className="ar-field__label" id="mail-placeholders-label">
                Insert placeholder into the {tab === "html" ? "HTML" : "plain text"}
              </p>
              <div className="mail-placeholders" role="group" aria-labelledby="mail-placeholders-label">
                {placeholderNames.map((name) => (
                  <Button key={name} onClick={() => insertPlaceholder(name)} aria-label={`Insert ${name} placeholder`}>
                    {`{{${name}}}`}
                  </Button>
                ))}
              </div>
            </div>
          )}

          <div className="mail-tabs" role="tablist" aria-label="Template body" onKeyDown={onTabKey}>
            <button type="button" role="tab" id="mail-tab-html" className="mail-tab" aria-selected={tab === "html"} aria-controls="mail-panel-html" tabIndex={tab === "html" ? 0 : -1} onClick={() => setTab("html")}>
              HTML
            </button>
            <button type="button" role="tab" id="mail-tab-text" className="mail-tab" aria-selected={tab === "text"} aria-controls="mail-panel-text" tabIndex={tab === "text" ? 0 : -1} onClick={() => setTab("text")}>
              Plain text
            </button>
          </div>

          <div role="tabpanel" id="mail-panel-html" aria-labelledby="mail-tab-html" hidden={tab !== "html"}>
            <HtmlEditor ref={htmlEditor} value={html} label="HTML body" readOnly={!canWrite} onChange={setHtml} describedBy={errors.fields.html ? htmlErrorId : undefined} invalid={!!errors.fields.html} />
            {errors.fields.html && (
              <p id={htmlErrorId} className="ar-field__error" role="alert">
                {errors.fields.html}
              </p>
            )}
          </div>
          <div role="tabpanel" id="mail-panel-text" aria-labelledby="mail-tab-text" hidden={tab !== "text"}>
            <textarea
              ref={textArea}
              className="ar-input mail-text"
              aria-label="Plain text body"
              aria-invalid={errors.fields.text ? true : undefined}
              aria-describedby={errors.fields.text ? textErrorId : undefined}
              readOnly={!canWrite}
              value={text}
              onChange={(e) => setText(e.target.value)}
            />
            {errors.fields.text && (
              <p id={textErrorId} className="ar-field__error" role="alert">
                {errors.fields.text}
              </p>
            )}
          </div>

          {canWrite && (
            <div className="ar-form__actions">
              <Button type="submit" variant="primary" icon={<Save />} loading={saving} disabled={!dirty}>
                Save
              </Button>
              {dirty && <span className="ar-muted">You have unsaved changes.</span>}
            </div>
          )}
        </form>

        <div className="mail-editor__col">
          <Panel
            title="Preview"
            actions={
              <div className="mail-tabs" role="group" aria-label="Preview format">
                <button type="button" className="mail-tab" aria-pressed={previewMode === "html"} onClick={() => setPreviewMode("html")}>
                  HTML
                </button>
                <button type="button" className="mail-tab" aria-pressed={previewMode === "text"} onClick={() => setPreviewMode("text")}>
                  Plain text
                </button>
              </div>
            }
          >
            <div className="ar-stack">
              <p aria-live="polite">
                <span className="ar-muted">Subject: </span>
                <strong>{preview?.subject ?? "…"}</strong>
              </p>
              {previewMode === "html" ? (
                preview ? (
                  <iframe className="mail-preview" title="Email preview" sandbox="" src={previewUrl(preview.previewId)} />
                ) : (
                  <Spinner label="Rendering preview" />
                )
              ) : (
                <pre className="mail-preview-text" tabIndex={0} aria-label="Plain text preview">
                  {preview?.text ?? ""}
                </pre>
              )}
              <p className="ar-muted">Shown with sample values.</p>
            </div>
          </Panel>

          {canWrite && (
            <Panel title="Send test">
              <form className="ar-form" onSubmit={sendTest} noValidate>
                {testNotice && <Alert tone="success">{testNotice}</Alert>}
                {testErrors.general && (
                  <Alert tone="error" title="Could not send the test email">
                    {testErrors.general}
                  </Alert>
                )}
                <TextField label="Send test to" type="email" autoComplete="off" required value={testTo} onChange={(e) => setTestTo(e.target.value)} error={testErrors.fields.to} helper="Sends the draft above, with sample values." />
                <div className="ar-form__actions">
                  <Button type="submit" icon={<Send />} loading={testing}>
                    Send test
                  </Button>
                </div>
              </form>
            </Panel>
          )}
        </div>
      </div>

      <ConfirmDialog
        open={confirmReset}
        title="Reset to the default?"
        confirmLabel="Reset to default"
        tone="danger"
        loading={resetting}
        onConfirm={() => void reset()}
        onCancel={() => setConfirmReset(false)}
      >
        Your customisation is replaced by the default template. It stays in the history.
      </ConfirmDialog>

      <ConfirmDialog
        open={showDefault}
        title="Default template"
        confirmLabel="Load default into editor"
        cancelLabel="Close"
        confirmDisabled={!canWrite}
        onConfirm={() => {
          loadContent(detail.default);
          setShowDefault(false);
        }}
        onCancel={() => setShowDefault(false)}
      >
        <ContentView content={detail.default} />
      </ConfirmDialog>

      <ConfirmDialog
        open={historyOpen}
        title="Version history"
        confirmLabel="Load into editor"
        cancelLabel="Close"
        confirmDisabled={!canWrite || selected === null}
        onConfirm={() => {
          if (selected) loadContent(selected);
          setHistoryOpen(false);
        }}
        onCancel={() => setHistoryOpen(false)}
      >
        <div className="ar-stack">
          {versionsError && <Alert tone="error">{versionsError}</Alert>}
          {versions === null && !versionsError ? (
            <Spinner label="Loading history" />
          ) : versions?.length === 0 ? (
            <p className="ar-muted">No versions yet. Every save is kept here.</p>
          ) : (
            <ul className="mail-versions">
              {versions?.map((v) => (
                <li key={v.version}>
                  <Button loading={selecting === v.version} onClick={() => void selectVersion(v.version)} aria-label={`View version ${v.version}`} aria-pressed={selected?.version === v.version}>
                    {`Version ${v.version}`}
                  </Button>{" "}
                  <span className="ar-muted">
                    {v.action === "reset" ? "Reset" : "Saved"} {dateFormat.format(new Date(v.changedAt))}
                    {v.changedBy ? ` by ${v.changedBy}` : ""}
                  </span>
                </li>
              ))}
            </ul>
          )}
          {selected && <ContentView content={selected} />}
        </div>
      </ConfirmDialog>

      <ConfirmDialog
        open={blocker.state === "blocked"}
        title="Leave without saving?"
        confirmLabel="Leave without saving"
        cancelLabel="Stay"
        tone="danger"
        onConfirm={() => blocker.state === "blocked" && blocker.proceed()}
        onCancel={() => blocker.state === "blocked" && blocker.reset()}
      >
        Your changes to this template are not saved and will be lost.
      </ConfirmDialog>
    </div>
  );
}

function ContentView({ content }: { content: TemplateContent }) {
  return (
    <div className="ar-stack">
      <p>
        <span className="ar-muted">Subject: </span>
        {content.subject}
      </p>
      <p className="ar-field__label">HTML</p>
      <pre className="mail-code-view" tabIndex={0} aria-label="HTML source">
        {content.html}
      </pre>
      <p className="ar-field__label">Plain text</p>
      <pre className="mail-code-view" tabIndex={0} aria-label="Plain text source">
        {content.text}
      </pre>
    </div>
  );
}
