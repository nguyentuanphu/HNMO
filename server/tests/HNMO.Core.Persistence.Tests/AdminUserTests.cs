// <copyright file="AdminUserTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Tests the administrators and their roles (section 5.7).</summary>
[TestFixture]
internal class AdminUserTests
{
    private readonly Repository _repository = new();

    /// <summary>Removes the users.</summary>
    [SetUp]
    public void SetUp() => this._repository.Users.Clear();

    /// <summary>The fixed values of the contract.</summary>
    [Test]
    public void ValuesAreFixed()
    {
        Assert.That(AdminRoles.BootstrapUserId, Is.EqualTo(new Guid("00000000-0000-0000-0000-00000000B007")));
        Assert.That(Enum.GetValues<AdminRole>().Select(x => (x.ToString(), (int)x)), Is.EqualTo(new[] { ("Viewer", 0), ("Operator", 1), ("Administrator", 2) }));
    }

    /// <summary>A role includes the lower ones, and only the names in the right letters are known.</summary>
    /// <param name="role">The role.</param>
    /// <param name="expected">The expected roles.</param>
    [TestCase("Viewer", "Viewer")]
    [TestCase("Operator", "Viewer,Operator")]
    [TestCase("Administrator", "Viewer,Operator,Administrator,CashShop")]
    [TestCase("CashShop", "CashShop")]
    [TestCase("cashshop", "CashShop")]
    [TestCase("viewer", "")]
    [TestCase("2", "")]
    [TestCase("Viewer, Administrator", "")]
    [TestCase("Other", "")]
    [TestCase("", "")]
    public void RolesIncludeLowerOnes(string role, string expected)
        => Assert.That(string.Join(',', AdminRoles.GetEffectiveRoles(role)), Is.EqualTo(expected));

