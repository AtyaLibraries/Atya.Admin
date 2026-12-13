using System.Globalization;
using System.Net.Mail;
using System.Security.Claims;
using Atya.Admin.Audit;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Email;

/// <summary>The template editor's API: customise, reset, preview, test and history. Bodies are never audited.</summary>
internal static class EmailTemplateEndpoints
{
    internal const string Conflict = "Someone else changed this template. Reload and try again.";
    internal const string SampleRecipient = "Alex Example";

    internal const string PreviewContentSecurityPolicy =
        "default-src 'none'; style-src 'unsafe-inline'; img-src https: data:; font-src https: data:; frame-ancestors 'self'; sandbox";

    internal static async Task<IResult> ListAsync(IAdminManifest manifest, EmailTemplateStore store, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, TemplateOverrideRow> overrides = await store.LoadAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(manifest.EmailTemplates.Select(info =>
        {
            overrides.TryGetValue(info.Definition.Key, out TemplateOverrideRow? row);
            return new EmailTemplateListItem(
                info.Definition.Key,
                info.ModuleId ?? "admin",
                info.Definition.DisplayName,
                row?.Subject ?? info.Definition.Subject,
                info.Definition.Placeholders.ToList(),
                row is not null,
                row?.Version ?? 0,
                row?.UpdatedAt,
                row?.UpdatedByEmail);
        }).ToList());
    }

    internal static async Task<IResult> GetAsync(string key, IAdminManifest manifest, EmailTemplateStore store, CancellationToken cancellationToken)
    {
        if (Find(manifest, key) is not { } info)
        {
            return NotFound();
        }

        return Results.Ok(ToDetail(info, await CurrentAsync(store, key, cancellationToken).ConfigureAwait(false)));
    }

