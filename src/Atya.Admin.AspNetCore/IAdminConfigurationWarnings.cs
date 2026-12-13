namespace Atya.Admin;

/// <summary>
/// The configuration problems the platform has noticed (codes <c>ADMW001</c> and up). Each one is logged once, reported by the
/// <c>admin-configuration</c> health check and shown on the System page.
/// </summary>
public interface IAdminConfigurationWarnings
{
    /// <summary>
    /// Gets the warnings that apply now: those noticed while handling requests first, then those found at startup.
    /// </summary>
    IReadOnlyList<AdminConfigurationWarning> Current { get; }
}

/// <summary>One configuration warning.</summary>
/// <param name="Code">The stable code, for example <c>ADMW001</c>.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Action">What to do about it.</param>
public sealed record AdminConfigurationWarning(string Code, string Message, string Action);
