using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using System.Text.Json;
using System.Text.Json.Serialization;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace CourseScheduling.Api.Tests;

/// <summary>
/// Starts the real application (real controllers, real sign-in, real EF model and migrations) against a THROWAWAY local database,
/// <c>course_scheduling_apitests</c>, created fresh for the test run and dropped afterwards. It reads the local Postgres password from the
/// same user-secret the dev API uses, but only ever to build the connection to that throwaway database. Three guards keep it away from
/// real data: the host must be this machine, the database name is fixed, and the connection the running app actually opened is checked
/// before any test touches it.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestDatabase = "course_scheduling_apitests";
    private string _connection = "";
    private string _admin = "";

    public ApiFactory()
    {
        // Only for the planner showcase (PlannerShowcase.cs): serve the real app on a real port so a browser can use it. Ordinary runs have no port.
        if (int.TryParse(Environment.GetEnvironmentVariable("PLANNER_SHOWCASE_PORT"), out var port)) UseKestrel(port);
    }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    async Task IAsyncLifetime.InitializeAsync()
    {
        var secrets = new ConfigurationBuilder().AddUserSecrets<Program>().Build();
        var baseConnection = secrets.GetConnectionString("Default")
            ?? throw new InvalidOperationException("The local Postgres connection (user-secret ConnectionStrings:Default) is needed to create the throwaway test database.");
        var parsed = new NpgsqlConnectionStringBuilder(baseConnection);
        if (parsed.Host is not ("localhost" or "127.0.0.1" or "::1"))
        {
            throw new InvalidOperationException($"Refusing to run: the Postgres host is '{parsed.Host}', not this machine.");
        }

        _admin = new NpgsqlConnectionStringBuilder(baseConnection) { Database = "postgres" }.ToString();
        _connection = new NpgsqlConnectionStringBuilder(baseConnection) { Database = TestDatabase }.ToString();

        await ExecuteAdminAsync($"DROP DATABASE IF EXISTS {TestDatabase} WITH (FORCE)");
        await ExecuteAdminAsync($"CREATE DATABASE {TestDatabase}");

        // Environment variables outrank the dev user-secret in the configuration order, so they (and only they, for this test process)
        // point the app at the throwaway database. DATABASE_URL would outrank the connection string, so it is cleared.
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", _connection);
        Environment.SetEnvironmentVariable("DATABASE_URL", null);
        Environment.SetEnvironmentVariable("Database__MigrateOnStartup", "true");
        Environment.SetEnvironmentVariable("Auth__LoginAttemptsPerFiveMinutes", "10000");

        // Starting the host runs the real migrations on the new database (Development: Database:MigrateOnStartup).
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
        var opened = db.Database.GetDbConnection().Database;
        if (opened != TestDatabase)
        {
            throw new InvalidOperationException($"Refusing to run: the application opened database '{opened}', not '{TestDatabase}'.");
        }

        // Rooms are shared by every test (global master data).
        db.Rooms.AddRange(Enumerable.Range(1, 6).Select(i => new Room { Code = $"R{i:00}", Type = RoomType.Lecture }));
        await db.SaveChangesAsync();
    }

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
    }

    private bool _dropped;

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (_dropped || _admin.Length == 0) return;
        _dropped = true;
        await ExecuteAdminAsync($"DROP DATABASE IF EXISTS {TestDatabase} WITH (FORCE)");
    }

    private async Task ExecuteAdminAsync(string sql)
    {
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(_admin);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private HttpClient? _signedIn;
    private readonly SemaphoreSlim _signInLock = new(1, 1);

    /// <summary>
    /// A signed-in client: the real sign-in endpoint, with the cookie it hands out. Signed in once and shared, because the dev seed endpoint
    /// rotates the account's security stamp on every call (so a second sign-in would, correctly, end the first client's session).
    /// </summary>
    public async Task<HttpClient> SignedInClientAsync()
    {
        await _signInLock.WaitAsync();
        try
        {
            if (_signedIn is not null) return _signedIn;
            var client = CreateClient();
            var seed = await client.PostAsync("/api/dev-tools/seed-admin", null);
            seed.EnsureSuccessStatusCode();
            var creds = await seed.Content.ReadFromJsonAsync<JsonElement>();
            var login = await client.PostAsJsonAsync("/api/auth/login", new { email = creds.GetProperty("email").GetString(), password = creds.GetProperty("password").GetString() });
            login.EnsureSuccessStatusCode();
            return _signedIn = client;
        }
        finally
        {
            _signInLock.Release();
        }
    }

    public async Task<T> WithDbAsync<T>(Func<SchedulingDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<SchedulingDbContext>());
    }

    public Task WithDbAsync(Func<SchedulingDbContext, Task> action) => WithDbAsync<int>(async db => { await action(db); return 0; });
}

[CollectionDefinition("api")]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>;
