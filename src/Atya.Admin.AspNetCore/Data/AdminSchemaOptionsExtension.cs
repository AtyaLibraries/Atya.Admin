using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Data;

/// <summary>
/// Makes the module's schema the default schema of its model, so a module DbContext does not have to say it.
/// A <c>HasDefaultSchema</c> in <c>OnModelCreating</c> still wins.
/// </summary>
internal sealed class AdminSchemaOptionsExtension(string schema) : IDbContextOptionsExtension
{
    private ExtensionInfo? info;

    public string Schema { get; } = schema;

    public DbContextOptionsExtensionInfo Info => info ??= new ExtensionInfo(this);

    public static DbContextOptionsBuilder Apply(DbContextOptionsBuilder options, string schema)
    {
        ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(new AdminSchemaOptionsExtension(schema));
        return options;
    }

    public void ApplyServices(IServiceCollection services) =>
        new EntityFrameworkServicesBuilder(services).TryAdd<IConventionSetPlugin, AdminSchemaConventionPlugin>();

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(AdminSchemaOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => string.Empty;

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo)
        {
        }
    }
}

internal sealed class AdminSchemaConventionPlugin(IDbContextOptions options) : IConventionSetPlugin
{
    public ConventionSet ModifyConventions(ConventionSet conventionSet)
    {
        if (options.FindExtension<AdminSchemaOptionsExtension>() is { } extension)
        {
            conventionSet.ModelInitializedConventions.Add(new DefaultSchemaConvention(extension.Schema));
        }

        return conventionSet;
    }

    private sealed class DefaultSchemaConvention(string schema) : IModelInitializedConvention
    {
        public void ProcessModelInitialized(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context) =>
            modelBuilder.HasDefaultSchema(schema);
    }
}
