using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pos.Application.Auth;
using Pos.Application.Common;

namespace Pos.Infrastructure.Odoo;

/// <summary>
/// Adaptador de <see cref="IUserLockGateway"/>: archiva (active = false) o restaura al usuario en Odoo.
/// Usa una API key de administrador aparte (Odoo:AdminApiKey) porque el usuario técnico de integración
/// no puede modificar usuarios. Sin esa clave, el bloqueo queda solo en el POS.
/// Nunca archiva administradores de Odoo (Ajustes), al usuario técnico ni a los usuarios del sistema,
/// para que unos intentos fallidos no dejen sin acceso a Odoo ni rompan la integración.
/// </summary>
public sealed class OdooUserLockGateway(HttpClient http, IOptions<OdooOptions> options, ILogger<OdooUserLockGateway>? logger = null)
    : IUserLockGateway
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;
    private static readonly HashSet<string> ProtectedLogins = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin", "__system__", "pos_integration", "public", "default",
    };

    private OdooJson2Client? _admin;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.AdminApiKey);

    public async Task<int?> LockAsync(string username, CancellationToken cancellationToken)
    {
        // Los registros solo incluyen el usuario y el motivo; nunca claves ni contraseñas.
        if (!IsConfigured)
        {
            _logger.LogWarning("Usuario {Username} bloqueado en el POS pero no archivado en Odoo: falta Odoo:AdminApiKey.", username);
            return null;
        }

        try
        {
            var user = await FindAsync("login", username, cancellationToken) ?? await FindAsync("name", username, cancellationToken);
            if (user is not { } found)
            {
                _logger.LogInformation("Usuario {Username} bloqueado en el POS; no existe un usuario único en Odoo que archivar.", username);
                return null;
            }

            var isOdooAdmin = await Admin().CallAsync("res.users", "has_group",
                new { ids = new[] { found.Id }, group_ext_id = "base.group_system" }, cancellationToken);
            if (ProtectedLogins.Contains(found.Login) || isOdooAdmin.ValueKind == JsonValueKind.True)
            {
                _logger.LogWarning("Usuario {Username} bloqueado en el POS pero no archivado en Odoo: es un usuario protegido (administrador o técnico).", username);
                return null;
            }

            await SetActiveAsync(found.Id, false, cancellationToken);
            _logger.LogInformation("Usuario {Username} bloqueado en el POS y archivado en Odoo (id {OdooUserId}).", username, found.Id);
            return found.Id;
        }
        catch (IntegrationException error)
        {
            _logger.LogWarning("Usuario {Username} bloqueado en el POS pero no archivado en Odoo: {Kind} ({Reason}).", username, error.Kind, error.Message);
            throw;
        }
    }

    public async Task UnlockAsync(int archivedUserId, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
            throw new IntegrationException(IntegrationFailureKind.Rejected,
                "Falta Odoo:AdminApiKey: no se puede restaurar en Odoo al usuario archivado.");
        await SetActiveAsync(archivedUserId, true, cancellationToken);
    }

    private Task SetActiveAsync(int id, bool active, CancellationToken cancellationToken) =>
        Admin().CallAsync("res.users", "write", new { ids = new[] { id }, vals = new { active } }, cancellationToken);

    private async Task<(int Id, string Login)?> FindAsync(string field, string value, CancellationToken cancellationToken)
    {
        var result = await Admin().CallAsync("res.users", "search_read", new
        {
            domain = new object[]
            {
                new object[] { field, "=ilike", value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") },
                new object[] { "share", "=", false },
            },
            fields = new[] { "id", "login" },
            limit = 2,
        }, cancellationToken);

        if (result.ValueKind != JsonValueKind.Array)
            throw new IntegrationException(IntegrationFailureKind.InvalidResponse, "Odoo devolvió usuarios con formato inesperado.");
        var rows = result.EnumerateArray().ToArray();
        return rows.Length == 1
            ? (rows[0].GetProperty("id").GetInt32(), rows[0].GetProperty("login").GetString() ?? string.Empty)
            : null;
    }

    private OdooJson2Client Admin()
    {
        if (_admin is not null)
            return _admin;
        var o = options.Value;
        _admin = new OdooJson2Client(http, Options.Create(new OdooOptions
        {
            BaseUrl = o.BaseUrl,
            Database = o.Database,
            ApiKey = o.AdminApiKey!,
            PosConfigId = o.PosConfigId,
            TimeoutSeconds = o.TimeoutSeconds,
        }));
        return _admin;
    }
}
