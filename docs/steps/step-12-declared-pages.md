# Step 12 — Your own admin pages (declared in C#): contract

Approved design: [docs/design/step-12-own-admin-pages.md](../design/step-12-own-admin-pages.md) (option C). A module **declares** list, detail and form pages in `Contribute`, and the admin UI draws them with its own components. No module code runs in the browser.
Two parallel pieces: **backend** (declarations, startup checks, manifest, demo module, fresh-app proof) and **UI** (generic renderer, e2e).
Change this file only through the coordinator.

## 1. C# API (core, `src/Atya.Admin.AspNetCore/Modules`)

```csharp
public interface IAdminContributions { ...; void Page(AdminPageDefinition definition); }
public static class AdminPageContributionsExtensions { public static void Page(this IAdminContributions c, IAdminPageBuilder builder); } // calls builder.Build()
public interface IAdminPageBuilder { AdminPageDefinition Build(); }

public static class AdminPage
{
    public static ListPageBuilder<TRow>   List<TRow>(string id, string route, string title, string permission);
    public static DetailPageBuilder<T>    Detail<T>(string id, string route, string title, string permission);   // title may use {field}
    public static FormPageBuilder<TInput> Form<TInput>(string id, string route, string title, string permission);
}
```

Builders are fluent and typed: every column, field, filter and sort key is chosen with an expression (`o => o.Total`). The key is the **JSON name** of the property: `JsonNamingPolicy.CamelCase`, unless `[JsonPropertyName]` overrides it. Nested properties are not allowed.

- **`ListPageBuilder<TRow>`**
  - `.From(endpoint)`
  - `.Column(expr, label, format?, sortable: true)`
  - `.Search(placeholder?)`
  - `.Filter(expr, label, options?)`: a Choice filter for strings with options, a yes/no filter for `bool`, a date range for `DateOnly`/`DateTimeOffset`.
  - `.DefaultSort(expr, descending?)`
  - `.RowLink(routeTemplate)`
  - `.Create(label, route, permission)`
- **`DetailPageBuilder<T>`**
  - `.From(endpoint)`
  - `.Field(expr, label, format?)`
  - `.Action(label, method, endpoint, permission, confirm?, dangerous?, after?)`, where `after` is `AfterAction.Reload` (the default) or `AfterAction.GoTo(route)`.
  - `.Edit(route, permission)`
  - `.Section(title, IListSectionBuilder)`: a related list, built with `ListSection.Of<TRow>().From(...)...` and the same column, filter and sort calls as a list page.
- **`FormPageBuilder<TInput>`**
  - `.Load(endpoint)` (optional)
  - `.Submit(method, endpoint)`, with method `POST` or `PUT`
  - `.Field(expr, label, required?, maxLength?, min?, max?, options?, multiline?, description?)`
  - `.AfterSave(routeTemplate)`

**`ValueFormat`**
- `Text()` is the default for strings.
- `Number(decimals?)` is the default for integers and decimals.
- `Money(currency)`
- `Date()` is the default for `DateOnly`.
- `DateTime()` is the default for `DateTimeOffset` and `DateTime`.
- `YesNo()` is the default for `bool`.
- `Badge(params (string Value, Tone Tone)[])`, with `Tone` being Neutral, Info, Success, Warning or Danger.
- `Link(routeTemplate)` shows the value as the link text.
- `User(labelExpr?)`: the value is a user id, linked to `/users/{id}` and labelled with the given property or the id.

**Form field kind:** the default comes from the property type.
- `string` is text, or a long text box with `multiline`.
- `int`/`long` is a number.
- `decimal` is a number, or money with a currency.
- `DateOnly` is a date.
- `bool` is yes/no.
- Any type with `options` is a choice.
- Nullable types are optional unless marked `required`.

## 2. Templates and endpoints

- **Endpoints** are written relative to the module's API group: `"/"`, `"/{id}"`, `"/{id}/archive"`. The manifest turns them into paths relative to `/api/admin`, such as `/products/{id}`, because that is what the UI `api()` client takes.
- **Templates** use `{name}`. In a page **route** they are route parameters (`/products/{id}`). In endpoints, `rowLink`, the `Link` format, the detail title, `after` and `afterSave`, a placeholder resolves from the route parameters first, then from the fields of the loaded object or row; for `afterSave`, from the JSON response body. Values are URL-encoded in paths, and text is never treated as HTML.

