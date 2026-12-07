using System.Buffers.Text;
using System.Security.Claims;
using System.Text.Json;
using Atya.Admin.Audit;
using Atya.Admin.Email;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;

namespace Atya.Admin.Identity;

/// <summary>A passkey as listed to its owner or an administrator. <paramref name="Id"/> is the credential id, base64url encoded.</summary>
/// <param name="Id">The credential id (base64url).</param>
/// <param name="Name">The name the user gave it.</param>
/// <param name="CreatedAt">When it was registered.</param>
public sealed record PasskeyResponse(string Id, string Name, DateTimeOffset CreatedAt)
{
    /// <summary>The name given to a passkey registered without one.</summary>
    public const string DefaultName = "Passkey";

    /// <summary>The longest passkey name.</summary>
    public const int MaxNameLength = 64;

    /// <summary>Maps a stored passkey.</summary>
    /// <param name="passkey">The passkey.</param>
    /// <returns>The response.</returns>
    public static PasskeyResponse From(UserPasskeyInfo passkey)
    {
        ArgumentNullException.ThrowIfNull(passkey);
        return new PasskeyResponse(Base64Url.EncodeToString(passkey.CredentialId), string.IsNullOrWhiteSpace(passkey.Name) ? DefaultName : passkey.Name, passkey.CreatedAt);
    }

    /// <summary>Reads an id as returned in <see cref="Id"/>.</summary>
    /// <param name="id">The base64url text.</param>
    /// <param name="credentialId">The credential id bytes.</param>
    /// <returns><see langword="false"/> when the text is not a valid id.</returns>
    public static bool TryParseId(string? id, out byte[] credentialId)
    {
        credentialId = [];
        if (string.IsNullOrEmpty(id) || !Base64Url.IsValid(id))
        {
            return false;
        }

        credentialId = Base64Url.DecodeFromChars(id);
        return true;
    }
}

/// <summary>Body of <c>POST /api/admin/account/passkeys</c>. <paramref name="Credential"/> is the browser's <c>PublicKeyCredential.toJSON()</c>.</summary>
public sealed record AddPasskeyRequest(JsonElement? Credential, string? Name);

/// <summary>Body of <c>PUT /api/admin/account/passkeys/{id}</c>.</summary>
public sealed record RenamePasskeyRequest(string? Name);

/// <summary>
/// <c>/api/admin/account/passkeys</c>: passkeys of the signed-in user, built on the ASP.NET Core Identity passkey support.
/// </summary>
internal static class PasskeyEndpoints
{
    internal const string NotVerified = "The passkey could not be verified.";

    public static void Map(RouteGroupBuilder account)
    {
        RouteGroupBuilder group = account.MapGroup("/passkeys");

        group.MapPost("/creation-options", CreationOptionsAsync).Audited("account.passkeys.creation-options");
        group.MapPost("/", AddAsync).Audited("account.passkeys.add");
        group.MapGet("/", ListAsync);
        group.MapPut("/{id}", RenameAsync).Audited("account.passkeys.rename");
        group.MapDelete("/{id}", RemoveAsync).Audited("account.passkeys.remove");
    }

    internal static async Task<Results<ContentHttpResult, UnauthorizedHttpResult>> CreationOptionsAsync(
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        SignInManager<AdminUser> signIn,
        IAdminAuditContext audit)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        var entity = new PasskeyUserEntity
        {
            Id = user.Id.ToString(),
            Name = user.Email ?? user.UserName ?? user.Id.ToString(),
            DisplayName = user.DisplayName ?? user.Email ?? user.Id.ToString(),
        };

