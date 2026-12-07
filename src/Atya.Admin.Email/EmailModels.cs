namespace Atya.Admin.Email;

/// <summary>The Email page's status card. Never holds credentials.</summary>
/// <param name="Enabled">Emails are delivered: a transport is configured and delivery is switched on.</param>
/// <param name="TransportConfigured">An SMTP host is configured.</param>
/// <param name="DeliveryEnabled">The setting <c>email.delivery.enabled</c>.</param>
/// <param name="SenderAddress">The From address.</param>
/// <param name="SenderName">The From name.</param>
/// <param name="Host">The SMTP host, or <see langword="null"/> when none is configured.</param>
public sealed record EmailStatusResponse(bool Enabled, bool TransportConfigured, bool DeliveryEnabled, string? SenderAddress, string? SenderName, string? Host);

/// <summary>A delivery log row as returned by the API.</summary>
public sealed record EmailDeliveryResponse(long Id, string Template, string ToAddress, string Status, int Attempts, string? LastError, DateTimeOffset CreatedAt, DateTimeOffset? SentAt);

/// <summary>A page of deliveries, newest first.</summary>
public sealed record EmailDeliveryPageResponse(IReadOnlyList<EmailDeliveryResponse> Items, int PageNumber, int PageSize, int TotalCount, int TotalPages);

/// <summary>A declared email template.</summary>
/// <param name="Key">The template key.</param>
/// <param name="ModuleId">The declaring module id (<c>admin</c> for platform templates).</param>
/// <param name="DisplayName">The name shown on the page.</param>
/// <param name="Subject">The subject line, with placeholders.</param>
/// <param name="Placeholders">The declared placeholders (the automatic <c>productName</c> and <c>recipientName</c> are not listed).</param>
public sealed record EmailTemplateResponse(string Key, string ModuleId, string DisplayName, string Subject, IReadOnlyList<string> Placeholders);

/// <summary>Body of <c>POST /api/admin/email/test</c>.</summary>
/// <param name="To">The recipient address.</param>
public sealed record TestEmailRequest(string? To);

/// <summary>Answer of <c>POST /api/admin/email/test</c>.</summary>
/// <param name="DeliveryId">The id of the delivery log row.</param>
public sealed record TestEmailResponse(long DeliveryId);
