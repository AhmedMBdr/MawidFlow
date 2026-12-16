using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace MawidFlow.IntegrationTests.Fixtures;

public sealed class PostgresTestFixture : IAsyncLifetime
{
    private static readonly string DefaultAdminConnectionString =
        "Host=localhost;Port=5432;Username=postgres;Password=postgres;Database=postgres";

    private readonly string _adminConnectionString;
    private readonly string _databaseName;
    private bool _databaseCreated;

    public string ConnectionString { get; }

    public PostgresTestFixture()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("MAWIDFLOW_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(baseConnectionString))
        {
            baseConnectionString = DefaultAdminConnectionString;
        }

        _databaseName = $"mawidflow_test_{Guid.NewGuid():N}";

        var adminBuilder = new NpgsqlConnectionStringBuilder(baseConnectionString)
        {
            Database = "postgres"
        };
        _adminConnectionString = adminBuilder.ConnectionString;

        var testBuilder = new NpgsqlConnectionStringBuilder(baseConnectionString)
        {
            Database = _databaseName
        };
        ConnectionString = testBuilder.ConnectionString;
    }

    public AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        return new AppDbContext(options);
    }

    public async Task InitializeAsync()
    {
        await using (var adminConn = new NpgsqlConnection(_adminConnectionString))
        {
            await adminConn.OpenAsync();
            await using var createCmd = adminConn.CreateCommand();
            createCmd.CommandText = $"""CREATE DATABASE "{_databaseName}";""";
            await createCmd.ExecuteNonQueryAsync();
            _databaseCreated = true;
        }

        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (!_databaseCreated)
        {
            return;
        }

        await using (var targetConn = new NpgsqlConnection(ConnectionString))
        {
            NpgsqlConnection.ClearPool(targetConn);
        }

        await using var adminConn = new NpgsqlConnection(_adminConnectionString);
        await adminConn.OpenAsync();

        await using (var terminateCmd = adminConn.CreateCommand())
        {
            terminateCmd.CommandText = """
                SELECT pg_terminate_backend(pid)
                FROM pg_stat_activity
                WHERE datname = @db AND pid <> pg_backend_pid();
                """;
            terminateCmd.Parameters.AddWithValue("db", _databaseName);
            await terminateCmd.ExecuteNonQueryAsync();
        }

        await using var dropCmd = adminConn.CreateCommand();
        dropCmd.CommandText = $"""DROP DATABASE IF EXISTS "{_databaseName}";""";
        await dropCmd.ExecuteNonQueryAsync();
    }
}
