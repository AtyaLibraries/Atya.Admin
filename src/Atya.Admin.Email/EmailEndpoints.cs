using System.Net.Mail;
using Atya.Admin.Audit;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Email;

internal static class EmailEndpoints
{
    internal const int DefaultPageSize = 50;
    internal const int MaxPageSize = 200;
    internal const int MaxAddressLength = 254;
    internal const string TestTemplate = "email.test";

    internal static async Task<IResult> StatusAsync(IOptions<EmailOptions> options, IAdminSettings settings, CancellationToken cancellationToken)
    {
        SmtpOptions smtp = options.Value.Smtp;
        bool deliveryEnabled = await settings.GetAsync<bool>(EmailModule.DeliveryEnabledSetting, cancellationToken).ConfigureAwait(false);
        string? address = await settings.GetAsync<string?>(EmailModule.SenderAddressSetting, cancellationToken).ConfigureAwait(false);
        string? name = await settings.GetAsync<string?>(EmailModule.SenderNameSetting, cancellationToken).ConfigureAwait(false);

        // Host only: the user name and password never leave the server.
        return Results.Ok(new EmailStatusResponse(
            smtp.IsConfigured && deliveryEnabled,
            smtp.IsConfigured,
            deliveryEnabled,
            address,
            name,
            smtp.IsConfigured ? smtp.Host!.Trim() : null));
    }

    internal static async Task<IResult> ListDeliveriesAsync(
        EmailDbContext db,
        CancellationToken cancellationToken,
        int page = 1,
        int pageSize = DefaultPageSize,
        string? status = null,
        string? template = null,
        string? search = null)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (page < 1)
        {
            errors["page"] = ["Page must be at least 1."];
        }

        if (pageSize < 1)
        {
            errors["pageSize"] = ["Page size must be at least 1."];
        }
        else if (pageSize > MaxPageSize)
        {
            errors["pageSize"] = [$"Page size must be at most {MaxPageSize}."];
        }

        string? statusFilter = string.IsNullOrWhiteSpace(status) ? null : status.Trim();
        if (statusFilter is not null && !EmailDeliveryStatus.All.Contains(statusFilter, StringComparer.Ordinal))
        {
            errors["status"] = [$"Use one of: {string.Join(", ", EmailDeliveryStatus.All)}."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        IQueryable<EmailDeliveryRow> query = db.Deliveries.AsNoTracking();
        if (statusFilter is not null)
        {
            query = query.Where(row => row.Status == statusFilter);
        }

        if (!string.IsNullOrWhiteSpace(template))
        {
            string key = template.Trim();
            query = query.Where(row => row.Template == key);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string pattern = "%" + search.Trim().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            query = query.Where(row => EF.Functions.ILike(row.ToAddress, pattern, "\\"));
        }

        int total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        List<EmailDeliveryRow> rows = await query
            .OrderByDescending(row => row.CreatedAt)
            .ThenByDescending(row => row.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int totalPages = (int)Math.Ceiling(total / (double)pageSize);
        return Results.Ok(new EmailDeliveryPageResponse(
            rows.Select(row => new EmailDeliveryResponse(row.Id, row.Template, row.ToAddress, row.Status, row.Attempts, row.LastError, row.CreatedAt, row.SentAt)).ToList(),
            page,
            pageSize,
            total,
            totalPages));
    }

    internal static IResult Templates(IAdminManifest manifest) =>
        Results.Ok(manifest.EmailTemplates
            .Select(info => new EmailTemplateResponse(
                info.Definition.Key,
                info.ModuleId ?? "admin",
                info.Definition.DisplayName,
                info.Definition.Subject,
                info.Definition.Placeholders.ToList()))
            .ToList());

    internal static async Task<IResult> TestAsync(
        TestEmailRequest request,
        QueuedAdminEmailSender sender,
        IAdminAuditContext audit,
        CancellationToken cancellationToken)
    {
        string? to = request?.To?.Trim();
        if (string.IsNullOrEmpty(to))
        {
            return Invalid("Enter the address to send the test email to.");
        }

        if (to.Length > MaxAddressLength || !MailAddress.TryCreate(to, out MailAddress? parsed) || !string.Equals(parsed.Address, to, StringComparison.Ordinal))
        {
            return Invalid("Enter a valid email address.");
        }

        long id = await sender.EnqueueAsync(new AdminEmail(TestTemplate, to, null, new Dictionary<string, string>()), cancellationToken).ConfigureAwait(false);
        audit.Target("email", id.ToString(System.Globalization.CultureInfo.InvariantCulture), to);
        audit.Note("Test email");
        return Results.Accepted(value: new TestEmailResponse(id));
    }

    private static IResult Invalid(string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["to"] = [message] });
}
