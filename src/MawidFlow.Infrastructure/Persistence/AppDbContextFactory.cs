using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace MawidFlow.Infrastructure.Persistence;

public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var basePath = Directory.GetCurrentDirectory();
        var configBuilder = new ConfigurationBuilder()
            .SetBasePath(basePath)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Development.json", optional: true);

        var apiPath = Path.Combine(basePath, "src", "MawidFlow.Api");
        if (Directory.Exists(apiPath))
        {
            configBuilder
                .AddJsonFile(Path.Combine(apiPath, "appsettings.json"), optional: true)
                .AddJsonFile(Path.Combine(apiPath, "appsettings.Development.json"), optional: true);
        }

        var configuration = configBuilder
            .AddEnvironmentVariables()
            .Build();

        var connectionString =
            configuration.GetConnectionString("Migrations")
            ?? configuration.GetConnectionString("Default")
            ?? "Host=localhost;Port=5432;Database=mawidflow_design;Username=postgres;Password=postgres";

        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
        optionsBuilder.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName));

        return new AppDbContext(optionsBuilder.Options);
    }
}