## 3. Manifest (`GET /api/admin/manifest`)

It gains `pages` in declaration order. All declared pages are listed, so the UI can show "No access" instead of "Not found". Navigation is still filtered as today.

```jsonc
{
  "id": "products.list", "moduleId": "products", "route": "/products", "title": "Products",
  "permission": "products.read", "type": "list",
  "list": {
    "endpoint": "/products",
    "columns": [{ "key": "name", "label": "Name", "sortable": true, "format": { "kind": "text" } },
                { "key": "price", "label": "Price", "sortable": true, "format": { "kind": "money", "currency": "EUR" } },
                { "key": "status", "label": "Status", "sortable": false,
                  "format": { "kind": "badge", "tones": { "active": "success", "archived": "neutral" } } }],
    "search": { "placeholder": "Search products" },          // null when off
    "filters": [{ "key": "status", "label": "Status", "kind": "choice", "options": ["draft", "active", "archived"] },
                { "key": "featured", "label": "Featured", "kind": "boolean" },
                { "key": "releasedOn", "label": "Released", "kind": "dateRange" }],
    "defaultSort": { "key": "name", "dir": "asc" },          // null = server order
    "rowLink": "/products/{id}",                             // null when none
    "create": { "label": "New product", "route": "/products/new", "permission": "products.write" } // null when none
  },
  "detail": null, "form": null
}
```

- **`detail`**:

  ```
  { endpoint, fields: [{ key, label, format }],
    actions: [{ label, method, endpoint, permission, confirm, dangerous, after: { kind: "reload" } | { kind: "route", route } }],
    edit: { route, permission } | null,
    sections: [{ title, list: <list object as above, without create> }] }
  ```

- **`form`**:

  ```
  { load: endpoint | null, submit: { method, endpoint },
    fields: [{ key, label, kind, required, maxLength, min, max, options, description, currency }],
    afterSave }
  ```

  `kind` is one of `text`, `textarea`, `number`, `money`, `date`, `boolean`, `choice`.

- **Format kinds:** `text`, `number` (`decimals`), `money` (`currency`), `date`, `dateTime`, `yesNo`, `badge` (`tones`), `link` (`route`), `user` (`labelKey`). Unused properties are null.

## 4. Data contract between the UI and a module's endpoints

- **List:** `GET endpoint?page=&pageSize=&search=&sort=&dir=asc|desc&{filterKey}=…` returns `{ items, pageNumber, pageSize, totalCount, totalPages }`.
  - A choice filter sends the chosen value.
  - A boolean filter sends `true`/`false`.
  - A date range sends `{key}From` and `{key}To` as `yyyy-MM-dd`.
  - A section list adds nothing extra: its endpoint template already holds the parent id.
- **Detail:** `GET endpoint` returns one object. A 404 shows "Not found" with a link back.
- **Form:** `load` GET returns the object. Submit sends the field values as JSON, with dates as `yyyy-MM-dd` and an empty optional field as `null`.
  - 2xx goes to `afterSave`.
  - 400 with `errors` shows each error under the matching field (keys compared case-insensitively). Unknown keys and `detail` show in an alert.
  - 409 or 403 shows an alert.
- **Action:** sends the method to the endpoint with no body. 2xx then follows `after`; an error shows an alert with `detail`.

## 5. Startup checks (new codes; add them to the README table)

| Code | When |
|---|---|
| **ADM0020** | Page id malformed (`{moduleId}.{name}`, lowercase kebab segments), duplicated, or route duplicated |
| **ADM0021** | Invalid page definition. This covers:<br>• route not starting with `/`, or with a bad template;<br>• route clashing with a built-in UI route. The reserved first segments are `account`, `login`, `forgot-password`, `reset-password`, `accept-invite`, `confirm-email`, `users`, `roles`, `settings`, `audit`, `email`, `system`, `security-report`, and the empty route `/`;<br>• permission (page, action, create, edit) not declared;<br>• empty title or label;<br>• list without columns, or form without fields;<br>• format not fitting the property type;<br>• a choice without options;<br>• an endpoint or template placeholder that can't be resolved: endpoint placeholders must be route parameters, except in sections and row links, where they may be row or parent fields;<br>• `Money` without a 3-letter currency |
| **ADM0022** | An endpoint a page uses doesn't exist in **the same module's** API group with that HTTP method. Checked after mapping, next to ADM0006/ADM0009; `{id}` matches any parameter such as `{id:guid}` |

