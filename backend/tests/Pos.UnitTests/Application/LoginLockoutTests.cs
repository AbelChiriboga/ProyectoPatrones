using Pos.Application.Auth;
using Pos.Application.Common;

namespace Pos.UnitTests.Application;

/// <summary>Decorator de bloqueo: 3 intentos fallidos → 423, archivado en Odoo y desbloqueo por Admin.</summary>
public sealed class LoginLockoutTests
{
    private sealed class Verifier : IOperatorCredentialVerifier
    {
        public Exception? Failure { get; set; }
        public Task<AuthenticatedOperator?> VerifyAsync(string username, string password, CancellationToken cancellationToken)
        {
            if (Failure is not null) throw Failure;
            return Task.FromResult(password == "ok" ? new AuthenticatedOperator(username.Trim(), OperatorRoles.Cashier) : null);
        }
    }

    internal sealed class MemoryStore : ILoginAttemptStore
    {
        public readonly Dictionary<string, LoginAttemptState> Data = new();
        public LoginAttemptState Get(string key) => Data.GetValueOrDefault(key, LoginAttemptState.None);
        public LoginAttemptState RecordFailure(string key) => Data[key] = Get(key) with { FailedAttempts = Get(key).FailedAttempts + 1 };
        public void MarkLocked(string key, DateTimeOffset lockedAt, int? archived) =>
            Data[key] = Get(key) with { LockedAt = lockedAt, ArchivedOdooUserId = archived ?? Get(key).ArchivedOdooUserId };
        public LoginAttemptState? Remove(string key) => Data.Remove(key, out var s) ? s : null;
    }

    private sealed class Gateway : IUserLockGateway
    {
        public int? ArchiveId { get; set; } = 77;
        public Exception? LockFailure { get; set; }
        public Exception? UnlockFailure { get; set; }
        public List<string> Locked { get; } = [];
        public List<int> Unlocked { get; } = [];

        public Task<int?> LockAsync(string username, CancellationToken cancellationToken)
        {
            if (LockFailure is not null) throw LockFailure;
            Locked.Add(username);
            return Task.FromResult(ArchiveId);
        }

        public Task UnlockAsync(int archivedUserId, CancellationToken cancellationToken)
        {
            if (UnlockFailure is not null) throw UnlockFailure;
            Unlocked.Add(archivedUserId);
            return Task.CompletedTask;
        }
    }

    private readonly Verifier _verifier = new();
    private readonly MemoryStore _store = new();
    private readonly Gateway _gateway = new();

    private LockoutOperatorAuthenticator Sut(int max = 3) => new(_verifier, _store, _gateway, new LockoutOptions { MaxFailedAttempts = max });

    private Task<AuthenticatedOperator?> Try(string password, string user = "jose") => Sut().VerifyAsync(user, password, CancellationToken.None);

    [Fact]
    public async Task Failed_attempts_report_remaining_and_third_one_locks_and_archives()
    {
        var first = await Assert.ThrowsAsync<AuthenticationFailedException>(() => Try("x"));
        Assert.Equal(2, first.RemainingAttempts);
        var second = await Assert.ThrowsAsync<AuthenticationFailedException>(() => Try("x"));
        Assert.Equal(1, second.RemainingAttempts);
        Assert.Contains("1 intento ", second.Message);

        var locked = await Assert.ThrowsAsync<AccountLockedException>(() => Try("x"));
        Assert.Equal("auth.locked", locked.Code);
        Assert.Equal(["jose"], _gateway.Locked);
        Assert.Equal(77, _store.Get("jose").ArchivedOdooUserId);
    }

    [Fact]
    public async Task Locked_account_rejects_even_the_correct_password_without_checking_it()
    {
        _store.MarkLocked("jose", DateTimeOffset.UnixEpoch, null);
        _verifier.Failure = new InvalidOperationException("no debe verificarse");

        await Assert.ThrowsAsync<AccountLockedException>(() => Try("ok"));
    }

