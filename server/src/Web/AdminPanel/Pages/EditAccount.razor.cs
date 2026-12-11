// <copyright file="EditAccount.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Form;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;

/// <summary>
/// The edit page for account data.
/// </summary>
[Route("/edit-account/{accountId:guid}/{typeString}/{id:guid}")]
[Authorize(Policy = AdminPolicies.Operator)]
public partial class EditAccount : EditBase
{
    private Account? _account;
    private AccountSnapshot? _snapshot;

    /// <summary>
    /// Gets or sets the identifier of the account which should be edited.
    /// </summary>
    [Parameter]
    public Guid AccountId { get; set; }

    /// <summary>
    /// Gets or sets the data source for account data.
    /// </summary>
    [Inject]
    public IDataSource<Account> AccountData { get; set; } = null!;

    /// <summary>
    /// Gets or sets the audit executor (K3: adding items or raising money or points here is a gift).
    /// </summary>
    [Inject]
    public AdminOperationExecutor Executor { get; set; } = null!;

    /// <inheritdoc />
    protected override IDataSource EditDataSource => this.AccountData;

    /// <inheritdoc />
    protected override string SavePolicy => AdminPolicies.Operator;

    /// <summary>
    /// Gets the closed <see cref="AutoForm{T}"/> type for the current <see cref="EditBase.Type"/>.
    /// </summary>
    protected Type? AutoFormType => this.Type is null ? null : typeof(AutoForm<>).MakeGenericType(this.Type);

    /// <summary>
    /// Gets the parameters for the <see cref="AutoForm{T}"/> component.
    /// </summary>
    protected Dictionary<string, object?> AutoFormParameters => new()
    {
        [nameof(AutoForm<object>.Model)] = this.Model,
        [nameof(AutoForm<object>.OnValidSubmit)] = EventCallback.Factory.Create(this, this.SaveChangesAsync),
        [nameof(AutoForm<object>.OnRefresh)] = EventCallback.Factory.Create(this, this.RefreshAsync),
    };

    /// <inheritdoc />
    protected override async ValueTask LoadOwnerAsync(CancellationToken cancellationToken)
    {
        this._account = await this.AccountData.GetOwnerAsync(this.AccountId, cancellationToken).ConfigureAwait(true);
        this._snapshot = AccountSnapshot.Take(this._account);
    }

    /// <inheritdoc />
    /// <remarks>
    /// K3: new items, or more money, level-up points or stats than when the page loaded, are a gift. Only the host may
    /// make them here (this editor has no reason field; delegated admins use the Gift Box), and the save is audited.
    /// </remarks>
    protected override async ValueTask<bool> SaveContextAsync(IContext context)
    {
        if (this._account is not { } account || this._snapshot is not { } before)
        {
            return await base.SaveContextAsync(context).ConfigureAwait(true);
        }

        var gift = before.GiftsIn(account);
        if (gift.NewItems.Count == 0 && gift.Raised.Count == 0)
        {
            var plain = await base.SaveContextAsync(context).ConfigureAwait(true);
            this._snapshot = AccountSnapshot.Take(account);
            return plain;
        }

        var actor = await this.Executor.RequireAsync(AdminRoles.Operator, default).ConfigureAwait(true);
        await this.Executor.Gifts.AuthorizeAsync(actor, null, gift.NewItems.Count, 0).ConfigureAwait(true);
        var bound = AdminGiftAuthorityService.ResolveBound(null);
        var saved = false;
        await this.Executor.ExecuteAsync(
            AdminRoles.Operator,
            "admin_inventory_edit",
            new
            {
                account = account.LoginName,
                itemCount = gift.NewItems.Count,
                coinCount = 0,
                items = gift.NewItems.Select(i => new { definition = i.Definition?.Name.ToString(), i.Level, i.ItemSlot }).ToArray(),
                raised = gift.Raised,
                reason = "Account editor (host only)",
                bound,
            },
            async _ =>
            {
                var serials = gift.NewItems.Select(i => i.EnsureSerial()).ToList();
                saved = await context.SaveChangesAsync().ConfigureAwait(true);
                foreach (var serial in serials)
                {
                    GiftItemRegistry.Register(new GiftItemTag(serial, IsGift: true, IsBound: bound, GiftId: Guid.NewGuid(), Source: "AccountEditor", GrantedBy: actor.Name, Reason: "Account editor (host only)", CreatedAtUtc: DateTimeOffset.UtcNow));
                }

                return new JsonObject { ["saved"] = saved };
            },
            default).ConfigureAwait(true);
        this._snapshot = AccountSnapshot.Take(account);
        return saved;
    }

    /// <summary>What an account held when the page loaded: its items, money, points and stats.</summary>
    private sealed class AccountSnapshot
    {
        private readonly HashSet<Item> _items = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, double> _values = new(StringComparer.Ordinal);

        public static AccountSnapshot Take(Account account)
        {
            var snapshot = new AccountSnapshot();
            foreach (var item in Items(account))
            {
                snapshot._items.Add(item);
            }

            foreach (var (key, value) in Values(account))
            {
                snapshot._values[key] = value;
            }

            return snapshot;
        }

        public (IReadOnlyList<Item> NewItems, IReadOnlyList<string> Raised) GiftsIn(Account account)
        {
            var newItems = Items(account).Where(i => !this._items.Contains(i)).ToList();
            var raised = Values(account)
                .Where(v => v.Value > (this._values.TryGetValue(v.Key, out var old) ? old : 0))
                .Select(v => v.Key)
                .ToList();
            return (newItems, raised);
        }

        private static IEnumerable<Item> Items(Account account)
        {
            var storages = account.Characters.Select(c => c.Inventory).Append(account.Vault);
            return storages.Where(s => s is not null).SelectMany(s => s!.Items);
        }

        private static IEnumerable<KeyValuePair<string, double>> Values(Account account)
        {
            if (account.Vault is { } vault)
            {
                yield return new("vault.money", vault.Money);
            }

            foreach (var character in account.Characters)
            {
                var name = character.Name;
                if (character.Inventory is { } inventory)
                {
                    yield return new($"{name}.money", inventory.Money);
                }

                yield return new($"{name}.levelUpPoints", character.LevelUpPoints);
                yield return new($"{name}.masterLevelUpPoints", character.MasterLevelUpPoints);
                foreach (var attribute in character.Attributes)
                {
                    yield return new($"{name}.{attribute.Definition?.Designation ?? attribute.Definition?.GetId().ToString()}", attribute.Value);
                }
            }
        }
    }
}
