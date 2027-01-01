// <copyright file="EditAccount.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Form;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// The edit page for account data.
/// </summary>
[Route("/edit-account/{accountId:guid}/{typeString}/{id:guid}")]
[Authorize(Policy = AdminPolicies.Operator)]
public partial class EditAccount : EditBase
{
    /// <summary>
    /// The values which belong to all seasons. Each sign-in to another season than 6.3 copies them from the shared
    /// account, so its panel changes them only there (<see cref="Components.SharedAccountCard"/>).
    /// </summary>
    private static readonly IReadOnlyCollection<string> SharedProperties =
    [
        nameof(Account.LoginName),
        nameof(Account.PasswordHash),
        nameof(Account.SecurityCode),
        nameof(Account.EMail),
        nameof(Account.State),
        nameof(Account.LanguageIsoCode),
        nameof(Account.ChatBanUntil),
        nameof(Account.WCoinC),
        nameof(Account.WCoinP),
        nameof(Account.GoblinPoints),
    ];

    private Account? _account;
    private AccountSnapshot? _snapshot;
    private SharedAccount? _sharedAccount;
    private bool _sharedAccountFailed;
    private bool _notInSeason;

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
    protected override bool ShowsMissingOwner => this.SeparateSource is not null;

    /// <inheritdoc />
    protected override string SavePolicy => AdminPolicies.Administrator;

    /// <inheritdoc />
    protected override bool IsTypeAllowed(Type? type) => type is not null && this.AccountData.IsSupporting(type);

    /// <summary>
    /// Gets the closed <see cref="AutoForm{T}"/> type for the current <see cref="EditBase.Type"/>.
    /// </summary>
    protected Type? AutoFormType => this.Type is null ? null : typeof(AutoForm<>).MakeGenericType(this.Type);

    /// <summary>
    /// Gets the parameters for the <see cref="AutoForm{T}"/> component.
    /// </summary>
    protected Dictionary<string, object?> AutoFormParameters
    {
        get
        {
            var parameters = new Dictionary<string, object?>
            {
                [nameof(AutoForm<object>.Model)] = this.Model,
            };
            if (this.Type == typeof(Account))
            {
                parameters[nameof(AutoForm<object>.HiddenProperties)] = this._sharedAccount is not null || this._sharedAccountFailed
                    ? SharedProperties
                    : new[] { nameof(Account.LoginName) };
            }

            if (this.CanWrite)
            {
                parameters[nameof(AutoForm<object>.OnValidSubmit)] = EventCallback.Factory.Create(this, this.SaveChangesAsync);
                parameters[nameof(AutoForm<object>.OnRefresh)] = EventCallback.Factory.Create(this, this.RefreshAsync);
            }

            return parameters;
        }
    }

    private AccountDataSource? SeparateSource => this.AccountData is AccountDataSource { HasSeparateSharedAccounts: true } source ? source : null;

    private string SeasonName => HnmoSeasonInstance.Describe(AdminPanelSeason.Of(this.ServiceProvider)).DisplayName;

    /// <inheritdoc />
    protected override async ValueTask LoadOwnerAsync(CancellationToken cancellationToken)
    {
        this._notInSeason = false;
        try
        {
            this._account = await this.AccountData.GetOwnerAsync(this.AccountId, cancellationToken).ConfigureAwait(true);
        }
        catch (OwnerNotFoundException)
        {
            this._account = null;
            this._snapshot = null;
            this._notInSeason = this.SeparateSource is not null;
            throw;
        }

        this._snapshot = AccountSnapshot.Take(this._account);
        await this.LoadSharedAccountAsync(cancellationToken).ConfigureAwait(true);
    }

