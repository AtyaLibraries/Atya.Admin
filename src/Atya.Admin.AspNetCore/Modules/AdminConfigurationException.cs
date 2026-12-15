namespace Atya.Admin.Modules;

/// <summary>
/// The admin platform is configured incorrectly. <see cref="ErrorId"/> identifies the rule (for example <c>ADM0002</c>).
/// </summary>
public sealed class AdminConfigurationException : Exception
{
    /// <summary>Creates the exception.</summary>
    public AdminConfigurationException()
        : this("ADM0000", "The admin platform is configured incorrectly.")
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    public AdminConfigurationException(string message)
        : this("ADM0000", message)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public AdminConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
        ErrorId = "ADM0000";
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="errorId">The rule id, for example <c>ADM0002</c>.</param>
    /// <param name="message">What is wrong and how to fix it.</param>
    public AdminConfigurationException(string errorId, string message)
        : base($"{errorId}: {message}")
    {
        ErrorId = errorId;
    }

    /// <summary>Gets the rule id.</summary>
    public string ErrorId { get; }
}

/// <summary>Error ids raised at startup.</summary>
public static class AdminErrorIds
{
    /// <summary>Module id is not kebab-case.</summary>
    public const string InvalidModuleId = "ADM0001";

    /// <summary>Two modules share an id.</summary>
    public const string DuplicateModuleId = "ADM0002";

    /// <summary>A required module is not registered.</summary>
    public const string MissingDependency = "ADM0003";

    /// <summary>Modules depend on each other in a cycle.</summary>
    public const string DependencyCycle = "ADM0004";

    /// <summary>Two navigation items share an id.</summary>
    public const string DuplicateNavigationId = "ADM0005";

    /// <summary>Two admin endpoints clash, or a host endpoint is mapped under the admin API prefix.</summary>
    public const string RouteConflict = "ADM0006";

    /// <summary>Two permissions share a name.</summary>
    public const string DuplicatePermission = "ADM0007";

    /// <summary>A permission name is malformed or does not start with its module id.</summary>
    public const string InvalidPermissionName = "ADM0008";

    /// <summary>A module endpoint has no permission of its own, or requires an undeclared permission.</summary>
    public const string UnprotectedEndpoint = "ADM0009";

    /// <summary>A navigation item requires an undeclared permission.</summary>
    public const string UndeclaredNavigationPermission = "ADM0010";

    /// <summary>A setting key is malformed, does not start with its module id, or looks like a secret.</summary>
    public const string InvalidSettingKey = "ADM0011";

    /// <summary>Two settings share a key.</summary>
    public const string DuplicateSetting = "ADM0012";

    /// <summary>A setting definition is invalid: bad default, Choice without options, Min above Max, or an undeclared permission.</summary>
    public const string InvalidSettingDefinition = "ADM0013";

    /// <summary>A state-changing admin endpoint has no <c>.Audited(...)</c> action.</summary>
    public const string UnauditedEndpoint = "ADM0014";

    /// <summary>An email template is invalid: bad key or prefix, duplicate key, or placeholders that do not match the declared ones.</summary>
    public const string InvalidEmailTemplate = "ADM0015";

    /// <summary>A profile field key is malformed, does not start with its module id, or looks like a secret.</summary>
    public const string InvalidProfileFieldKey = "ADM0016";

    /// <summary>Two profile fields share a key.</summary>
    public const string DuplicateProfileField = "ADM0017";

    /// <summary>A profile field definition is invalid: empty label, Min/Max/MaxLength/Options on the wrong type or out of range, or an undefined EditableBy.</summary>
    public const string InvalidProfileFieldDefinition = "ADM0018";

    /// <summary>Profile fields are declared but the Users module is not added.</summary>
    public const string ProfileFieldsWithoutUsersModule = "ADM0019";

    /// <summary>A page id is malformed or does not start with its module id, or a page id or route is declared twice.</summary>
    public const string InvalidPageId = "ADM0020";

    /// <summary>A page definition is invalid: bad or reserved route, undeclared permission, empty title or label, no columns or fields, a format that does not fit, a choice without options, or an unresolvable placeholder.</summary>
    public const string InvalidPageDefinition = "ADM0021";

    /// <summary>A page uses an endpoint that the module does not map with that HTTP method.</summary>
    public const string UnknownPageEndpoint = "ADM0022";

    /// <summary>The Data Protection certificate cannot be used: two of them are configured, the file or thumbprint is not found, the password is wrong, or there is no private key.</summary>
    public const string InvalidDataProtectionCertificate = "ADM0023";

    /// <summary><c>Admin:ForwardedHeaders</c> is enabled without any trusted proxy, or a proxy address or network is malformed.</summary>
    public const string InvalidForwardedHeaders = "ADM0024";

    /// <summary>A navigation item names an icon the admin UI does not have.</summary>
    public const string UnknownNavigationIcon = "ADM0025";
}
