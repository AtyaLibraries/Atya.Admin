using Atya.Admin.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

namespace Atya.Admin;

/// <summary>Runs an application that uses the Atya Admin platform.</summary>
public static class AdminHostExtensions
{
    /// <summary>
    /// Use it instead of <c>app.RunAsync()</c>. When the command line starts with <c>atya-admin</c>, it runs that command
    /// and returns without starting the web server: <c>atya-admin sql --output &lt;folder&gt;</c> writes one idempotent
    /// SQL script per database schema, without connecting to a database. Otherwise it runs the app.
    /// A failed command sets <see cref="Environment.ExitCode"/> to a non-zero value.
    /// </summary>
    /// <param name="app">The application, after <c>MapAtyaAdmin()</c>.</param>
    /// <param name="args">The command line arguments; by default those of the process.</param>
    /// <returns>A task that completes when the command is done or the app has stopped.</returns>
    public static async Task RunAtyaAdminAsync(this WebApplication app, string[]? args = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        args ??= Environment.GetCommandLineArgs().Skip(1).ToArray();

        if (!AdminCommandLine.IsCommand(args))
        {
            await app.RunAsync().ConfigureAwait(false);
            return;
        }

        await using (app.ConfigureAwait(false))
        {
            int exitCode = AdminCommandLine.Run(app.Services, args, Console.Out, Console.Error);
            if (exitCode != 0)
            {
                Environment.ExitCode = exitCode;
            }
        }
    }
}
