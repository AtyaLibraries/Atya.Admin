# Step 8.6 — Email template editor: contract

Administrators customise any email template (subject, HTML, plain text) in a code editor with a live preview. The declared template stays the **default**; a customisation overrides it and can be reset. Two parallel pieces: **backend** (Email module) and **UI**.
Change this file only through the coordinator.

## Permission and safety

- New permission `email.templates.write` — "Edit email templates", `IsDangerous: true`. Reading uses `email.read`.
- Every saved version is kept (history) and audited (`email.templates.update`, `email.templates.reset`); the audit entry records which parts changed (`subject`, `html`, `text`) and the new version number — **not** the full HTML.
- **Placeholders**: a customisation may only use the template's declared placeholders plus the automatic `productName` and `recipientName`; unknown → field error. **Every declared placeholder must still appear in the HTML or the plain text** (so a reset link can't be removed) → field error `"The template must still use {{name}}."` on `html`.
- **Blocked content** (field error on `html`: `"This HTML contains content that is not allowed: {items}."`): `<script>`, `<iframe>`, `<object>`, `<embed>`, `<form>`, `<input>`, `<button>`, `<base>`, `<meta http-equiv>`, any `on*` attribute, `javascript:` / `vbscript:` / `data:` URLs in `href`/`src` (except `data:image/*` in `src`). Use the **HtmlSanitizer** package (mganss, MIT) or AngleSharp to detect them; reject, don't silently rewrite.
- Limits: subject 200 chars (single line), HTML 100,000 chars, text 20,000 chars, all required.

## Storage (schema `email`, migration **`AddTemplateOverrides`**)

- `template_overrides`: `key` text PK, `subject`, `html`, `text`, `version` int, `updated_at`, `updated_by_id` uuid, `updated_by_email`.
- `template_versions`: `id` bigint identity PK, `key` text (indexed), `version` int, `subject`, `html`, `text`, `action` text (`update` | `reset`), `changed_at`, `changed_by_id`, `changed_by_email`. A reset stores the version that was removed.
- Overrides for keys no longer declared are ignored. Rendering (worker) uses the override when present, else the declared default; cache invalidated on save/reset.

## API (`/api/admin/email/templates`)

| Method | Path | Permission | Body / query | Success |
|---|---|---|---|---|
| GET | `/` | `email.read` | — | existing list + `isCustomized`, `version`, `updatedAt`, `updatedBy` |
| GET | `/{key}` | `email.read` | — | `{ key, moduleId, displayName, placeholders, automaticPlaceholders: ["productName","recipientName"], default: { subject, html, text }, current: { subject, html, text }, isCustomized, version, updatedAt, updatedBy }` (`version` 0 = default) |
| PUT | `/{key}` | `email.templates.write` | `{ subject, html, text, version }` | 200 same shape as GET; stale version → 409 `"Someone else changed this template. Reload and try again."` |
| POST | `/{key}/reset` | `email.templates.write` | `{ version }` | 200 (back to default) |
| POST | `/{key}/preview` | `email.read` | `{ subject, html, text }` (draft) | 200 `{ subject, text, previewId }` — validation errors as for PUT; `previewId` is valid 5 minutes, for the caller only |
| GET | `/preview/{previewId}` | `email.read` | — | the rendered **HTML document** with sample values (see below) |
| POST | `/{key}/test` | `email.templates.write` | `{ to, subject, html, text }` (draft) | 202 — sends the draft rendered with sample values to `to`; audited `email.templates.test` |
| GET | `/{key}/versions` | `email.read` | `page`, `pageSize` | paged `{ version, action, changedAt, changedBy, subject }`, newest first |
| GET | `/{key}/versions/{version}` | `email.read` | — | `{ version, subject, html, text, action, changedAt, changedBy }` |

- Unknown key → 404. Keys contain dots: route `{key}` must accept them.
- **Sample values** for preview/test: `link` → `{base}/admin/preview-link`, `expiresAt`/`time` → now formatted, `inviterName`/`recipientName` → "Alex Example", `productName` → the setting, `ip` → `203.0.113.10`, `browser` → "Chrome on Windows", `state` → "turned on", `action` → "added", `name` → "Work laptop", anything else → `[name]`.
- **Preview document response** must render email HTML with inline styles but nothing active: override the platform security headers for this route only — `Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; img-src https: data:; font-src https: data:; frame-ancestors 'self'; sandbox`, `X-Frame-Options: SAMEORIGIN`, `Cache-Control: no-store`. Every other route keeps the strict policy (test both).

## UI (`frontend/admin/src/modules/email`)

- Email page → templates list gains "Customised" badge, updated by/at, and an **Edit** action (with `email.read`; editing controls need `email.templates.write`).
- **Template editor page** `/email/templates/:key`:
  - Left: Subject input; tabs **HTML** (code editor with HTML syntax highlighting, line numbers, search) and **Plain text** (textarea); a **placeholder bar** (declared + automatic, click inserts `{{name}}` at the cursor); validation errors under the editor.
  - Right: **live preview** in an `<iframe sandbox>` pointing at `/api/admin/email/templates/preview/{previewId}` (draft re-posted ~600 ms after typing stops), the rendered subject above it, and a toggle HTML / plain-text preview.
  - Actions: **Save** (when changed), **Reset to default** (ConfirmDialog, when customised), **Send test** (to field, default the signed-in user's email), **View default**, **History** dialog (versions list → view a version → **Load into editor**). 409 → Alert with Reload. Unsaved-changes warning when leaving the page.
  - Read-only (no editing controls) without `email.templates.write`.
- Code editor: **CodeMirror 6** (`codemirror`, `@codemirror/lang-html`, MIT) — the allowed new npm dependencies; must work under the strict CSP (no inline styles injected by the editor that the CSP blocks — verify, and use CodeMirror's CSP-friendly setup, e.g. `EditorView.cspNonce` is not available here, so choose a theme via CSS classes and check the console for CSP violations).

## Tests

- Backend: save/reset/history/409/404/403; every validation rule (unknown placeholder, missing declared placeholder, each blocked item, limits); rendering uses the override (Mailpit receives the customised subject/body) and falls back after reset; preview document headers vs normal API headers; audit entries without HTML; test send with a draft.
- E2E (add to `tests/Atya.Admin.E2E`): open a template, change the subject, see the preview update, save, reset; axe on the editor page; plus a **forgot-password** flow test (request → read the link from the capture/Mailpit → reset), which was missing.
