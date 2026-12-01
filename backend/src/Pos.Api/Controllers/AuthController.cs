using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pos.Application.Auth;

namespace Pos.Api.Controllers;

/// <summary>
/// Controlador de autenticación de operadores y administradores del POS.
/// </summary>
[ApiController]
[Route("api/v1/auth")]
[Route("api/auth")]
public sealed class AuthController(LoginUseCase login, UnlockOperatorUseCase unlock) : ControllerBase
{
    /// <summary>
    /// Autentica al operador o administrador mediante credenciales y emite un token Bearer JWT.
    /// Tras 3 intentos fallidos (Auth:Lockout:MaxFailedAttempts) la cuenta se bloquea.
    /// </summary>
    /// <param name="request">Credenciales del operador (Username y Password).</param>
    /// <param name="ct">Token de cancelación de la petición.</param>
    /// <returns>Token JWT con expiración, nombre de usuario y rol asignado.</returns>
    /// <response code="200">Autenticación exitosa. Devuelve el token JWT.</response>
    /// <response code="400">Datos requeridos incompletos o inválidos.</response>
    /// <response code="401">Credenciales incorrectas; incluye remainingAttempts (intentos antes del bloqueo).</response>
    /// <response code="423">Cuenta bloqueada por intentos fallidos; requiere desbloqueo de un administrador.</response>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(LoginResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status423Locked)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<LoginResult>> Login([FromBody] LoginRequest request, CancellationToken ct) =>
        Ok(await login.ExecuteAsync(request, ct));

    /// <summary>
    /// Desbloquea a un operador: reinicia su contador de intentos y lo restaura en Odoo si fue archivado.
    /// </summary>
    /// <param name="username">Usuario tal como se intentó iniciar sesión (login de Odoo o nombre).</param>
    /// <param name="ct">Token de cancelación de la petición.</param>
    /// <response code="200">Desbloqueo aplicado (o el usuario no estaba bloqueado).</response>
    /// <response code="401">Sin token válido.</response>
    /// <response code="403">El usuario autenticado no es Admin.</response>
    [HttpPost("unlock/{username}")]
    [Authorize(Policy = OperatorRoles.Admin)]
    [ProducesResponseType(typeof(UnlockResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<UnlockResult>> Unlock(string username, CancellationToken ct) =>
        Ok(await unlock.ExecuteAsync(username, ct));
}
