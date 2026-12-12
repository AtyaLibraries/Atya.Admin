# Step 12 — Your own admin pages: design

Status: **approved by the owner on 2026-12-13** (option C). Contract: [docs/steps/step-12-declared-pages.md](../steps/step-12-declared-pages.md).

## The problem

An app that installs the Atya.Admin packages can add server features: endpoints, permissions, settings, profile fields. It **cannot add a page**.

The admin UI is one prebuilt React bundle shipped inside `Atya.Admin.Ui`. A module's pages exist only if they are compiled into that bundle, which means editing `frontend/admin/src/modules/registry.ts` in this repo. The CSP allows scripts only from the app's own origin (`script-src 'self'`).

**Goal:** a brand-new app, built only from packages and with no Node.js, can add a module whose pages appear in the admin, with its menu item, permission checks, audit and the Arcline look.

## Options

| | A. App builds its own admin UI | B. Script plugins loaded at runtime | **C. Pages declared in C#** | D. Own HTML in a frame |
|---|---|---|---|---|
| How | The shell becomes an npm package; each app builds its own bundle with its pages, replacing `Atya.Admin.Ui` | A module's NuGet package ships a JS file; the shell loads it with `import()` and lends it React and the components | A module describes its pages (lists, details, forms, actions) in `Contribute`; the shell draws them with its own components | A module serves its own HTML page; the admin shows it in an iframe |
| App needs Node.js | Yes | Yes, to build the plugin | **No** | No |
| Custom visuals | Anything | Anything | Only what the page types offer | Anything |
| Look, accessibility | Up to the app | Up to the plugin | **Always the platform's** | Looks foreign |
| Upgrades | npm and NuGet versions must move together | React and the component API become a contract every plugin depends on | **Only the C# declarations, checked at startup** | Easy |
| Security | Fine | Third-party JS runs with the admin's rights | **No module code runs in the browser** | The CSP must allow framing |
| Publishing | Needs an npm package | Needs an npm types package | **None beyond the NuGet packages** | None |

## Recommendation: C now, B later only if needed

Most admin pages are a list, a detail view, a form and a few actions. A .NET team should be able to build those in C# alone, and the admin keeps one look, one accessibility level and one security model.

- **A** makes every app own a frontend build.
- **B** turns React itself into a public contract.
- **D** breaks the CSP and the look.

C leaves room for a later **custom page** type that loads a script (B) **if the pilot app (Step 14) shows a real need**. That would be decided then, not now.

## What a module writes

```csharp
public void Contribute(IAdminContributions contributions)
{
    contributions.Permission(new PermissionDefinition("orders.read", "View orders"));
    contributions.Permission(new PermissionDefinition("orders.write", "Manage orders"));
    contributions.Navigation(new NavigationItem("orders.list", "Orders", "/orders", Icon: "package", Group: "Shop", Permission: "orders.read"));

    contributions.Page(AdminPage.List<OrderRow>("orders.list", "/orders", "Orders", permission: "orders.read")
        .From("/orders")                                   // GET /api/admin/orders/orders, paged
        .Column(o => o.Number, "Order")
        .Column(o => o.Customer, "Customer")
        .Column(o => o.Total, "Total", format: ValueFormat.Money("EUR"))
        .Column(o => o.Status, "Status", format: ValueFormat.Badge(("open", Tone.Info), ("paid", Tone.Success)))
        .Column(o => o.CreatedAt, "Created")
        .Search()
        .Filter(o => o.Status, "Status", options: ["open", "paid", "cancelled"])
        .RowLink("/orders/{id}")
        .Create("New order", "/orders/new", permission: "orders.write"));

    contributions.Page(AdminPage.Detail<OrderDetails>("orders.detail", "/orders/{id}", "Order {number}", permission: "orders.read")
        .From("/orders/{id}")
        .Field(o => o.Customer, "Customer")
        .Field(o => o.Total, "Total", format: ValueFormat.Money("EUR"))
        .Action("Cancel order", HttpMethod.Post, "/orders/{id}/cancel", permission: "orders.write",
                confirm: "Cancel this order? The customer is notified.", dangerous: true)
        .Edit("/orders/{id}/edit", permission: "orders.write"));

    contributions.Page(AdminPage.Form<OrderInput>("orders.edit", "/orders/{id}/edit", "Edit order", permission: "orders.write")
        .Load("/orders/{id}")
        .Submit(HttpMethod.Put, "/orders/{id}")
        .Field(o => o.Customer, "Customer", required: true, maxLength: 200)
        .Field(o => o.Status, "Status", options: ["open", "paid", "cancelled"])
        .AfterSave("/orders/{id}"));
}
```

