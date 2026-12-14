using System.Text;
using Atya.Admin.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Data;

/// <summary>Set while a command runs that must not need a database, so the data source takes a placeholder.</summary>
internal sealed class AdminOfflineState
{
    public bool IsOffline { get; set; }
}

/// <summary>The <c>atya-admin</c> commands of an application.</summary>
internal static class AdminCommandLine
{
    internal const string Name = "atya-admin";

    internal const string Usage =
        """
        Usage: atya-admin sql --output <folder>

          sql    Writes one idempotent SQL script per database schema to <folder>. Needs no database.
        """;

    // A misspelled "atya-admn" must not start the web server, for example in a deployment step.
    public static bool IsCommand(IReadOnlyList<string> args) =>
        args.Count > 0 && args[0].StartsWith("atya", StringComparison.OrdinalIgnoreCase);

    public static int Run(IServiceProvider services, IReadOnlyList<string> args, TextWriter output, TextWriter error)
    {
        if (args.Count < 2 || args[0] != Name || args[1] != "sql" || ParseOutput(args.Skip(2).ToArray()) is not { } folder)
        {
            error.WriteLine(Usage);
            return 2;
        }

        try
        {
            foreach (string file in WriteScripts(services, folder))
            {
                output.WriteLine(file);
            }

            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"Could not write the scripts: {exception.Message}");
            return 1;
        }
    }

    /// <summary>Writes <c>{schema}.sql</c> for the identity schema and every module database, and returns the full paths.</summary>
    public static IReadOnlyList<string> WriteScripts(IServiceProvider services, string folder)
    {
        services.GetRequiredService<AdminOfflineState>().IsOffline = true;

        using IServiceScope scope = services.CreateScope();
        var scripts = new List<(string Schema, string Sql)>
        {
            (AdminIdentityDbContext.Schema, AdminDatabase.ScriptMigrations(scope.ServiceProvider.GetRequiredService<AdminIdentityDbContext>())),
        };
        foreach (IAdminModuleDatabase database in scope.ServiceProvider.GetServices<IAdminModuleDatabase>())
        {
            if (scripts.Any(script => string.Equals(script.Schema, database.Schema, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Two module databases use the schema '{database.Schema}'. Every module owns its own schema.");
            }

            scripts.Add((database.Schema, database.ScriptMigrations()));
        }

        string directory = Directory.CreateDirectory(folder).FullName;
        var files = new List<string>(scripts.Count);
        foreach ((string schema, string sql) in scripts)
        {
            string file = Path.Combine(directory, schema + ".sql");
            // No byte order mark: psql on Windows would otherwise need PGCLIENTENCODING.
            File.WriteAllText(file, sql, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            files.Add(file);
        }

        return files;
    }

    // "--output <folder>" or "--output=<folder>"; the host's own switches may stand next to it.
    private static string? ParseOutput(string[] options)
    {
        string? folder = null;
        for (int i = 0; i < options.Length; i++)
        {
            string[] parts = options[i].Split('=', 2);
            string? value = parts.Length == 2 ? parts[1] : ++i < options.Length ? options[i] : null;
            if (string.IsNullOrWhiteSpace(value) || value.StartsWith("--", StringComparison.Ordinal))
            {
                return null;
            }

            switch (parts[0])
            {
                case "--output":
                    folder = value;
                    break;
                case "--environment" or "--contentRoot" or "--applicationName":
                    break;
                default:
                    return null;
            }
        }

        return folder;
    }
}