    /// <summary>A user can have several roles.</summary>
    /// <param name="roles">The roles.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase("Administrator", true)]
    [TestCase("Viewer , Administrator", true)]
    [TestCase("Operator,CashShop", false)]
    [TestCase("administrator", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void AdministratorIsFound(string? roles, bool expected) => Assert.That(AdminRoles.HasAdministrator(roles), Is.EqualTo(expected));

    /// <summary>The last active administrator stays one. Others, who can't log in or are only made for the setup, don't count.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LastAdministratorStaysAsync()
    {
        var last = this.Add("Administrator");
        this.Add("Administrator").IsDisabled = true;
        this.Add("Operator, CashShop");
        this.Add("Administrator").Id = AdminRoles.BootstrapUserId;
        IAdminUserRepository repository = this._repository;
        var stamp = last.SecurityStamp;
        Assert.That(await repository.TrySetRoleAsync(last.Id, "Operator").ConfigureAwait(false), Is.EqualTo(AdminUserMutationResult.LastAdministrator));
        Assert.That(await repository.TryDeleteAsync(last.Id, Guid.NewGuid()).ConfigureAwait(false), Is.EqualTo(AdminUserMutationResult.LastAdministrator));
        Assert.That((last.Role, last.SecurityStamp, this._repository.Users.Count, this._repository.Updates), Is.EqualTo(("Administrator", stamp, 4, 0)));

        var other = this.Add("Viewer, Administrator");
        Assert.That(await repository.TrySetRoleAsync(last.Id, "Operator").ConfigureAwait(false), Is.EqualTo(AdminUserMutationResult.Succeeded));
        Assert.That((last.Role, this._repository.Updates), Is.EqualTo(("Operator", 1)));
        Assert.That(last.SecurityStamp, Is.Not.EqualTo(stamp).And.Not.Empty, "The old sessions end.");
        Assert.That(await repository.TryDeleteAsync(last.Id, other.Id).ConfigureAwait(false), Is.EqualTo(AdminUserMutationResult.Succeeded));
        Assert.That(this._repository.Users, Does.Not.Contain(last));
        Assert.That(await repository.TryDeleteAsync(other.Id, last.Id).ConfigureAwait(false), Is.EqualTo(AdminUserMutationResult.LastAdministrator));
    }

    /// <summary>The last administrator may get other roles as long as the one for the administration stays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LastAdministratorGetsMoreRolesAsync()
    {
        var user = this.Add("Administrator");
        Assert.That(await ((IAdminUserRepository)this._repository).TrySetRoleAsync(user.Id, "Administrator,CashShop").ConfigureAwait(false), Is.EqualTo(AdminUserMutationResult.Succeeded));
        Assert.That(user.Role, Is.EqualTo("Administrator,CashShop"));
    }

    /// <summary>The rule is only for administrators. Other users can be changed even if there is no administrator.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OthersAreNotTheLastAdministratorAsync()
    {
        var user = this.Add("Viewer");
        IAdminUserRepository repository = this._repository;
        Assert.That(await repository.TrySetRoleAsync(user.Id, "Operator").ConfigureAwait(false), Is.EqualTo(AdminUserMutationResult.Succeeded));
        Assert.That(await repository.TryDeleteAsync(user.Id, Guid.NewGuid()).ConfigureAwait(false), Is.EqualTo(AdminUserMutationResult.Succeeded));
    }

    /// <summary>An active administrator can't delete the own user, but others can.</summary>
    /// <param name="role">The role.</param>
    /// <param name="isDisabled">If set to <c>true</c>, the user can't log in.</param>
    /// <param name="expected">The expected result.</param>
    /// <returns>The task.</returns>
    [TestCase("Administrator", false, AdminUserMutationResult.CannotDeleteSelf)]
    [TestCase("Administrator", true, AdminUserMutationResult.Succeeded)]
    [TestCase("Operator", false, AdminUserMutationResult.Succeeded)]
    public async Task NobodyDeletesItselfAsync(string role, bool isDisabled, AdminUserMutationResult expected)
    {
        this.Add("Administrator");
        var user = this.Add(role);
        user.IsDisabled = isDisabled;
        Assert.That(await ((IAdminUserRepository)this._repository).TryDeleteAsync(user.Id, user.Id).ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(this._repository.Users.Contains(user), Is.EqualTo(expected != AdminUserMutationResult.Succeeded));
    }

    /// <summary>The last administrator hears that nobody deletes the own user.</summary>
    /// <remarks>Unconfirmed: which of the two results it is.</remarks>
    /// <returns>The task.</returns>
    [Test]
    public async Task LastAdministratorDoesNotDeleteItselfAsync()
    {
        var user = this.Add("Administrator");
        Assert.That(await ((IAdminUserRepository)this._repository).TryDeleteAsync(user.Id, user.Id).ConfigureAwait(false), Is.EqualTo(AdminUserMutationResult.CannotDeleteSelf));
    }

    /// <summary>The sessions also end when the role stays the same.</summary>
    /// <remarks>Unconfirmed.</remarks>
    /// <returns>The task.</returns>
    [Test]
    public async Task SameRoleEndsTheSessionsAsync()
    {
        var user = this.Add("Viewer");
        var stamp = user.SecurityStamp;
        using var cancellation = new CancellationTokenSource();
        await ((IAdminUserRepository)this._repository).TrySetRoleAsync(user.Id, "Viewer", cancellation.Token).ConfigureAwait(false);
        Assert.That(user.SecurityStamp, Is.Not.EqualTo(stamp));
        Assert.That(this._repository.LastToken, Is.EqualTo(cancellation.Token));
    }

    /// <summary>A new user may only look.</summary>
    /// <remarks>Unconfirmed.</remarks>
    [Test]
    public void NewUserMayOnlyLook() => Assert.That(new AdminUser().Role, Is.EqualTo("Viewer"));

    /// <summary>An unknown user can't be changed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnknownUserIsNotFoundAsync()
    {
        this.Add("Administrator");
        IAdminUserRepository repository = this._repository;
        Assert.That(await repository.TrySetRoleAsync(Guid.NewGuid(), "Viewer").ConfigureAwait(false), Is.EqualTo(AdminUserMutationResult.NotFound));
        Assert.That(await repository.TryDeleteAsync(Guid.NewGuid(), Guid.NewGuid()).ConfigureAwait(false), Is.EqualTo(AdminUserMutationResult.NotFound));
    }

    private AdminUser Add(string role)
    {
        var user = new AdminUser { Id = Guid.NewGuid(), Role = role, SecurityStamp = Guid.NewGuid().ToString() };
        this._repository.Users.Add(user);
        this._repository.Updates = 0;
        return user;
    }

    private sealed class Repository : IAdminUserRepository
    {
        public List<AdminUser> Users { get; } = [];

        public int Updates { get; set; }

        public CancellationToken LastToken { get; private set; }

        public ValueTask AddAsync(AdminUser user, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<AdminUser>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<AdminUser>>(this.Users);

        public ValueTask<AdminUser?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Users.Find(x => x.Id == id));

        public ValueTask UpdateAsync(AdminUser user, CancellationToken cancellationToken = default)
        {
            this.Updates++;
            this.LastToken = cancellationToken;
            return ValueTask.CompletedTask;
        }

        public ValueTask DeleteAsync(Guid id, CancellationToken cancellationToken = default)
        {
            this.Users.RemoveAll(x => x.Id == id);
            return ValueTask.CompletedTask;
        }
    }
}