The endpoints are ordinary module endpoints (`MapEndpoints`), with `RequirePermission` and `.Audited` as today.

## Page types in the first version

| Type | Shows | Data contract |
|---|---|---|
| **List** | Table with paging, sort, search, filters (choice, yes/no, date range), row link, "create" button, empty/loading/error states | `GET` returns the platform page shape `{ items, pageNumber, pageSize, totalCount, totalPages }`; query `page`, `pageSize`, `search`, `sort`, `dir`, one parameter per filter |
| **Detail** | Title from a field, fields in a fact list, actions (with confirm and "dangerous" styling), an edit link, optional related lists (a List section filtered by the id) | `GET` returns one object; 404 shows "not found" |
| **Form** | Create or edit; text, long text, number, money, date, yes/no, choice; field errors from the server; unsaved-changes warning | Optional `GET` to load; `POST`/`PUT` to save; a 400 validation problem maps errors to fields by name |

**Value formats:** text, number, money, date, date-time, yes/no, badge (value → tone), link to another admin page, user (id → link to the user page). Every value is shown as **text**: never as HTML.

## Rules checked at startup (new error codes)

Mistakes fail when the app starts, like ADM0001–ADM0019:
- page ids unique and starting with the module id;
- routes unique, valid, and not clashing with platform pages (`/users`, `/account`, …);
- every endpoint a page uses exists in **the same module's** API group, with the right HTTP method;
- every action and form endpoint is audited (ADM0014 already requires that);
- every permission is declared;
- column and field names come from the C# property (camelCase, the same as the JSON);
- choice options are non-empty;
- formats fit the property type (for example, money only on numbers).

## How it reaches the browser

- The manifest (`GET /api/admin/manifest`) gains `pages`: the declarations the signed-in user may open (filtered by permission, like navigation).
- The shell adds one generic route that matches declared routes and renders the page type with the existing components (`DataTable`, `Field`, `ConfirmDialog`, `Pagination`, …).
- The built-in pages (Users, Roles, …) stay hand-written. Nothing about them changes.
- **Security:** the server checks permissions as always, and the UI only hides what the user can't use. No module code runs in the browser. Links can only point to admin routes, and actions use the existing CSRF header.

## Proving it

- A **demo module** in the demo host (for example "Products", data kept in memory) with a list, a detail page with one action, and a create/edit form.
- **E2E:** list, search, filter, open, edit with a field error, a dangerous action with confirm; axe on each page type.
- **Fresh-app proof:** the README quick start gains a tiny module with one declared page, and the proof checks the page and its data API from a brand-new app.

## Size and split

Large, about two to three times Step 11:
- **12.1 backend:** declarations, startup checks, manifest, demo module.
- **12.2 UI:** generic renderer for the three page types.
- **12.3:** e2e, fresh-app proof and docs.

12.1 and 12.2 run in parallel from one contract, like earlier steps.

## Not in this step

Custom script pages (option B), charts and dashboards for module data, bulk actions, file upload and inline editing in lists. Each can come later if the pilot needs it.

## Questions for the owner

1. Approve **C (pages declared in C#)**, with script pages decided after the pilot?
2. Is a demo "Products" module (in memory, no database) fine for proving it, or do you have a real first module in mind?
