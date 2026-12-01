using Pos.Application.Common;

namespace Pos.Application.Auth;

/// <summary>Puerto de salida: verifica las credenciales de un operador del POS.</summary>
public interface IOperatorAuthenticator
{
    bool IsValid(string username, string password);
    /// <summary>Devuelve el rol del operador autenticado; null si el usuario no existe.</summary>
    string? GetRole(string username);
}

/// <summary>
/// Puerto de salida: directorio externo de operadores (usuarios de Odoo). Devuelve el operador
/// autenticado con su identificador canónico (login) y su rol, o null si las credenciales no son válidas
/// o el usuario no tiene permisos de Punto de Venta.
/// </summary>
public interface IOperatorDirectory
{
    Task<AuthenticatedOperator?> AuthenticateAsync(string username, string password, CancellationToken cancellationToken);
}

public sealed record AuthenticatedOperator(string Username, string Role);

/// <summary>Puerto de salida: emite el token de acceso del operador.</summary>
public interface ITokenIssuer
{
    LoginResult Issue(string username, string role);
}

public sealed record LoginRequest(string? Username, string? Password);

public sealed record LoginResult(string Token, DateTimeOffset ExpiresAt, string Username, string Role);

/// <summary>
/// Autenticación del operador: POST /api/auth/login.
/// Delega la verificación en <see cref="IOperatorCredentialVerifier"/>: en producción, el Decorator de bloqueo
/// (<see cref="LockoutOperatorAuthenticator"/>) sobre la cadena operadores configurados → usuarios de Odoo.
/// </summary>
public sealed class LoginUseCase
{
    private readonly IOperatorCredentialVerifier _verifier;
    private readonly ITokenIssuer _tokens;

    public LoginUseCase(IOperatorCredentialVerifier verifier, ITokenIssuer tokens)
    {
        _verifier = verifier;
        _tokens = tokens;
    }

    /// <summary>Atajo sin bloqueo: cadena de operadores configurados y, opcionalmente, usuarios de Odoo.</summary>
    public LoginUseCase(IOperatorAuthenticator authenticator, ITokenIssuer tokens, IOperatorDirectory? directory = null)
        : this(new ChainedOperatorAuthenticator(authenticator, directory), tokens)
    {
    }

    public LoginResult Execute(LoginRequest request) =>
        ExecuteAsync(request, CancellationToken.None).GetAwaiter().GetResult();

    public async Task<LoginResult> ExecuteAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrEmpty(request.Password))
            throw new ValidationException("auth.credentials_required", "Ingrese usuario y contraseña.");

        var authenticated = await _verifier.VerifyAsync(request.Username.Trim(), request.Password, cancellationToken)
            ?? throw new AuthenticationFailedException("auth.invalid_credentials", "Usuario o contraseña incorrectos.");
        return _tokens.Issue(authenticated.Username, authenticated.Role);
    }
}