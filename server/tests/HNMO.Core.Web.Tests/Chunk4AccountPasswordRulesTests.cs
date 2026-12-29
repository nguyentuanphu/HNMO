// <copyright file="Chunk4AccountPasswordRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.ComponentModel.DataAnnotations;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests printable ASCII password validation across all account creation and password-change entry points.</summary>
[TestFixture]
internal sealed class Chunk4AccountPasswordRulesTests
{
    /// <summary>Validates printable ASCII passwords (0x21-0x7E) and rejects spaces, controls, non-ASCII, and out-of-range lengths.</summary>
    /// <param name="password">Candidate password.</param>
    /// <param name="expectedValid">Expected validity.</param>
    [TestCase("abc", true)]
    [TestCase("A!~1234567890@#$%^&*", true)]
    [TestCase("!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~", false)] // length > 20
    [TestCase("!~?", true)]
    [TestCase("ab", false)]
    [TestCase("123456789012345678901", false)]
    [TestCase("pass word", false)]
    [TestCase(" pass", false)]
    [TestCase("pass ", false)]
    [TestCase("pass\t1", false)]
    [TestCase("pass\n1", false)]
    [TestCase("pass\r1", false)]
    [TestCase("pass\01", false)]
    [TestCase("pass\x1F1", false)]
    [TestCase("pass\x7F1", false)]
    [TestCase("päss1", false)]
    [TestCase("mật12", false)]
    [TestCase("pw🔒1", false)]
    public void AccountPasswordRulesEnforcesPrintableAsciiAcrossEntryPoints(string password, bool expectedValid)
    {
        Assert.That(AccountPasswordRules.IsValid(password), Is.EqualTo(expectedValid), nameof(AccountPasswordRules));
        Assert.That(AccountService.ValidateCreation("alice", password), Is.EqualTo(expectedValid), nameof(AccountService.ValidateCreation));

        var reg = new AccountRegistration { LoginName = "alice", EMail = "alice@example.com", Password = password };
        var regResults = new List<ValidationResult>();
        Assert.That(Validator.TryValidateObject(reg, new ValidationContext(reg), regResults, validateAllProperties: true), Is.EqualTo(expectedValid), nameof(AccountRegistration));

        var change = new AccountPasswordChange { NewPassword = password };
        var changeResults = new List<ValidationResult>();
        Assert.That(Validator.TryValidateObject(change, new ValidationContext(change), changeResults, validateAllProperties: true), Is.EqualTo(expectedValid), nameof(AccountPasswordChange));
    }

    /// <summary>AccountWriteOperations CreateAsync and ResetPasswordAsync enforce printable ASCII passwords.</summary>
    /// <param name="password">Invalid candidate password.</param>
    /// <returns>The task.</returns>
    [TestCase("bad pass")]
    [TestCase("bad\tpass")]
    [TestCase("bad\npass")]
    [TestCase("bad\0pass")]
    [TestCase("café123")]
    [TestCase("mậtKhẩu")]
    [TestCase("pw😊12")]
    public async Task AccountWriteOperationsRejectsInvalidPasswordsAsync(string password)
    {
        var opExec = new AdminOperationExecutor(
            new StaticActorContext(new AdminActor("1", "op", "panel", ["Operator"])),
            new NoOpAuditRepo(),
            new AdminWriteSettings { ReadOnly = false },
            new AdminAuditSettings(),
            NullLogger<AdminOperationExecutor>.Instance);
        var ops = new AccountWriteOperations(opExec, new StubAccountMutationStore());

        Assert.That(
            async () => await ops.CreateAsync("alice", password, "alice@example.com").ConfigureAwait(false),
            Throws.InstanceOf<AdminOperationException>().With.Property(nameof(AdminOperationException.Kind)).EqualTo(AdminOperationErrorKind.InvalidInput));

        Assert.That(
            async () => await ops.ResetPasswordAsync("alice", password).ConfigureAwait(false),
            Throws.InstanceOf<AdminOperationException>().With.Property(nameof(AdminOperationException.Kind)).EqualTo(AdminOperationErrorKind.InvalidInput));
    }

    /// <summary>AccountWriteOperations accepts boundary printable ASCII characters (0x21..0x7E).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountWriteOperationsAcceptsPrintableAsciiAsync()
    {
        var opExec = new AdminOperationExecutor(
            new StaticActorContext(new AdminActor("1", "op", "panel", ["Operator"])),
            new NoOpAuditRepo(),
            new AdminWriteSettings { ReadOnly = false },
            new AdminAuditSettings(),
            NullLogger<AdminOperationExecutor>.Instance);
        var ops = new AccountWriteOperations(opExec, new StubAccountMutationStore());

        Assert.DoesNotThrowAsync(async () => await ops.CreateAsync("alice", "!~Valid_9", "alice@example.com").ConfigureAwait(false));
        Assert.DoesNotThrowAsync(async () => await ops.ResetPasswordAsync("alice", "A#9~!$%^&*()_+-=[]{}").ConfigureAwait(false));
    }

    private sealed class StaticActorContext(AdminActor actor) : IAdminOperationContext
    {
        public ValueTask<AdminActor> GetActorAsync(CancellationToken cancellationToken) => new(actor);
    }

    private sealed class NoOpAuditRepo : IAdminAuditRepository
    {
        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken) => new((AdminAuditEntry?)null);

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken) => default;

        public ValueTask CompleteAsync(Guid id, string status, string? resultJson, string? errorMessage, CancellationToken cancellationToken) => default;

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken)
            => new((Array.Empty<AdminAuditEntry>(), 0));
    }

    private sealed class StubAccountMutationStore : AccountWriteOperations.IAccountMutationStore
    {
        public Task<Account> CreateAsync(string loginName, string password, string? email, CancellationToken cancellationToken)
            => Task.FromResult<Account>(new HNMO.Persistence.BasicModel.Account { LoginName = loginName, EMail = email ?? string.Empty });

        public Task<bool> SetStateAsync(string loginName, AccountState state, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> ResetPasswordAsync(string loginName, string newPassword, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> SoftDeleteAsync(string loginName, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> RestoreAsync(string loginName, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> PermanentDeleteAsync(string loginName, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