    internal static async Task<IResult> SaveAsync(
        string key,
        SaveTemplateRequest request,
        IAdminManifest manifest,
        EmailDbContext db,
        EmailTemplateStore store,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminAuditContext audit,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (Find(manifest, key) is not { } info)
        {
            return NotFound();
        }

        audit.Target("email-template", key, info.Definition.DisplayName);
        Dictionary<string, string[]> errors = EmailTemplateValidator.Validate(info.Definition, request.Subject, request.Html, request.Text);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        AdminUser? caller = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (caller is null)
        {
            return Results.Unauthorized();
        }

        TemplateOverrideRow? row = await db.Overrides.AsNoTracking().FirstOrDefaultAsync(r => r.Key == key, cancellationToken).ConfigureAwait(false);
        int current = row?.Version ?? 0;
        if (current != request.Version)
        {
            return ConflictResult();
        }

        string subject = request.Subject!.Trim();
        string html = request.Html!;
        string text = request.Text!;
        var parts = new List<string>();
        (string currentSubject, string currentHtml, string currentText) = row is null
            ? (info.Definition.Subject, info.Definition.Html, info.Definition.Text)
            : (row.Subject, row.Html, row.Text);
        if (subject != currentSubject)
        {
            parts.Add("subject");
        }

        if (html != currentHtml)
        {
            parts.Add("html");
        }

        if (text != currentText)
        {
            parts.Add("text");
        }

        if (parts.Count == 0)
        {
            audit.Note("No change");
            return Results.Ok(ToDetail(info, row));
        }

        DateTimeOffset now = time.GetUtcNow();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            int next = (await db.Versions.Where(v => v.Key == key).MaxAsync(v => (int?)v.Version, cancellationToken).ConfigureAwait(false) ?? 0) + 1;
            if (row is null)
            {
                db.Overrides.Add(new TemplateOverrideRow
                {
                    Key = key,
                    Subject = subject,
                    Html = html,
                    Text = text,
                    Version = next,
                    UpdatedAt = now,
                    UpdatedById = caller.Id,
                    UpdatedByEmail = caller.Email ?? string.Empty,
                });
            }
            else
            {
                int updated = await db.Overrides
                    .Where(r => r.Key == key && r.Version == current)
                    .ExecuteUpdateAsync(
                        set => set
                            .SetProperty(r => r.Subject, subject)
                            .SetProperty(r => r.Html, html)
                            .SetProperty(r => r.Text, text)
                            .SetProperty(r => r.Version, next)
                            .SetProperty(r => r.UpdatedAt, now)
                            .SetProperty(r => r.UpdatedById, caller.Id)
                            .SetProperty(r => r.UpdatedByEmail, caller.Email ?? string.Empty),
                        cancellationToken)
                    .ConfigureAwait(false);
                if (updated == 0)
                {
                    return ConflictResult();
                }
            }

            db.Versions.Add(new TemplateVersionRow
            {
                Key = key,
                Version = next,
                Subject = subject,
                Html = html,
                Text = text,
                Action = "update",
                ChangedAt = now,
                ChangedById = caller.Id,
                ChangedByEmail = caller.Email ?? string.Empty,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            store.Invalidate();

            // Which parts changed and the new version: never the HTML itself.
            audit.Change("parts", null, parts);
            audit.Change("version", current, next);
            return Results.Ok(ToDetail(info, await CurrentAsync(store, key, cancellationToken).ConfigureAwait(false)));
        }
        catch (DbUpdateException)
        {
            // Someone saved the first customisation at the same moment.
            return ConflictResult();
        }
    }

    internal static async Task<IResult> ResetAsync(
        string key,
        ResetTemplateRequest request,
        IAdminManifest manifest,
        EmailDbContext db,
        EmailTemplateStore store,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminAuditContext audit,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (Find(manifest, key) is not { } info)
        {
            return NotFound();
        }

        audit.Target("email-template", key, info.Definition.DisplayName);
        AdminUser? caller = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (caller is null)
        {
            return Results.Unauthorized();
        }

        TemplateOverrideRow? row = await db.Overrides.AsNoTracking().FirstOrDefaultAsync(r => r.Key == key, cancellationToken).ConfigureAwait(false);
        if ((row?.Version ?? 0) != request.Version)
        {
            return ConflictResult();
        }

        if (row is null)
        {
            audit.Note("Already the default");
            return Results.Ok(ToDetail(info, null));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        int deleted = await db.Overrides.Where(r => r.Key == key && r.Version == row.Version).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        if (deleted == 0)
        {
            return ConflictResult();
        }

        db.Versions.Add(new TemplateVersionRow
        {
            Key = key,
            Version = row.Version,
            Subject = row.Subject,
            Html = row.Html,
            Text = row.Text,
            Action = "reset",
            ChangedAt = time.GetUtcNow(),
            ChangedById = caller.Id,
            ChangedByEmail = caller.Email ?? string.Empty,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        store.Invalidate();

        audit.Change("version", row.Version, 0);
        audit.Note("Reset to the default template");
        return Results.Ok(ToDetail(info, null));
    }

    internal static async Task<IResult> PreviewAsync(
        string key,
        DraftTemplateRequest request,
        IAdminManifest manifest,
        IAdminSettings settings,
        IOptions<AdminOptions> options,
        PreviewStore previews,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        TimeProvider time,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (Find(manifest, key) is not { } info)
        {
            return NotFound();
        }

        Dictionary<string, string[]> errors = EmailTemplateValidator.Validate(info.Definition, request.Subject, request.Html, request.Text);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (!Guid.TryParse(users.GetUserId(principal), out Guid userId))
        {
            return Results.Unauthorized();
        }

        (RenderedEmail rendered, _) = await RenderSampleAsync(info.Definition, request.Subject!, request.Html!, request.Text!, settings, options, time, http, cancellationToken).ConfigureAwait(false);
        string previewId = await previews.AddAsync(userId, rendered.Html, cancellationToken).ConfigureAwait(false);
        return Results.Ok(new TemplatePreviewResponse(rendered.Subject, rendered.Text, previewId));
    }

    /// <summary>
    /// The rendered HTML document. The platform's strict headers would block everything an email needs (inline styles, images),
    /// so this route sets its own: nothing active can run (<c>default-src 'none'</c>, <c>sandbox</c>) and only the same origin may frame it.
    /// Every other route keeps the strict policy.
    /// </summary>
    internal static async Task<IResult> PreviewDocument(string previewId, ClaimsPrincipal principal, UserManager<AdminUser> users, PreviewStore previews, HttpContext http, CancellationToken cancellationToken)
    {
        string? html = Guid.TryParse(users.GetUserId(principal), out Guid userId)
            ? await previews.GetAsync(previewId, userId, cancellationToken).ConfigureAwait(false)
            : null;
        if (html is null)
        {
            return Results.Problem(detail: "The preview has expired. Reload the preview.", statusCode: StatusCodes.Status404NotFound, title: "Not found");
        }

        IHeaderDictionary headers = http.Response.Headers;
        headers.ContentSecurityPolicy = PreviewContentSecurityPolicy;
        headers.XFrameOptions = "SAMEORIGIN";
        headers.CacheControl = "no-store";
        return Results.Content(html, "text/html; charset=utf-8");
    }

    internal static async Task<IResult> TestAsync(
        string key,
        TestTemplateRequest request,
        IAdminManifest manifest,
        IAdminSettings settings,
        IOptions<AdminOptions> options,
        QueuedAdminEmailSender sender,
        IAdminAuditContext audit,
        TimeProvider time,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (Find(manifest, key) is not { } info)
        {
            return NotFound();
        }

        audit.Target("email-template", key, info.Definition.DisplayName);
        Dictionary<string, string[]> errors = EmailTemplateValidator.Validate(info.Definition, request.Subject, request.Html, request.Text);
        string? to = request.To?.Trim();
        if (string.IsNullOrEmpty(to))
        {
            errors["to"] = ["Enter the address to send the test email to."];
        }
        else if (to.Length > EmailEndpoints.MaxAddressLength || !MailAddress.TryCreate(to, out MailAddress? parsed) || !string.Equals(parsed.Address, to, StringComparison.Ordinal))
        {
            errors["to"] = ["Enter a valid email address."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        (_, Dictionary<string, string> values) = await RenderSampleAsync(info.Definition, request.Subject!, request.Html!, request.Text!, settings, options, time, http, cancellationToken).ConfigureAwait(false);
        EmailTemplateDefinition draft = info.Definition with { Subject = request.Subject!.Trim(), Html = request.Html!, Text = request.Text! };
        long id = await sender.EnqueueDraftAsync(new AdminEmail(key, to!, SampleRecipient, values), draft, cancellationToken).ConfigureAwait(false);
        audit.Note("Test email of a draft");
        return Results.Accepted(value: new TestEmailResponse(id));
    }

    internal static async Task<IResult> VersionsAsync(
        string key,
        IAdminManifest manifest,
        EmailDbContext db,
        CancellationToken cancellationToken,
        int page = 1,
        int pageSize = EmailEndpoints.DefaultPageSize)
    {
        if (Find(manifest, key) is null)
        {
            return NotFound();
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (page < 1)
        {
            errors["page"] = ["Page must be at least 1."];
        }

        if (pageSize < 1)
        {
            errors["pageSize"] = ["Page size must be at least 1."];
        }
        else if (pageSize > EmailEndpoints.MaxPageSize)
        {
            errors["pageSize"] = [$"Page size must be at most {EmailEndpoints.MaxPageSize}."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        IQueryable<TemplateVersionRow> query = db.Versions.AsNoTracking().Where(v => v.Key == key);
        int total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        List<TemplateVersionRow> rows = await query
            .OrderByDescending(v => v.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int totalPages = (int)Math.Ceiling(total / (double)pageSize);
        return Results.Ok(new TemplateVersionPage(
            rows.Select(v => new TemplateVersionItem(v.Version, v.Action, v.ChangedAt, v.ChangedByEmail, v.Subject)).ToList(),
            page,
            pageSize,
            total,
            totalPages));
    }

    internal static async Task<IResult> VersionAsync(string key, int version, IAdminManifest manifest, EmailDbContext db, CancellationToken cancellationToken)
    {
        if (Find(manifest, key) is null)
        {
            return NotFound();
        }

        // A reset keeps the removed version under the same number; the saved content is the "update" row.
        TemplateVersionRow? row = await db.Versions.AsNoTracking()
            .Where(v => v.Key == key && v.Version == version)
            .OrderBy(v => v.Action == "update" ? 0 : 1)
            .ThenBy(v => v.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return row is null
            ? Results.Problem(detail: "The version does not exist.", statusCode: StatusCodes.Status404NotFound, title: "Not found")
            : Results.Ok(new TemplateVersionDetail(row.Version, row.Subject, row.Html, row.Text, row.Action, row.ChangedAt, row.ChangedByEmail));
    }

    private static AdminEmailTemplateInfo? Find(IAdminManifest manifest, string key) =>
        manifest.EmailTemplates.FirstOrDefault(info => string.Equals(info.Definition.Key, key, StringComparison.Ordinal));

    private static async Task<TemplateOverrideRow?> CurrentAsync(EmailTemplateStore store, string key, CancellationToken cancellationToken) =>
        (await store.LoadAsync(cancellationToken).ConfigureAwait(false)).GetValueOrDefault(key);

    private static EmailTemplateDetail ToDetail(AdminEmailTemplateInfo info, TemplateOverrideRow? row)
    {
        EmailTemplateDefinition d = info.Definition;
        var defaults = new TemplateContent(d.Subject, d.Html, d.Text);
        return new EmailTemplateDetail(
            d.Key,
            info.ModuleId ?? "admin",
            d.DisplayName,
            d.Placeholders.ToList(),
            EmailPlaceholders.Automatic,
            defaults,
            row is null ? defaults : new TemplateContent(row.Subject, row.Html, row.Text),
            row is not null,
            row?.Version ?? 0,
            row?.UpdatedAt,
            row?.UpdatedByEmail);
    }

    /// <summary>Renders a draft with the sample values the editor shows.</summary>
    private static async Task<(RenderedEmail Rendered, Dictionary<string, string> Values)> RenderSampleAsync(
        EmailTemplateDefinition declared,
        string subject,
        string html,
        string text,
        IAdminSettings settings,
        IOptions<AdminOptions> options,
        TimeProvider time,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        string productName = await settings.GetAsync<string?>(EmailModule.ProductNameSetting, cancellationToken).ConfigureAwait(false) ?? "Atya Admin";
        string baseUrl = BaseUrl(options.Value, http);
        string now = time.GetUtcNow().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        var values = declared.Placeholders.ToDictionary(
            name => name,
            name => name switch
            {
                "link" => baseUrl + "/admin/preview-link",
                "expiresAt" or "time" => now,
                "inviterName" or "recipientName" => SampleRecipient,
                "ip" => "203.0.113.10",
                "browser" => "Chrome on Windows",
                "state" => "turned on",
                "action" => "added",
                "name" => "Work laptop",
                _ => $"[{name}]",
            },
            StringComparer.Ordinal);

        EmailTemplateDefinition draft = declared with { Subject = subject.Trim(), Html = html, Text = text };
        return (EmailRenderer.Render(draft, values, productName, SampleRecipient), values);
    }

    private static string BaseUrl(AdminOptions options, HttpContext http) =>
        Uri.TryCreate(options.PublicBaseUrl?.Trim(), UriKind.Absolute, out Uri? configured) && (configured.Scheme == Uri.UriSchemeHttps || configured.Scheme == Uri.UriSchemeHttp)
            ? configured.GetLeftPart(UriPartial.Path).TrimEnd('/')
            : $"{http.Request.Scheme}://{http.Request.Host}";

    private static IResult NotFound() =>
        Results.Problem(detail: "The email template does not exist.", statusCode: StatusCodes.Status404NotFound, title: "Not found");

    private static IResult ConflictResult() =>
        Results.Problem(detail: Conflict, statusCode: StatusCodes.Status409Conflict, title: "Conflict");
}
