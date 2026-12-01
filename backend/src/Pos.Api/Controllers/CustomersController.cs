using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pos.Application.Auth;
using Pos.Application.Catalog;

namespace Pos.Api.Controllers;

[ApiController]
[Route("api/customers")]
[Route("api/v1/customers")]
[Authorize(Policy = OperatorRoles.Cashier)]
public sealed class CustomersController(SearchCustomersUseCase customers) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<CustomerMatch>> Search([FromQuery] string? search, [FromQuery] int? limit, CancellationToken ct) =>
        customers.ExecuteAsync(search, limit, ct);
}
