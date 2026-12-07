using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Atya.Admin.Identity;

/// <summary>
/// The framework's passkey handler with one change: the relying party's display name (<c>rp.name</c>, shown by the browser and the
/// authenticator) is "Atya Admin" instead of the host name. Identity has no option for it. Everything else, including all verification, is the framework's.
/// </summary>
internal sealed class AdminPasskeyHandler(IPasskeyHandler<AdminUser> inner) : IPasskeyHandler<AdminUser>
{
    /// <summary>The relying party display name.</summary>
    public const string RelyingPartyName = "Atya Admin";

    public async Task<PasskeyCreationOptionsResult> MakeCreationOptionsAsync(PasskeyUserEntity userEntity, HttpContext httpContext)
    {
        PasskeyCreationOptionsResult result = await inner.MakeCreationOptionsAsync(userEntity, httpContext).ConfigureAwait(false);
        if (JsonNode.Parse(result.CreationOptionsJson) is JsonObject { } options && options["rp"] is JsonObject rp)
        {
            rp["name"] = RelyingPartyName;
            return new PasskeyCreationOptionsResult { CreationOptionsJson = options.ToJsonString(), AttestationState = result.AttestationState };
        }

        return result;
    }

    public Task<PasskeyRequestOptionsResult> MakeRequestOptionsAsync(AdminUser? user, HttpContext httpContext) =>
        inner.MakeRequestOptionsAsync(user, httpContext);

    public Task<PasskeyAttestationResult> PerformAttestationAsync(PasskeyAttestationContext context) =>
        inner.PerformAttestationAsync(context);

    public Task<PasskeyAssertionResult<AdminUser>> PerformAssertionAsync(PasskeyAssertionContext context) =>
        inner.PerformAssertionAsync(context);
}
