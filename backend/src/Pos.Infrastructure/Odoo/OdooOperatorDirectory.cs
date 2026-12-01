using System.Text.Json;
using Microsoft.Extensions.Options;
using Pos.Application.Auth;
using Pos.Application.Common;

namespace Pos.Infrastructure.Odoo;

/// <summary>
/// Adaptador de <see cref="IOperatorDirectory"/> sobre los usuarios de Odoo (res.users).
/// 1. Resuelve el usuario por login exacto (p. ej. el correo) o, si no existe, por nombre exacto no ambiguo.
/// 2. Valida la contraseña con POST /web/session/authenticate (la contraseña nunca se guarda en el backend).
/// 3. Asigna el rol según los grupos de Punto de Venta: Administrador (o Ajustes) → Admin; Usuario → Cashier.
///    Un usuario sin permisos de Punto de Venta no puede entrar al POS.
/// </summary>
public sealed class OdooOperatorDirectory(OdooJson2Client odoo, HttpClient http, IOptions<OdooOptions> options) : IOperatorDirectory
{
    internal const string PosManagerGroup = "point_of_sale.group_pos_manager";
    internal const string SettingsGroup = "base.group_system";
    internal const string PosUserGroup = "point_of_sale.group_pos_user";

    public async Task<AuthenticatedOperator?> AuthenticateAsync(string username, string password, CancellationToken cancellationToken)
    {
        var user = await FindUserAsync("login", username, cancellationToken)
                   ?? await FindUserAsync("name", username, cancellationToken);
        if (user is null)
            return null;

        var (id, login) = user.Value;
        if (await AuthenticateUidAsync(login, password, cancellationToken) != id)
            return null;

        var role = await ResolveRoleAsync(id, cancellationToken);
        return role is null ? null : new AuthenticatedOperator(login, role);
    }

    /// <summary>Busca un único usuario interno activo cuyo campo coincide exactamente (sin distinguir mayúsculas).</summary>
    private async Task<(int Id, string Login)?> FindUserAsync(string field, string value, CancellationToken cancellationToken)
    {
        var result = await odoo.CallAsync("res.users", "search_read", new
        {
            domain = new object[]
            {
                new object[] { field, "=ilike", EscapeLike(value) },
                new object[] { "share", "=", false },
            },
            fields = new[] { "id", "login" },
            limit = 2,
        }, cancellationToken);

        if (result.ValueKind != JsonValueKind.Array)
            throw new IntegrationException(IntegrationFailureKind.InvalidResponse, "Odoo devolvió usuarios con formato inesperado.");

        var rows = result.EnumerateArray().ToArray();
        if (rows.Length != 1)
            return null; // inexistente o ambiguo

        try
        {
            return (rows[0].GetProperty("id").GetInt32(), rows[0].GetProperty("login").GetString() ?? string.Empty);
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new IntegrationException(IntegrationFailureKind.InvalidResponse, "Odoo devolvió un usuario con formato inesperado.", error);
        }
    }

    /// <summary>Valida login y contraseña contra Odoo; devuelve el uid o null si Odoo los rechaza.</summary>
    private async Task<int?> AuthenticateUidAsync(string login, string password, CancellationToken cancellationToken)
    {
        var payload = new
        {
            jsonrpc = "2.0",
            method = "call",
            @params = new { db = options.Value.Database, login, password },
        };

        HttpResponseMessage response;
        try
        {
            // Content-Length explícito: Odoo ignora los cuerpos "chunked".
            using var content = new StringContent(JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json");
            response = await http.PostAsync("web/session/authenticate", content, cancellationToken);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IntegrationException(IntegrationFailureKind.Timeout, "Odoo no respondió a tiempo al validar el usuario.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new IntegrationException(IntegrationFailureKind.Unavailable, "No fue posible comunicarse con Odoo para validar el usuario.", ex);
        }

        using (response)
        {
            if ((int)response.StatusCode >= 500)
                throw new IntegrationException(IntegrationFailureKind.Unavailable, $"Odoo no está disponible (HTTP {(int)response.StatusCode}).");
            if (!response.IsSuccessStatusCode)
                return null;

            try
            {
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                // Credenciales inválidas: Odoo responde {"error": {... AccessDenied ...}} con HTTP 200.
                if (document.RootElement.TryGetProperty("result", out var result)
                    && result.ValueKind == JsonValueKind.Object
                    && result.TryGetProperty("uid", out var uid)
                    && uid.ValueKind == JsonValueKind.Number)
                    return uid.GetInt32();
                return null;
            }
            catch (JsonException ex)
            {
                throw new IntegrationException(IntegrationFailureKind.InvalidResponse, "Odoo devolvió una respuesta que no es JSON al validar el usuario.", ex);
            }
        }
    }

    // =ilike interpreta % y _ como comodines: se escapan para exigir coincidencia exacta.
    private static string EscapeLike(string value) => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private async Task<string?> ResolveRoleAsync(int userId, CancellationToken cancellationToken)
    {
        if (await HasGroupAsync(userId, PosManagerGroup, cancellationToken) || await HasGroupAsync(userId, SettingsGroup, cancellationToken))
            return OperatorRoles.Admin;
        if (await HasGroupAsync(userId, PosUserGroup, cancellationToken))
            return OperatorRoles.Cashier;
        return null;
    }

    private async Task<bool> HasGroupAsync(int userId, string group, CancellationToken cancellationToken)
    {
        var result = await odoo.CallAsync("res.users", "has_group", new { ids = new[] { userId }, group_ext_id = group }, cancellationToken);
        return result.ValueKind == JsonValueKind.True;
    }
}
