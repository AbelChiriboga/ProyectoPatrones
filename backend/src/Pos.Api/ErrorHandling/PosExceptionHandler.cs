using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Pos.Application.Common;
using Pos.Domain.Common;

namespace Pos.Api.ErrorHandling;

/// <summary>
/// Traduce las excepciones de Domain/Application a respuestas ProblemDetails (RFC 9457) consistentes,
/// para que los controladores no repitan manejo de errores y el cliente reciba siempre el mismo formato.
/// </summary>
public sealed class PosExceptionHandler(IProblemDetailsService problemDetails, ILogger<PosExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, code, title) = exception switch
        {
            Pos.Application.Sales.SaleConflictException e => (StatusCodes.Status409Conflict, e.Code, "Conflicto de operación"),
            ValidationException e => (StatusCodes.Status400BadRequest, e.Code, "Datos inválidos"),
            DomainException e => (StatusCodes.Status422UnprocessableEntity, e.Code, "Regla de negocio incumplida"),
            NotFoundException e => (StatusCodes.Status404NotFound, e.Code, "Recurso no encontrado"),
            AuthenticationFailedException e => (StatusCodes.Status401Unauthorized, e.Code, "No autenticado"),
            Pos.Application.Auth.AccountLockedException e => (StatusCodes.Status423Locked, e.Code, "Cuenta bloqueada"),
            IntegrationException { Kind: IntegrationFailureKind.Timeout } =>
                (StatusCodes.Status504GatewayTimeout, "odoo.timeout", "Odoo no respondió a tiempo"),
            IntegrationException { Kind: IntegrationFailureKind.Unavailable } =>
                (StatusCodes.Status503ServiceUnavailable, "odoo.unavailable", "Odoo no está disponible"),
            IntegrationException =>
                (StatusCodes.Status502BadGateway, "odoo.error", "Error en la integración con Odoo"),
            _ => (StatusCodes.Status500InternalServerError, "server.error", "Error interno"),
        };

        if (status >= 500)
            logger.LogError(exception, "Fallo procesando {Path}", httpContext.Request.Path);

        httpContext.Response.StatusCode = status;
        var context = new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = title,
                // Los errores internos no exponen detalles; los demás ya contienen mensajes pensados para el operador.
                Detail = status == StatusCodes.Status500InternalServerError ? "Ocurrió un error inesperado." : exception.Message,
                Extensions = { ["code"] = code },
            },
        };
        if (exception is AuthenticationFailedException { RemainingAttempts: { } remaining })
            context.ProblemDetails.Extensions["remainingAttempts"] = remaining;
        if (exception is Pos.Application.Sales.SaleBlockedException blocked)
        {
            // RN-09: la misma operación se reintenta cuando un administrador la desbloquea en Odoo.
            context.ProblemDetails.Extensions["approvalStatus"] = blocked.State.ToString().ToLowerInvariant();
            context.ProblemDetails.Extensions["operationId"] = blocked.OperationId;
        }
        if (exception is Pos.Application.Auth.AccountLockedException)
            context.ProblemDetails.Extensions["locked"] = true;
        return await problemDetails.TryWriteAsync(context);
    }
}
