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

/// <summary>The three editable parts of a template.</summary>
public sealed record TemplateContent(string Subject, string Html, string Text);

/// <summary>A declared email template in the list.</summary>
/// <param name="Key">The template key.</param>
/// <param name="ModuleId">The declaring module id (<c>admin</c> for platform templates).</param>
/// <param name="DisplayName">The name shown on the page.</param>
/// <param name="Subject">The current subject line (the customised one when there is one), with placeholders.</param>
/// <param name="Placeholders">The declared placeholders (the automatic <c>productName</c> and <c>recipientName</c> are not listed).</param>
/// <param name="IsCustomized">An administrator customised the template.</param>
/// <param name="Version">The saved version; 0 when the default is used.</param>
/// <param name="UpdatedAt">When the customisation was saved.</param>
/// <param name="UpdatedBy">Email of whoever saved it.</param>
public sealed record EmailTemplateListItem(string Key, string ModuleId, string DisplayName, string Subject, IReadOnlyList<string> Placeholders, bool IsCustomized, int Version, DateTimeOffset? UpdatedAt, string? UpdatedBy);

/// <summary>One template with its default and current content.</summary>
public sealed record EmailTemplateDetail(
    string Key,
    string ModuleId,
    string DisplayName,
    IReadOnlyList<string> Placeholders,
    IReadOnlyList<string> AutomaticPlaceholders,
    TemplateContent Default,
    TemplateContent Current,
    bool IsCustomized,
    int Version,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy);

/// <summary>Body of <c>PUT /templates/{key}</c>.</summary>
public sealed record SaveTemplateRequest(string? Subject, string? Html, string? Text, int Version);

/// <summary>Body of <c>POST /templates/{key}/reset</c>.</summary>
public sealed record ResetTemplateRequest(int Version);

/// <summary>Body of <c>POST /templates/{key}/preview</c>: an unsaved draft.</summary>
public sealed record DraftTemplateRequest(string? Subject, string? Html, string? Text);

/// <summary>Body of <c>POST /templates/{key}/test</c>.</summary>
public sealed record TestTemplateRequest(string? To, string? Subject, string? Html, string? Text);

/// <summary>Answer of the preview endpoint.</summary>
/// <param name="Subject">The rendered subject.</param>
/// <param name="Text">The rendered plain text.</param>
/// <param name="PreviewId">Id of the rendered HTML document (valid for 5 minutes, for the caller only).</param>
public sealed record TemplatePreviewResponse(string Subject, string Text, string PreviewId);

/// <summary>A saved version in the history list.</summary>
public sealed record TemplateVersionItem(int Version, string Action, DateTimeOffset ChangedAt, string ChangedBy, string Subject);

/// <summary>A page of versions, newest first.</summary>
public sealed record TemplateVersionPage(IReadOnlyList<TemplateVersionItem> Items, int PageNumber, int PageSize, int TotalCount, int TotalPages);

/// <summary>One saved version with its content.</summary>
public sealed record TemplateVersionDetail(int Version, string Subject, string Html, string Text, string Action, DateTimeOffset ChangedAt, string ChangedBy);

/// <summary>Body of <c>POST /api/admin/email/test</c>.</summary>
/// <param name="To">The recipient address.</param>
public sealed record TestEmailRequest(string? To);

/// <summary>Answer of <c>POST /api/admin/email/test</c>.</summary>
/// <param name="DeliveryId">The id of the delivery log row.</param>
public sealed record TestEmailResponse(long DeliveryId);
