using System.Text.Json;

namespace Atya.Admin.Settings;

/// <summary>A setting as returned by the Settings API.</summary>
/// <param name="Key">The setting key.</param>
/// <param name="ModuleId">The declaring module id.</param>
/// <param name="ModuleName">The declaring module's display name.</param>
/// <param name="Group">Heading inside the module's section.</param>
/// <param name="DisplayName">Label.</param>
/// <param name="Description">Help text.</param>
/// <param name="Type">One of <c>string</c>, <c>text</c>, <c>integer</c>, <c>boolean</c>, <c>choice</c>.</param>
/// <param name="Required">Whether an empty value is refused.</param>
/// <param name="MaxLength">String/Text: maximum length.</param>
/// <param name="Min">Integer: smallest value.</param>
/// <param name="Max">Integer: largest value.</param>
/// <param name="Options">Choice: allowed values.</param>
/// <param name="DefaultValue">The declared default.</param>
/// <param name="Value">The effective value.</param>
/// <param name="IsDefault">No value is stored.</param>
/// <param name="Version">Version for concurrency checks; 0 when default.</param>
/// <param name="UpdatedAt">When the stored value was saved.</param>
/// <param name="UpdatedBy">E-mail of whoever saved the stored value.</param>
/// <param name="CanEdit">The caller may change the setting.</param>
public sealed record SettingResponse(
    string Key,
    string ModuleId,
    string ModuleName,
    string Group,
    string DisplayName,
    string? Description,
    string Type,
    bool Required,
    int? MaxLength,
    long? Min,
    long? Max,
    IReadOnlyList<string>? Options,
    object? DefaultValue,
    object? Value,
    bool IsDefault,
    int Version,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy,
    bool CanEdit);

/// <summary>One entry of a setting's history.</summary>
/// <param name="ChangedAt">When.</param>
/// <param name="ChangedBy">E-mail of who.</param>
/// <param name="OldValue">The previous stored value; <see langword="null"/> for the default.</param>
/// <param name="NewValue">The new stored value; <see langword="null"/> when reset to the default.</param>
public sealed record SettingChangeResponse(DateTimeOffset ChangedAt, string ChangedBy, object? OldValue, object? NewValue);

/// <summary>One page of a setting's history, newest first.</summary>
/// <param name="Items">The changes on this page.</param>
/// <param name="PageNumber">One-based page number.</param>
/// <param name="PageSize">Page size.</param>
/// <param name="TotalCount">Total changes.</param>
/// <param name="TotalPages">Total pages.</param>
public sealed record SettingHistoryResponse(
    IReadOnlyList<SettingChangeResponse> Items,
    int PageNumber,
    int PageSize,
    int TotalCount,
    int TotalPages);

/// <summary>Body of <c>PUT /api/admin/settings/{key}</c>.</summary>
/// <param name="Value">The new value.</param>
/// <param name="Version">The version the caller saw.</param>
public sealed record SaveSettingRequest(JsonElement Value, int? Version);

/// <summary>Body of <c>POST /api/admin/settings/{key}/reset</c>.</summary>
/// <param name="Version">The version the caller saw.</param>
public sealed record ResetSettingRequest(int? Version);
