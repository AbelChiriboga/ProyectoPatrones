using Pos.Application.Auth;
using Pos.Application.Common;

namespace Pos.UnitTests.Application;

/// <summary>Cadena de autenticación: operadores configurados primero y luego usuarios de Odoo.</summary>
public sealed class LoginChainTests
{
    private sealed class ConfiguredOnly : IOperatorAuthenticator
    {
        public bool IsValid(string username, string password) => username == "cajero1" && password == "pass";
        public string? GetRole(string username) => OperatorRoles.Cashier;
    }

    private sealed class FakeDirectory : IOperatorDirectory
    {
        public int Calls { get; private set; }

        public Task<AuthenticatedOperator?> AuthenticateAsync(string username, string password, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(username == "jefe" && password == "odoo"
                ? new AuthenticatedOperator("jefe@pos.test", OperatorRoles.Admin)
                : null);
        }
    }

    private sealed class EchoIssuer : ITokenIssuer
    {
        public LoginResult Issue(string username, string role) => new("tok", DateTimeOffset.UnixEpoch, username, role);
    }

    [Fact]
    public async Task Configured_operator_wins_without_calling_odoo()
    {
        var directory = new FakeDirectory();
        var result = await new LoginUseCase(new ConfiguredOnly(), new EchoIssuer(), directory)
            .ExecuteAsync(new LoginRequest("cajero1", "pass"), CancellationToken.None);

        Assert.Equal("cajero1", result.Username);
        Assert.Equal(0, directory.Calls);
    }

    [Fact]
    public async Task Odoo_user_logs_in_with_its_canonical_login_and_role()
    {
        var result = await new LoginUseCase(new ConfiguredOnly(), new EchoIssuer(), new FakeDirectory())
            .ExecuteAsync(new LoginRequest(" jefe ", "odoo"), CancellationToken.None);

        Assert.Equal("jefe@pos.test", result.Username);
        Assert.Equal(OperatorRoles.Admin, result.Role);
    }

    [Fact]
    public async Task Rejected_by_both_sources_is_unauthenticated()
    {
        var error = await Assert.ThrowsAsync<AuthenticationFailedException>(() =>
            new LoginUseCase(new ConfiguredOnly(), new EchoIssuer(), new FakeDirectory())
                .ExecuteAsync(new LoginRequest("jefe", "mala"), CancellationToken.None));

        Assert.Equal("auth.invalid_credentials", error.Code);
    }
}
