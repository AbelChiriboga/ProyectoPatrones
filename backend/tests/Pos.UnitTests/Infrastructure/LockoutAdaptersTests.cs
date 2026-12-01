using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Pos.Application.Auth;
using Pos.Infrastructure.Odoo;
using Pos.Infrastructure.Security;

namespace Pos.UnitTests.Infrastructure;

public sealed class FileLoginAttemptStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pos-lockout-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "attempts.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Counters_and_locks_survive_a_new_instance_like_an_api_restart()
    {
        var store = new FileLoginAttemptStore(FilePath);
        store.RecordFailure("jose");
        store.RecordFailure("jose");
        store.MarkLocked("jose", DateTimeOffset.UnixEpoch, 12);

        var reopened = new FileLoginAttemptStore(FilePath).Get("jose");

        Assert.Equal(new LoginAttemptState(2, DateTimeOffset.UnixEpoch, 12), reopened);
        Assert.DoesNotContain("password", File.ReadAllText(FilePath), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Remove_returns_previous_state_and_unknown_users_have_no_failures()
    {
        var store = new FileLoginAttemptStore(FilePath);
        Assert.Equal(LoginAttemptState.None, store.Get("nadie"));
        Assert.Null(store.Remove("nadie"));

        store.RecordFailure("ana");
        Assert.Equal(1, store.Remove("ana")!.FailedAttempts);
        Assert.Equal(LoginAttemptState.None, store.Get("ana"));
    }

    [Fact]
    public async Task Concurrent_failures_are_not_lost()
    {
        var store = new FileLoginAttemptStore(FilePath);
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => store.RecordFailure("jose"))));
        Assert.Equal(20, store.Get("jose").FailedAttempts);
    }
}

public sealed class OdooUserLockGatewayTests
{
    private sealed record User(int Id, string Login, bool IsOdooAdmin = false);

    private static readonly User[] Users = [new(12, "jose@pos.test"), new(2, "admin", true), new(10, "jefe@pos.test", true), new(5, "pos_integration")];

    private sealed class ListLogger : Microsoft.Extensions.Logging.ILogger<OdooUserLockGateway>
    {
        public List<(Microsoft.Extensions.Logging.LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private static (OdooUserLockGateway Gateway, List<(string Path, string Body, string? Auth)> Calls) Create(string? adminKey = "clave-admin", ListLogger? logger = null, bool odooDown = false)
    {
        var calls = new List<(string, string, string?)>();
        var handler = new StubHttpHandler(async request =>
        {
            var body = await request.Content!.ReadAsStringAsync();
            var path = request.RequestUri!.AbsolutePath;
            if (odooDown) throw new HttpRequestException("conexión rechazada");
            calls.Add((path, body, request.Headers.Authorization?.Parameter));
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            string response = path switch
            {
                "/json/2/res.users/search_read" => JsonSerializer.Serialize(Users
                    .Where(u => root.GetProperty("domain")[0][0].GetString() == "login"
                                && string.Equals(u.Login, root.GetProperty("domain")[0][2].GetString()!.Replace("\\_", "_"), StringComparison.OrdinalIgnoreCase))
                    .Select(u => new { id = u.Id, login = u.Login })),
                "/json/2/res.users/has_group" => Users.Single(u => u.Id == root.GetProperty("ids")[0].GetInt32()).IsOdooAdmin ? "true" : "false",
                "/json/2/res.users/write" => "true",
                _ => "null",
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        });
        var options = Options.Create(new OdooOptions { BaseUrl = "http://odoo.test", Database = "pos_db", ApiKey = "clave-integracion", AdminApiKey = adminKey });
        return (new OdooUserLockGateway(new HttpClient(handler) { BaseAddress = new Uri("http://odoo.test/") }, options, logger), calls);
    }

    [Fact]
    public async Task Lock_archives_the_odoo_user_with_the_admin_key()
    {
        var (gateway, calls) = Create();

        Assert.Equal(12, await gateway.LockAsync("JOSE@pos.test", CancellationToken.None));

        var write = calls.Single(c => c.Path == "/json/2/res.users/write");
        Assert.Contains("\"active\":false", write.Body);
        Assert.All(calls, c => Assert.Equal("clave-admin", c.Auth));
    }

    [Fact]
    public async Task Unlock_restores_the_archived_user()
    {
        var (gateway, calls) = Create();
        await gateway.UnlockAsync(12, CancellationToken.None);
        Assert.Contains("\"active\":true", calls.Single().Body);
    }

    [Theory]
    [InlineData("admin")]           // administrador de Odoo / login protegido
    [InlineData("jefe@pos.test")]   // usuario con Ajustes
    [InlineData("pos_integration")] // usuario técnico de la API
    [InlineData("solo-config")]     // operador configurado sin usuario en Odoo
    public async Task Protected_or_unknown_users_are_never_archived(string username)
    {
        var (gateway, calls) = Create();
        Assert.Null(await gateway.LockAsync(username, CancellationToken.None));
        Assert.DoesNotContain(calls, c => c.Path == "/json/2/res.users/write");
    }

    [Fact]
    public async Task Missing_admin_key_logs_a_warning_without_secrets()
    {
        var logger = new ListLogger();
        var (gateway, _) = Create(adminKey: null, logger: logger);

        await gateway.LockAsync("juan@pos.test", CancellationToken.None);

        var warning = Assert.Single(logger.Entries, e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
        Assert.Contains("juan@pos.test", warning.Message);
        Assert.Contains("Odoo:AdminApiKey", warning.Message);
        Assert.DoesNotContain("clave-integracion", warning.Message);
    }

    [Fact]
    public async Task Odoo_failure_while_archiving_logs_a_warning_and_is_rethrown()
    {
        var logger = new ListLogger();
        var (gateway, _) = Create(logger: logger, odooDown: true);

        await Assert.ThrowsAsync<Pos.Application.Common.IntegrationException>(() => gateway.LockAsync("jose@pos.test", CancellationToken.None));

        var warning = Assert.Single(logger.Entries, e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
        Assert.Contains("no archivado en Odoo", warning.Message);
        Assert.DoesNotContain("clave-admin", warning.Message);
    }

    [Fact]
    public async Task Protected_user_lock_is_logged_as_not_archived()
    {
        var logger = new ListLogger();
        var (gateway, _) = Create(logger: logger);

        await gateway.LockAsync("jefe@pos.test", CancellationToken.None);

        Assert.Contains(logger.Entries, e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning && e.Message.Contains("protegido"));
    }

    [Fact]
    public async Task Without_admin_key_lock_is_pos_only_and_odoo_is_not_called()
    {
        var (gateway, calls) = Create(adminKey: null);
        Assert.Null(await gateway.LockAsync("jose@pos.test", CancellationToken.None));
        Assert.Empty(calls);
        await Assert.ThrowsAsync<Pos.Application.Common.IntegrationException>(() => gateway.UnlockAsync(12, CancellationToken.None));
    }
}
