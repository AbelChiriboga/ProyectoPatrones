using Pos.Application.Common;

namespace Pos.Application.Auth;

/// <summary>Verifica credenciales y devuelve el operador autenticado, o null si no son válidas.</summary>
public interface IOperatorCredentialVerifier
{
    Task<AuthenticatedOperator?> VerifyAsync(string username, string password, CancellationToken cancellationToken);
}

/// <summary>Estado de intentos fallidos de un usuario.</summary>
public sealed record LoginAttemptState(int FailedAttempts, DateTimeOffset? LockedAt, int? ArchivedOdooUserId)
{
    public static readonly LoginAttemptState None = new(0, null, null);
    public bool IsLocked => LockedAt is not null;
}

/// <summary>Puerto de salida: almacén durable de intentos fallidos y bloqueos (clave = usuario normalizado).</summary>
public interface ILoginAttemptStore
{
    LoginAttemptState Get(string key);
    /// <summary>Suma un intento fallido de forma atómica y devuelve el estado resultante.</summary>
    LoginAttemptState RecordFailure(string key);
    void MarkLocked(string key, DateTimeOffset lockedAt, int? archivedOdooUserId);
    /// <summary>Elimina el registro del usuario y devuelve el estado previo (null si no había).</summary>
    LoginAttemptState? Remove(string key);
}

/// <summary>Puerto de salida: bloquea o restaura al usuario en el sistema externo (archivar en Odoo).</summary>
public interface IUserLockGateway
{
    /// <summary>Archiva al usuario si corresponde; devuelve el id archivado o null si no aplica.</summary>
    Task<int?> LockAsync(string username, CancellationToken cancellationToken);
    Task UnlockAsync(int archivedUserId, CancellationToken cancellationToken);
}

public sealed class LockoutOptions
{
    public const string SectionName = "Auth:Lockout";
    public int MaxFailedAttempts { get; set; } = 3;
}

/// <summary>La cuenta está bloqueada por intentos fallidos (se traduce a HTTP 423).</summary>
public sealed class AccountLockedException(string message) : Exception(message)
{
    public string Code => "auth.locked";
}

/// <summary>Cadena de responsabilidad: operadores configurados y, si no coinciden, usuarios de Odoo.</summary>
public sealed class ChainedOperatorAuthenticator(IOperatorAuthenticator configured, IOperatorDirectory? directory = null)
    : IOperatorCredentialVerifier
{
    public async Task<AuthenticatedOperator?> VerifyAsync(string username, string password, CancellationToken cancellationToken)
    {
        if (configured.IsValid(username, password))
            return new AuthenticatedOperator(username, configured.GetRole(username) ?? OperatorRoles.Cashier);

        return directory is null ? null : await directory.AuthenticateAsync(username, password, cancellationToken);
    }
}

/// <summary>
/// Decorator: añade bloqueo tras N intentos fallidos a cualquier verificador de credenciales.
/// Cuenta fallos por usuario (exista o no, para no revelar qué usuarios existen); al llegar al máximo
/// bloquea el login en el POS y archiva al usuario en Odoo. Un login correcto reinicia el contador.
/// Los fallos de comunicación con Odoo no cuentan como intentos.
/// </summary>
public sealed class LockoutOperatorAuthenticator(
    IOperatorCredentialVerifier inner,
    ILoginAttemptStore store,
    IUserLockGateway lockGateway,
    LockoutOptions options,
    TimeProvider? clock = null) : IOperatorCredentialVerifier
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public static string KeyFor(string username) => username.Trim().ToLowerInvariant();

    public async Task<AuthenticatedOperator?> VerifyAsync(string username, string password, CancellationToken cancellationToken)
    {
        var key = KeyFor(username);
        if (store.Get(key).IsLocked)
            throw Locked();

        var result = await inner.VerifyAsync(username, password, cancellationToken);
        if (result is not null)
        {
            if (store.Get(key).FailedAttempts > 0)
                store.Remove(key);
            return result;
        }

        var max = Math.Max(1, options.MaxFailedAttempts);
        var remaining = max - store.RecordFailure(key).FailedAttempts;
        if (remaining > 0)
            throw new AuthenticationFailedException("auth.invalid_credentials",
                $"Usuario o contraseña incorrectos. {(remaining == 1 ? "Le queda 1 intento" : $"Le quedan {remaining} intentos")} antes de que la cuenta se bloquee.",
                remaining);

        // Primero se bloquea localmente: aunque Odoo falle, el POS ya no acepta más intentos.
        var lockedAt = _clock.GetUtcNow();
        store.MarkLocked(key, lockedAt, null);
        try
        {
            var archivedId = await lockGateway.LockAsync(username, cancellationToken);
            if (archivedId is not null)
                store.MarkLocked(key, lockedAt, archivedId);
        }
        catch (IntegrationException)
        {
            // El bloqueo en el POS se mantiene; el archivado en Odoo puede repetirse desbloqueando y bloqueando.
        }
        throw Locked();
    }

    private AccountLockedException Locked() => new(
        $"Cuenta bloqueada por {Math.Max(1, options.MaxFailedAttempts)} intentos fallidos. Solicite a un administrador que la desbloquee.");
}

public sealed record UnlockResult(string Username, bool WasLocked, bool OdooUserRestored);

/// <summary>Desbloqueo por un administrador: restaura al usuario en Odoo (si fue archivado) y reinicia el contador.</summary>
public sealed class UnlockOperatorUseCase(ILoginAttemptStore store, IUserLockGateway lockGateway)
{
    public async Task<UnlockResult> ExecuteAsync(string? username, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(username))
            throw new ValidationException("auth.username_required", "Indique el usuario a desbloquear.");

        var key = LockoutOperatorAuthenticator.KeyFor(username);
        var state = store.Get(key);
        var restored = false;
        if (state.ArchivedOdooUserId is { } archivedId)
        {
            // Si Odoo falla, el usuario sigue bloqueado y el administrador puede reintentar.
            await lockGateway.UnlockAsync(archivedId, cancellationToken);
            restored = true;
        }

        var previous = store.Remove(key);
        return new UnlockResult(username.Trim(), previous?.IsLocked == true, restored);
    }
}