        // The challenge is kept by Identity (in a short-lived cookie) until the browser answers.
        string json = await signIn.MakePasskeyCreationOptionsAsync(entity).ConfigureAwait(false);
        return TypedResults.Content(json, "application/json");
    }

    internal static async Task<Results<Created<PasskeyResponse>, ValidationProblem, UnauthorizedHttpResult>> AddAsync(
        AddPasskeyRequest request,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        SignInManager<AdminUser> signIn,
        IAdminAccountEmails emails,
        IAdminAuditContext audit)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        string name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            name = PasskeyResponse.DefaultName;
        }

        if (name.Length > PasskeyResponse.MaxNameLength)
        {
            errors["name"] = [$"Name must be at most {PasskeyResponse.MaxNameLength} characters."];
        }

        string? credential = CredentialText(request.Credential);
        if (credential is null)
        {
            errors["credential"] = ["The passkey is missing."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        PasskeyAttestationResult attestation;
        try
        {
            attestation = await signIn.PerformPasskeyAttestationAsync(credential!).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidOperationException or JsonException)
        {
            // No registration is underway (creation-options was not called, or its challenge expired), or the credential is not valid JSON.
            return Invalid("credential", NotVerified);
        }

        if (!attestation.Succeeded
            || attestation.Passkey is null
            || !string.Equals(attestation.UserEntity?.Id, user.Id.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return Invalid("credential", NotVerified);
        }

        UserPasskeyInfo passkey = attestation.Passkey;
        passkey.Name = name;
        IdentityResult stored = await users.AddOrUpdatePasskeyAsync(user, passkey).ConfigureAwait(false);
        if (!stored.Succeeded)
        {
            return Invalid("credential", string.Join(' ', stored.Errors.Select(e => e.Description)));
        }

        PasskeyResponse response = PasskeyResponse.From(passkey);
        audit.Change("passkey", null, name); // the name only, never the key material
        await emails.SendPasskeyChangedAlertAsync(user, added: true, name).ConfigureAwait(false);
        return TypedResults.Created("/api/admin/account/passkeys", response);
    }

    internal static async Task<Results<Ok<List<PasskeyResponse>>, UnauthorizedHttpResult>> ListAsync(
        ClaimsPrincipal principal,
        UserManager<AdminUser> users)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        return TypedResults.Ok(await ListOfAsync(users, user).ConfigureAwait(false));
    }

    internal static async Task<Results<Ok<PasskeyResponse>, ValidationProblem, ProblemHttpResult, UnauthorizedHttpResult>> RenameAsync(
        string id,
        RenamePasskeyRequest request,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminAuditContext audit)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        string name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            return Invalid("name", "Enter a name for the passkey.");
        }

        if (name.Length > PasskeyResponse.MaxNameLength)
        {
            return Invalid("name", $"Name must be at most {PasskeyResponse.MaxNameLength} characters.");
        }

        UserPasskeyInfo? passkey = PasskeyResponse.TryParseId(id, out byte[] credentialId)
            ? await users.GetPasskeyAsync(user, credentialId).ConfigureAwait(false)
            : null;
        if (passkey is null)
        {
            return NotFoundResult();
        }

        string? oldName = passkey.Name;
        passkey.Name = name;
        IdentityResult stored = await users.AddOrUpdatePasskeyAsync(user, passkey).ConfigureAwait(false);
        if (!stored.Succeeded)
        {
            return Invalid("name", string.Join(' ', stored.Errors.Select(e => e.Description)));
        }

        audit.Change("passkey", oldName, name);
        return TypedResults.Ok(PasskeyResponse.From(passkey));
    }

    internal static async Task<Results<NoContent, ProblemHttpResult, UnauthorizedHttpResult>> RemoveAsync(
        string id,
        ClaimsPrincipal principal,
        UserManager<AdminUser> users,
        IAdminAccountEmails emails,
        IAdminAuditContext audit)
    {
        AdminUser? user = await users.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        audit.Target("user", user.Id.ToString(), user.Email);
        UserPasskeyInfo? passkey = PasskeyResponse.TryParseId(id, out byte[] credentialId)
            ? await users.GetPasskeyAsync(user, credentialId).ConfigureAwait(false)
            : null;
        if (passkey is null)
        {
            return NotFoundResult();
        }

        IdentityResult removed = await users.RemovePasskeyAsync(user, credentialId).ConfigureAwait(false);
        if (!removed.Succeeded)
        {
            return NotFoundResult();
        }

        audit.Change("passkey", passkey.Name, null);
        await emails.SendPasskeyChangedAlertAsync(user, added: false, string.IsNullOrWhiteSpace(passkey.Name) ? PasskeyResponse.DefaultName : passkey.Name).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    /// <summary>The passkeys of a user, oldest first.</summary>
    internal static async Task<List<PasskeyResponse>> ListOfAsync(UserManager<AdminUser> users, AdminUser user) =>
        (await users.GetPasskeysAsync(user).ConfigureAwait(false))
            .OrderBy(p => p.CreatedAt)
            .Select(PasskeyResponse.From)
            .ToList();

    /// <summary>The credential as the text Identity verifies: the browser's JSON object (or an already-serialized string).</summary>
    internal static string? CredentialText(JsonElement? credential) =>
        credential switch
        {
            { ValueKind: JsonValueKind.Object } value => value.GetRawText(),
            { ValueKind: JsonValueKind.String } value when !string.IsNullOrWhiteSpace(value.GetString()) => value.GetString(),
            _ => null,
        };

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [message] });

    private static ProblemHttpResult NotFoundResult() =>
        TypedResults.Problem(detail: "The passkey does not exist.", statusCode: StatusCodes.Status404NotFound, title: "Not found");
}
