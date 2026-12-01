using System.Net;
using System.Text;
using System.Text.Json;
using Pos.Application.Auth;
using Pos.Application.Common;
using Pos.Infrastructure.Odoo;

namespace Pos.UnitTests.Infrastructure;

/// <summary>Login del POS con usuarios de Odoo: credenciales, rol por grupo de Punto de Venta y fallos de Odoo.</summary>
public sealed class OdooOperatorDirectoryTests
{
    private sealed record FakeUser(int Id, string Login, string Name, string Password, params string[] Groups);

    private static readonly FakeUser[] Users =
    [
        new(10, "jefe@pos.test", "Jefe", "jefe-pass", OdooOperatorDirectory.PosManagerGroup, OdooOperatorDirectory.PosUserGroup),
        new(11, "sistemas@pos.test", "Sistemas", "sis-pass", OdooOperatorDirectory.SettingsGroup),
        new(12, "jose@pos.test", "jose", "jose-pass", OdooOperatorDirectory.PosUserGroup),
        new(13, "contador@pos.test", "Contador", "cont-pass"),
        new(14, "ana1@pos.test", "Ana", "ana-pass", OdooOperatorDirectory.PosUserGroup),
        new(15, "ana2@pos.test", "Ana", "ana-pass", OdooOperatorDirectory.PosUserGroup),
    ];

    /// <summary>Odoo simulado: search_read por login/nombre (=ilike), /web/session/authenticate y has_group.</summary>
    private static StubHttpHandler FakeOdoo() => new(async request =>
    {
        var path = request.RequestUri!.AbsolutePath;
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
        var root = body.RootElement;

        if (path == "/json/2/res.users/search_read")
        {
            var clause = root.GetProperty("domain")[0];
            var field = clause[0].GetString();
            var value = clause[2].GetString()!.Replace("\\_", "_").Replace("\\%", "%").Replace("\\\\", "\\");
            var rows = Users
                .Where(u => string.Equals(field == "login" ? u.Login : u.Name, value, StringComparison.OrdinalIgnoreCase))
                .Select(u => new { id = u.Id, login = u.Login });
            return Ok(JsonSerializer.Serialize(rows));
        }

        if (path == "/web/session/authenticate")
        {
            var p = root.GetProperty("params");
            Assert.Equal("pos_db", p.GetProperty("db").GetString());
            var user = Users.FirstOrDefault(u => u.Login == p.GetProperty("login").GetString() && u.Password == p.GetProperty("password").GetString());
            return Ok(user is null
                ? """{"jsonrpc":"2.0","id":null,"error":{"code":200,"message":"Odoo Server Error","data":{"name":"odoo.exceptions.AccessDenied"}}}"""
                : JsonSerializer.Serialize(new { jsonrpc = "2.0", id = (int?)null, result = new { uid = user.Id, db = "pos_db" } }));
        }

        if (path == "/json/2/res.users/has_group")
        {
            var id = root.GetProperty("ids")[0].GetInt32();
            var group = root.GetProperty("group_ext_id").GetString()!;
            return Ok(Users.Single(u => u.Id == id).Groups.Contains(group) ? "true" : "false");
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    });

    private static HttpResponseMessage Ok(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static OdooOperatorDirectory Create(StubHttpHandler handler) => new(
        handler.CreateClient(),
        new HttpClient(handler) { BaseAddress = new Uri("http://odoo.test/") },
        StubHttpHandler.Options());

    [Fact]
    public async Task Pos_user_logs_in_as_cashier_with_odoo_login()
    {
        var result = await Create(FakeOdoo()).AuthenticateAsync("jose@pos.test", "jose-pass", CancellationToken.None);

        Assert.Equal(new AuthenticatedOperator("jose@pos.test", OperatorRoles.Cashier), result);
    }

    [Fact]
    public async Task Exact_user_name_is_accepted_and_token_uses_the_odoo_login()
    {
        var result = await Create(FakeOdoo()).AuthenticateAsync("JOSE", "jose-pass", CancellationToken.None);

        Assert.Equal(new AuthenticatedOperator("jose@pos.test", OperatorRoles.Cashier), result);
    }

    [Theory]
    [InlineData("jefe@pos.test", "jefe-pass")]
    [InlineData("sistemas@pos.test", "sis-pass")]
    public async Task Pos_manager_or_settings_user_logs_in_as_admin(string login, string password)
    {
        var result = await Create(FakeOdoo()).AuthenticateAsync(login, password, CancellationToken.None);

        Assert.Equal(OperatorRoles.Admin, result?.Role);
    }

    [Theory]
    [InlineData("jose@pos.test", "otra-clave")]   // contraseña incorrecta
    [InlineData("nadie@pos.test", "x")]           // usuario inexistente
    [InlineData("contador@pos.test", "cont-pass")] // sin permisos de Punto de Venta
    [InlineData("Ana", "ana-pass")]               // nombre ambiguo
    [InlineData("%", "jose-pass")]                // comodines no permiten coincidencias parciales
    public async Task Invalid_unknown_ambiguous_or_non_pos_users_are_rejected(string username, string password)
    {
        Assert.Null(await Create(FakeOdoo()).AuthenticateAsync(username, password, CancellationToken.None));
    }

    [Fact]
    public async Task Password_is_validated_against_odoo_and_not_sent_to_json2()
    {
        var handler = FakeOdoo();
        await Create(handler).AuthenticateAsync("jose@pos.test", "jose-pass", CancellationToken.None);

        // La última llamada es has_group (JSON-2) y no lleva la contraseña del operador.
        Assert.Equal("/json/2/res.users/has_group", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.DoesNotContain("jose-pass", handler.LastBody);
    }

    [Fact]
    public async Task Odoo_down_is_reported_as_unavailable()
    {
        var handler = new StubHttpHandler(_ => throw new HttpRequestException("conexión rechazada"));

        var error = await Assert.ThrowsAsync<IntegrationException>(() =>
            Create(handler).AuthenticateAsync("jose@pos.test", "jose-pass", CancellationToken.None));

        Assert.Equal(IntegrationFailureKind.Unavailable, error.Kind);
    }

    [Fact]
    public async Task Odoo_server_error_on_authenticate_is_reported_as_unavailable()
    {
        var odoo = FakeOdoo();
        var handler = new StubHttpHandler(async request => request.RequestUri!.AbsolutePath == "/web/session/authenticate"
            ? new HttpResponseMessage(HttpStatusCode.BadGateway)
            : await InvokeAsync(odoo, request));

        var error = await Assert.ThrowsAsync<IntegrationException>(() =>
            Create(handler).AuthenticateAsync("jose@pos.test", "jose-pass", CancellationToken.None));

        Assert.Equal(IntegrationFailureKind.Unavailable, error.Kind);
    }

    private static Task<HttpResponseMessage> InvokeAsync(StubHttpHandler handler, HttpRequestMessage request) =>
        new HttpMessageInvoker(handler).SendAsync(request, CancellationToken.None);
}