Each rule gets a unit test. Writes are already covered by ADM0014, which requires `.Audited`.

## 6. Demo module (`samples/Atya.Admin.DemoHost`, module id `products`, display name "Products")

- **Permissions:** `products.read` "View products" and `products.write` "Manage products" (dangerous).
- **Navigation:** `products.list`, "Products", `/products`, icon `package`, group "Demo".
- **Data:** kept in memory in a singleton, seeded with about 30 products, with thread-safe changes.
  - Product: `id` Guid, `name`, `sku`, `price` decimal (EUR), `stock` int, `status` (draft, active or archived), `featured` bool, `releasedOn` DateOnly?, `createdAt`.
  - Each product also has a few stock movements: `{ id, at, change, note }`.
- **Endpoints:**
  - `GET /` (paging, search on name and sku, sort on any column, filters status, featured and releasedOn range)
  - `GET /{id}`
  - `POST /` (create; validation: name required ≤ 100, sku required, unique, ≤ 20, price ≥ 0, stock ≥ 0)
  - `PUT /{id}`
  - `POST /{id}/archive` (409 when already archived)
  - `GET /{id}/movements` (paged)
  - All writes are audited (`products.create`, `products.update`, `products.archive`) with a target.
- **Pages:**
  - `products.list` at `/products`
  - `products.detail` at `/products/{id}`: fields; the action "Archive" (dangerous, with confirm); edit; and a section "Stock movements"
  - `products.create` at `/products/new`
  - `products.edit` at `/products/{id}/edit`
- The E2E host must include it. Check how `tests/Atya.Admin.E2E` builds its host.

## 7. UI (`frontend/admin`)

- The router's catch-all `*` becomes `DeclaredPageRoute`. It matches the location against the manifest's page routes (`{x}` matches one segment), then renders the page type, "No access" (permission missing, with `useCan`) or the existing Not found page. Built-in routes are unchanged and keep priority.
- **List page:**
  - The existing `DataTable`, `Pagination` and `SearchInput`, with filters and sort kept in the URL query like the Users list.
  - Row link, and a create button only with its permission.
  - Loading, empty, error and retry states.
- **Detail page:**
  - Title from the template, and fields in a fact list.
  - Actions with `ConfirmDialog` (dangerous style when `dangerous`) and `after` handling. An action or edit button shows only with its permission.
  - Sections as embedded lists.
- **Form page:**
  - Inputs by kind, reusing the profile-field and settings inputs where they fit.
  - Field errors from the server, an unsaved-changes warning, a Save button, and Cancel back to the previous page.
- **Formatting** with `Intl` in the browser locale. Text only, never `dangerouslySetInnerHTML`. Links only through router links to admin routes.
- Arcline components only; no new npm dependency; responsive; accessible names; no CSP violations.

## 8. Fresh-app proof and docs

- **Fresh-app proof:** the README quick start gains a tiny module **in `Program.cs`** with one list page backed by an in-memory endpoint, registered with `AddModule`. `scripts/fresh-app-proof.ps1` checks that the manifest lists the page and its endpoint answers 200 with the page shape. Keep the snippet short.
- **README:** a "Declaring pages" section with an example, the formats, the data contract and ADM0020–ADM0022. Remove the sentence "there is no npm package for third-party UI modules yet", since apps no longer need one.

## 9. Tests

- **Backend unit:** every ADM0020–ADM0022 rule; key naming (camelCase and `[JsonPropertyName]`); the default format and field kind for each property type.
- **Backend integration (Postgres):**
  - the manifest page JSON, exactly as above, for the demo pages;
  - the demo endpoints: paging, search, sort, each filter, validation errors, the 409 on archive, audit entries, and 403 without `products.read` or `products.write`.
- **E2E:**
  - List: search, filter by status, sort by price, open a row.
  - Detail: shows fields and the movements section. Archive asks for confirmation, then shows status archived.
  - Create with a duplicate sku shows the field error; fix it and save, and it lands on the detail page.
  - Edit and save.
  - A user without `products.write` sees no create, edit or archive.
  - axe on the list, detail and form pages.