    private async Task LoadSharedAccountAsync(CancellationToken cancellationToken = default)
    {
        if (this.SeparateSource is not { } source || this._account is not { } account || this.Type != typeof(Account))
        {
            this._sharedAccount = null;
            this._sharedAccountFailed = false;
            return;
        }

        try
        {
            // The values which are shown stay until the new ones are here: the card keeps what is typed into it.
            this._sharedAccount = await source.FindSharedAccountAsync(account.LoginName, cancellationToken).ConfigureAwait(true);
            this._sharedAccountFailed = false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this._sharedAccount = null;
            this._sharedAccountFailed = true;
            this.Logger?.LogWarning(ex, "Could not read the shared account of the edited account.");
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// K3: new items, or more money, level-up points or stats than when the page loaded, are a gift. Only the host may
    /// make them here (this editor has no reason field; delegated admins use the Gift Box), and the save is audited.
    /// The account is reserved while it's saved: the game server holds its own copy of an account which is in the game
    /// and would overwrite the change with its next save.
    /// </remarks>
    protected override async ValueTask<bool> SaveContextAsync(IContext context)
    {
        if (this._snapshot is not { LoginName: { Length: > 0 } loginName }
            || this.ServiceProvider.GetService(typeof(ILoginServer)) is not ILoginServer loginServer)
        {
            return await this.SaveOfflineAccountAsync(context).ConfigureAwait(true);
        }

        var reservation = RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
        try
        {
            if (!await loginServer.TryReserveAccountAsync(loginName, reservation).ConfigureAwait(true))
            {
                throw new ValidationException(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi"
                    ? "Tài khoản đang trong game nên chưa lưu gì. Khi tài khoản đã thoát game, hãy tải lại trang này rồi sửa lại."
                    : "The account is in the game, so nothing was saved. When it has left the game, refresh this page and make the change again.");
            }

            return await this.SaveOfflineAccountAsync(context).ConfigureAwait(true);
        }
        finally
        {
            // Only the own reservation is released, so this is also right when the account wasn't reserved.
            await loginServer.ReleaseAccountReservationAsync(loginName, reservation).ConfigureAwait(true);
        }
    }

    private async ValueTask<bool> SaveOfflineAccountAsync(IContext context)
    {
        if (this._account is not { } account || this._snapshot is not { } before)
        {
            return await base.SaveContextAsync(context).ConfigureAwait(true);
        }

        await ValidateRenamesAsync(
            context,
            account,
            before,
            this.ServiceProvider.GetService(typeof(IDataSource<GameConfiguration>)) as IDataSource<GameConfiguration>).ConfigureAwait(true);

        await ValidateCharacterSlotsAsync(
            context,
            account,
            before,
            this.ServiceProvider.GetService(typeof(IDataSource<GameConfiguration>)) as IDataSource<GameConfiguration>).ConfigureAwait(true);

        var gift = before.GiftsIn(account);
        if (gift.NewItems.Count == 0 && gift.ImprovedItems.Count == 0 && gift.Raised.Count == 0)
        {
            try
            {
                var plain = await base.SaveContextAsync(context).ConfigureAwait(true);
                this._snapshot = AccountSnapshot.Take(account);
                return plain;
            }
            catch (Exception ex) when (IsCharacterSlotUniqueViolation(ex))
            {
                throw new HostVisibleException(L(
                    "That character slot is already used by another character on this account. Refresh the page and try again.",
                    "Ô nhân vật đó đã được dùng bởi nhân vật khác trong tài khoản này. Hãy tải lại trang rồi thử lại."));
            }
        }

        var actor = await this.Executor.RequireAsync(AdminRoles.Administrator, default).ConfigureAwait(true);
        await this.Executor.Gifts.RequireHostAsync(
            actor,
            L("add or improve items, or raise money, points or stats, in the account editor", "thêm hoặc cải thiện vật phẩm, hoặc tăng tiền, điểm hay chỉ số trong trình chỉnh sửa tài khoản")).ConfigureAwait(true);
        var bound = AdminGiftAuthorityService.ResolveBound(null);
        var tagged = gift.NewItems.Concat(gift.ImprovedItems).ToList();
        var realm = AdminPanelSeason.Of(this.ServiceProvider);
        var entityType = this.Type?.Name ?? nameof(Account);
        var entityId = this.Id == Guid.Empty ? null : this.Id.ToString("D");
        var pendingBefore = context.GetPendingChanges() ?? [];
        var giftArgs = new JsonObject
        {
            ["realm"] = realm,
            ["entityType"] = entityType,
            ["entityId"] = entityId,
            ["account"] = account.LoginName,
            ["itemCount"] = tagged.Count,
            ["coinCount"] = 0,
            ["items"] = System.Text.Json.JsonSerializer.SerializeToNode(gift.NewItems.Select(i => new { definition = i.Definition?.Name.ToString(), i.Level, i.ItemSlot }).ToArray()),
            ["improved"] = System.Text.Json.JsonSerializer.SerializeToNode(gift.ImprovedItems.Select(i => new { definition = i.Definition?.Name.ToString(), i.Level, i.ItemSlot, i.Durability, options = i.ItemOptions.Count }).ToArray()),
            ["raised"] = System.Text.Json.JsonSerializer.SerializeToNode(gift.Raised),
            ["reason"] = "Account editor (host only)",
            ["bound"] = bound,
        };
        var diffBudget = Math.Max(128, 15000 - AdminAuditSanitizer.Serialize(giftArgs).Length);
        var preDiff = RawEditorAudit.BuildBoundedDiff(pendingBefore, diffBudget);
        giftArgs["changeCount"] = preDiff["changeCount"]!.DeepClone();
        giftArgs["truncated"] = preDiff["truncated"]!.DeepClone();
        giftArgs["changes"] = preDiff["changes"]!.DeepClone();
        var saved = false;
        await this.Executor.ExecuteAsync(
            AdminRoles.Administrator,
            "admin_inventory_edit",
            giftArgs,
            async _ =>
            {
                // K3: the tags first; a new or improved item is never saved without one. An improved item that already
                // was a gift keeps its gift and only becomes bound when the host's default binds.
                var tags = new List<(Item Item, GiftItemTag Tag)>();
                foreach (var item in tagged)
                {
                    var serial = item.EnsureSerial();
                    var existing = GiftItemRegistry.GetTag(serial);
                    var tag = existing is null
                        ? new GiftItemTag(serial, IsGift: true, IsBound: bound, GiftId: Guid.NewGuid(), Source: "AccountEditor", GrantedBy: actor.Name, Reason: "Account editor (host only)", CreatedAtUtc: DateTimeOffset.UtcNow)
                        : existing with { IsBound = existing.IsBound || bound, Source = "AccountEditor", GrantedBy = actor.Name, Reason = "Account editor (host only)", CreatedAtUtc = DateTimeOffset.UtcNow };
                    GiftItemRegistry.Register(tag);
                    tags.Add((item, tag));
                }

                var saveDiff = RawEditorAudit.BuildBoundedDiff(context.GetPendingChanges() ?? [], 14500);
                try
                {
                    saved = await context.SaveChangesAsync().ConfigureAwait(true);
                }
                catch (Exception ex) when (IsCharacterSlotUniqueViolation(ex))
                {
                    throw new HostVisibleException(L(
                        "That character slot is already used by another character on this account. Refresh the page and try again.",
                        "Ô nhân vật đó đã được dùng bởi nhân vật khác trong tài khoản này. Hãy tải lại trang rồi thử lại."));
                }
                if (saved)
                {
                    // K4: a new item gets its admin-made origin; an improved item keeps its origin and gets an admin edit in its trace.
                    foreach (var (item, tag) in tags)
                    {
                        if (gift.NewItems.Contains(item))
                        {
                            ItemTraceHelper.RecordGiftOrigin(item, tag, account.LoginName, null);
                        }
                        else
                        {
                            ItemTraceRegistry.MarkAdminMade(tag.Serial);
                            ItemTraceHelper.RecordMove(item, ItemMoveKinds.AdminEdit, actor.Name, null, account.LoginName, null, $"Improved in the account editor (+{item.Level}, {item.ItemOptions.Count} options)");
                        }
                    }
                }

                return new JsonObject
                {
                    ["saved"] = saved,
                    ["changeCount"] = saveDiff["changeCount"]!.DeepClone(),
                    ["truncated"] = saveDiff["truncated"]!.DeepClone(),
                    ["changes"] = saveDiff["changes"]!.DeepClone(),
                };
            },
            default).ConfigureAwait(true);
        this._snapshot = AccountSnapshot.Take(account);
        return saved;
    }

    /// <summary>Validates new or renamed account and character names while leaving unchanged legacy names untouched.</summary>
    internal static async Task ValidateRenamesAsync(
        IContext context,
        Account account,
        AccountSnapshot before,
        IDataSource<GameConfiguration>? configSource)
    {
        GameConfiguration? gameConfig = null;
        if (configSource is not null)
        {
            gameConfig = await configSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(true);
        }

        if (!string.Equals(account.LoginName, before.LoginName, StringComparison.Ordinal))
        {
            // It's in the data of all seasons: only the start of HNMO can change it everywhere.
            throw new HostVisibleException(L(
                "Use \"Change login name\" for another login name.",
                "Hãy dùng nút \"Đổi tên đăng nhập\" để đổi tên đăng nhập."));
        }

        foreach (var character in account.Characters)
        {
            var isKnown = before.TryGetOriginalCharacterName(character, out var originalName);
            if (isKnown && string.Equals(character.Name, originalName, StringComparison.Ordinal))
            {
                continue;
            }

            if (gameConfig is not null && !gameConfig.IsValidCharacterName(character.Name))
            {
                throw new HostVisibleException(L(
                    $"Character name '{character.Name}' does not match CharacterNameRegex ({gameConfig.CharacterNameRegex}).",
                    $"Tên nhân vật '{character.Name}' không khớp mẫu quy định ({gameConfig.CharacterNameRegex})."));
            }

            var charMatch = BannedWordsPlugIn.EvaluateForAdminOrRegistration(
                character.Name,
                gameConfig,
                isGameMasterCharacter: character.CharacterStatus == CharacterStatus.GameMaster);
            if (charMatch.IsMatched)
            {
                throw new HostVisibleException(L(
                    $"Character name '{character.Name}' matches restricted rule '{charMatch.MatchedTerm}' ({charMatch.MatchMode}).",
                    $"Tên nhân vật '{character.Name}' trùng với quy tắc hạn chế '{charMatch.MatchedTerm}' ({charMatch.MatchMode})."));
            }

            if (account.Characters.Any(other => !ReferenceEquals(other, character) && string.Equals(other.Name, character.Name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new HostVisibleException(L(
                    $"A character named '{character.Name}' already exists.",
                    $"Đã có nhân vật tên '{character.Name}'."));
            }

            if (context is IPlayerContext charPlayerContext
                && (!isKnown || !string.Equals(character.Name, originalName, StringComparison.OrdinalIgnoreCase))
                && await charPlayerContext.CharacterNameExistsAsync(character.Name, character.GetId()).ConfigureAwait(true))
            {
                throw new HostVisibleException(L(
                    $"A character named '{character.Name}' already exists.",
                    $"Đã có nhân vật tên '{character.Name}'."));
            }
        }
    }

    /// <summary>
    /// Validates only newly added characters and characters whose <see cref="Character.CharacterSlot"/> changed,
    /// so accounts with legacy out-of-range or unrepairable duplicate slots can still save unrelated changes.
    /// Allows swapping slots between two characters held by this page in one save.
    /// </summary>
    internal static async Task ValidateCharacterSlotsAsync(
        IContext context,
        Account account,
        AccountSnapshot before,
        IDataSource<GameConfiguration>? configSource)
    {
        var maxSlots = 5;
        if (configSource is not null)
        {
            var gameConfig = await configSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(true);
            if (gameConfig is not null && gameConfig.MaximumCharactersPerAccount > 0)
            {
                maxSlots = gameConfig.MaximumCharactersPerAccount;
            }
        }

        // Only check new characters or characters whose slot was changed on this page.
        var toValidate = account.Characters
            .Where(c => !before.TryGetOriginalCharacterSlot(c, out var originalSlot) || c.CharacterSlot != originalSlot)
            .ToList();
        if (toValidate.Count == 0)
        {
            return;
        }

        // Build the set of slots held by all unchanged/swapped characters currently on the page.
        var pageOriginalSlots = before.GetAllOriginalCharacterSlots();
        var seenOnPage = new Dictionary<byte, Character>();
        foreach (var existing in account.Characters)
        {
            if (!seenOnPage.TryAdd(existing.CharacterSlot, existing))
            {
                // Only reject when at least one of the colliding characters is new or changed.
                var other = seenOnPage[existing.CharacterSlot];
                if (toValidate.Contains(existing) || toValidate.Contains(other))
                {
                    throw new HostVisibleException(L(
                        $"Character slot {existing.CharacterSlot} is already used by another character on this account.",
                        $"Ô nhân vật {existing.CharacterSlot} đã được dùng bởi nhân vật khác trong tài khoản này."));
                }
            }
        }

        IReadOnlyList<byte>? persistedSlots = null;
        if (context is IPlayerContext slotPlayerContext)
        {
            persistedSlots = await slotPlayerContext.GetUsedCharacterSlotsAsync(account.GetId()).ConfigureAwait(true);
        }

        foreach (var character in toValidate)
        {
            if (character.CharacterSlot >= maxSlots)
            {
                throw new HostVisibleException(L(
                    $"Character slot {character.CharacterSlot} for '{character.Name}' is outside the allowed range (0–{maxSlots - 1}).",
                    $"Ô nhân vật {character.CharacterSlot} của '{character.Name}' vượt quá giới hạn cho phép (0–{maxSlots - 1})."));
            }

            if (persistedSlots is not null && persistedSlots.Contains(character.CharacterSlot))
            {
                if (pageOriginalSlots.Contains(character.CharacterSlot))
                {
                    var isDeletedInSameSave = before.IsSlotFromDeletedCharacter(account, character.CharacterSlot);
                    if (isDeletedInSameSave)
                    {
                        throw new HostVisibleException(L(
                            "Save the deletion first, then move another character into that slot.",
                            "Hãy lưu việc xóa nhân vật trước, rồi mới chuyển nhân vật khác vào ô đó."));
                    }

                    throw new HostVisibleException(L(
                        "Swapping character slots in one save is not supported. Move one character to a free slot first, save, then move the other.",
                        "Không thể đổi chỗ ô nhân vật trong cùng một lần lưu. Hãy chuyển một nhân vật sang ô trống trước, lưu lại, rồi mới chuyển nhân vật kia."));
                }

                throw new HostVisibleException(L(
                    $"Character slot {character.CharacterSlot} is already used by another character on this account.",
                    $"Ô nhân vật {character.CharacterSlot} đã được dùng bởi nhân vật khác trong tài khoản này."));
            }
        }
    }

    private static bool IsCharacterSlotUniqueViolation(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains("ux_character_account_slot", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    /// <summary>What an account held when the page loaded: its items (and their state), money, points and stats.</summary>
    internal sealed class AccountSnapshot
    {
        private readonly Dictionary<Item, ItemState> _items = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, double> _values = new(StringComparer.Ordinal);
        private readonly Dictionary<Character, string> _characterNames = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Character, byte> _characterSlots = new(ReferenceEqualityComparer.Instance);

        public string LoginName { get; private set; } = string.Empty;

        public bool TryGetOriginalCharacterName(Character character, out string name)
            => this._characterNames.TryGetValue(character, out name!);

        public bool TryGetOriginalCharacterSlot(Character character, out byte slot)
            => this._characterSlots.TryGetValue(character, out slot);

        public HashSet<byte> GetAllOriginalCharacterSlots() => [.. this._characterSlots.Values];

        public bool IsSlotFromDeletedCharacter(Account currentAccount, byte slot)
            => this._characterSlots.Any(kvp => kvp.Value == slot && !currentAccount.Characters.Contains(kvp.Key));

        public static AccountSnapshot Take(Account account)
        {
            var snapshot = new AccountSnapshot
            {
                LoginName = account.LoginName,
            };
            foreach (var character in account.Characters)
            {
                snapshot._characterNames[character] = character.Name;
                snapshot._characterSlots[character] = character.CharacterSlot;
            }

            foreach (var item in Items(account))
            {
                snapshot._items[item] = ItemState.Of(item);
            }

            foreach (var (key, value) in Values(account))
            {
                snapshot._values[key] = value;
            }

            return snapshot;
        }

        /// <summary>
        /// Returns what was given since the snapshot: new items, existing items that are better (another item, a higher
        /// level, more durability or stack, a skill, other options, more sockets), and raised money, points or stats.
        /// </summary>
        /// <param name="account">The account as it is now.</param>
        /// <returns>The gifts.</returns>
        public (IReadOnlyList<Item> NewItems, IReadOnlyList<Item> ImprovedItems, IReadOnlyList<string> Raised) GiftsIn(Account account)
        {
            var newItems = new List<Item>();
            var improved = new List<Item>();
            foreach (var item in Items(account))
            {
                if (!this._items.TryGetValue(item, out var old))
                {
                    newItems.Add(item);
                }
                else if (ItemState.Of(item).IsBetterThan(old))
                {
                    improved.Add(item);
                }
            }

            var raised = Values(account)
                .Where(v => v.Value > (this._values.TryGetValue(v.Key, out var old) ? old : 0))
                .Select(v => v.Key)
                .ToList();
            return (newItems, improved, raised);
        }

        /// <summary>The state of one item that the account editor can change.</summary>
        private sealed record ItemState(object? Definition, byte Level, double Durability, bool HasSkill, int SocketCount, string Options, string Sets, string? Errtels, DateTime? ExpiresAtUtc)
        {
            public static ItemState Of(Item item) => new(
                item.Definition,
                item.Level,
                item.Durability,
                item.HasSkill,
                item.SocketCount,
                string.Join(';', item.ItemOptions.Select(o => $"{Ref(o.ItemOption)}:{o.Level}:{o.Index}").Order(StringComparer.Ordinal)),
                string.Join(';', item.ItemSetGroups.Select(s => $"{Ref(s.ItemSetGroup)}:{Ref(s.ItemDefinition)}").Order(StringComparer.Ordinal)),
                item.PentagramErrtels,
                item.ExpiresAtUtc);

            /// <summary>The identity of a configuration object within the loaded context (the same instance while the page is open).</summary>
            private static int Ref(object? value) => value is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);

            /// <summary>Anything but a lower level or less durability counts as better: another item or other options too.</summary>
            public bool IsBetterThan(ItemState old)
                => !ReferenceEquals(this.Definition, old.Definition)
                   || this.Level > old.Level
                   || this.Durability > old.Durability
                   || (this.HasSkill && !old.HasSkill)
                   || this.SocketCount > old.SocketCount
                   || !string.Equals(this.Options, old.Options, StringComparison.Ordinal)
                   || !string.Equals(this.Sets, old.Sets, StringComparison.Ordinal)
                   || !string.Equals(this.Errtels, old.Errtels, StringComparison.Ordinal)
                   || (this.ExpiresAtUtc ?? DateTime.MaxValue) > (old.ExpiresAtUtc ?? DateTime.MaxValue);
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