    [Fact]
    public async Task Successful_login_resets_the_counter()
    {
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => Try("x"));
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => Try("x"));

        Assert.NotNull(await Try("ok"));
        Assert.Equal(LoginAttemptState.None, _store.Get("jose"));
        Assert.Equal(2, (await Assert.ThrowsAsync<AuthenticationFailedException>(() => Try("x"))).RemainingAttempts);
    }

    [Fact]
    public async Task Counter_is_per_user_and_ignores_case_and_spaces()
    {
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => Try("x", "Jose"));
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => Try("x", " JOSE "));
        Assert.Equal(2, (await Assert.ThrowsAsync<AuthenticationFailedException>(() => Try("x", "ana"))).RemainingAttempts);
        await Assert.ThrowsAsync<AccountLockedException>(() => Try("x", "jose"));
    }

    [Fact]
    public async Task Odoo_failures_while_verifying_do_not_count_as_attempts()
    {
        _verifier.Failure = new IntegrationException(IntegrationFailureKind.Unavailable, "caído");
        await Assert.ThrowsAsync<IntegrationException>(() => Try("x"));

        Assert.Equal(0, _store.Get("jose").FailedAttempts);
    }

    [Fact]
    public async Task Account_stays_locked_in_pos_when_archiving_in_odoo_fails()
    {
        _gateway.LockFailure = new IntegrationException(IntegrationFailureKind.Unavailable, "caído");
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => Try("x"));
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => Try("x"));

        await Assert.ThrowsAsync<AccountLockedException>(() => Try("x"));
        Assert.True(_store.Get("jose").IsLocked);
        Assert.Null(_store.Get("jose").ArchivedOdooUserId);
    }

    [Fact]
    public async Task Max_attempts_is_configurable()
    {
        await Assert.ThrowsAsync<AccountLockedException>(() => Sut(max: 1).VerifyAsync("jose", "x", CancellationToken.None));
    }

    [Fact]
    public async Task Unlock_restores_archived_odoo_user_and_clears_the_lock()
    {
        _store.MarkLocked("jose", DateTimeOffset.UnixEpoch, 77);

        var result = await new UnlockOperatorUseCase(_store, _gateway).ExecuteAsync(" Jose ", CancellationToken.None);

        Assert.Equal(new UnlockResult("Jose", true, true), result);
        Assert.Equal([77], _gateway.Unlocked);
        Assert.False(_store.Get("jose").IsLocked);
    }

    [Fact]
    public async Task Unlock_keeps_the_lock_if_odoo_cannot_restore_the_user()
    {
        _store.MarkLocked("jose", DateTimeOffset.UnixEpoch, 77);
        _gateway.UnlockFailure = new IntegrationException(IntegrationFailureKind.Unavailable, "caído");

        await Assert.ThrowsAsync<IntegrationException>(() => new UnlockOperatorUseCase(_store, _gateway).ExecuteAsync("jose", CancellationToken.None));
        Assert.True(_store.Get("jose").IsLocked);
    }

    [Fact]
    public async Task Unlock_of_a_user_that_is_not_locked_is_harmless()
    {
        var result = await new UnlockOperatorUseCase(_store, _gateway).ExecuteAsync("nadie", CancellationToken.None);
        Assert.Equal(new UnlockResult("nadie", false, false), result);
    }

    [Fact]
    public async Task Login_use_case_issues_token_through_the_decorator()
    {
        var useCase = new LoginUseCase(Sut(), new EchoIssuer());
        Assert.Equal("jose", (await useCase.ExecuteAsync(new LoginRequest("jose", "ok"), CancellationToken.None)).Username);
    }

    private sealed class EchoIssuer : ITokenIssuer
    {
        public LoginResult Issue(string username, string role) => new("tok", DateTimeOffset.UnixEpoch, username, role);
    }
}
