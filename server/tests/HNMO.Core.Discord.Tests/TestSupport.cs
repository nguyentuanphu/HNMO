// <copyright file="TestSupport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using System.Collections;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;

/// <summary>
/// Shared vector-loading and deterministic fake helpers for <see cref="HNMO.Core.Discord.Tests"/>.
/// </summary>
internal static class TestSupport
{
    public const string FakeWebhookUrl = "https://discord.com/api/webhooks/123456789012345678/fake-webhook-token-value";
    public static readonly DateTime FixedUtc = new(2026, 12, 21, 5, 0, 0, DateTimeKind.Utc);

    public static JsonDocument LoadVector(string fileName)
    {
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Vectors", fileName);
        var json = File.ReadAllText(path, Encoding.UTF8);
        return JsonDocument.Parse(json);
    }

    public static ManualTimeProvider CreateFixedClock() => new(new DateTimeOffset(FixedUtc));

    public static InMemoryPersistenceContextProvider CreateInMemoryPersistence() => new();

    public static string ExpectedViForOq5(string originalVectorText, params (string Key, string FixedValue)[] replacements)
    {
        var result = originalVectorText;
        foreach (var (_, _) in replacements)
        {
            // Explicitly unused; callers map by key/case for clarity.
        }

        return result;
    }

    public sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now;

        public ManualTimeProvider(DateTimeOffset start)
        {
            this._now = start;
        }

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now = this._now.Add(delta);
    }

    public sealed class FakeGameServer : IGameServer
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public int Id { get; set; }

        public Guid ConfigurationId => Guid.Empty;

        public string Description { get; set; } = "Server 1";

        public ServerType Type => ServerType.GameServer;

        public ServerState ServerState { get; set; } = ServerState.Started;

        public int MaximumConnections { get; set; } = 100;

        public int CurrentConnections { get; set; }

        public bool ThrowOnGlobalMessage { get; set; }

        public HashSet<string> OnlinePlayers { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<(string Message, MessageType Type)> GlobalMessages { get; } = [];

        public List<string> DisconnectedPlayers { get; } = [];

        public List<string> BannedPlayers { get; } = [];

        public ValueTask StartAsync() => ValueTask.CompletedTask;

        public ValueTask ShutdownAsync() => ValueTask.CompletedTask;

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask GuildChatMessageAsync(uint guildId, string sender, string message) => ValueTask.CompletedTask;

        public ValueTask GuildDeletedAsync(uint guildId) => ValueTask.CompletedTask;

        public ValueTask GuildPlayerKickedAsync(string playerName) => ValueTask.CompletedTask;

        public ValueTask AllianceChatMessageAsync(uint guildId, string sender, string message) => ValueTask.CompletedTask;

        public ValueTask WorldChatMessageAsync(string sender, string message) => ValueTask.CompletedTask;

        public ValueTask SendGlobalMessageAsync(string message, MessageType messageType)
        {
            if (this.ThrowOnGlobalMessage)
            {
                throw new InvalidOperationException("Simulated server failure.");
            }

            this.GlobalMessages.Add((message, messageType));
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> DisconnectPlayerAsync(string playerName)
        {
            if (this.OnlinePlayers.Contains(playerName))
            {
                this.DisconnectedPlayers.Add(playerName);
                return ValueTask.FromResult(true);
            }

            return ValueTask.FromResult(false);
        }

        public ValueTask<bool> DisconnectAccountAsync(string accountName) => ValueTask.FromResult(false);

        public ValueTask<bool> BanPlayerAsync(string playerName)
        {
            if (this.OnlinePlayers.Contains(playerName))
            {
                this.BannedPlayers.Add(playerName);
                return ValueTask.FromResult(true);
            }

            return ValueTask.FromResult(false);
        }

        public ValueTask AssignGuildToPlayerAsync(string characterName, GuildMemberStatus guildStatus) => ValueTask.CompletedTask;

        public ValueTask PlayerAlreadyLoggedInAsync(byte serverId, string loginName) => ValueTask.CompletedTask;

        public ValueTask AllianceCreatedAsync(uint masterGuildId, uint memberGuildId) => ValueTask.CompletedTask;

        public ValueTask AllianceDisbandedAsync(uint masterGuildId, uint memberGuildId) => ValueTask.CompletedTask;

        public ValueTask GuildHostilityChangedAsync(uint guildIdA, IReadOnlyList<uint> allianceGuildIdsA, uint guildIdB, IReadOnlyList<uint> allianceGuildIdsB, bool created) => ValueTask.CompletedTask;

        public ValueTask FriendOnlineStateChangedAsync(string player, string friend, int serverId) => ValueTask.CompletedTask;

        public ValueTask LetterReceivedAsync(LetterHeader letter) => ValueTask.CompletedTask;

        public ValueTask InitializeMessengerAsync(MessengerInitializationData initializationData) => ValueTask.CompletedTask;

        public ValueTask ChatRoomCreatedAsync(ChatServerAuthenticationInfo authenticationInfo, string creatorName) => ValueTask.CompletedTask;

        public ValueTask FriendRequestAsync(string requester, string receiver) => ValueTask.CompletedTask;
    }

    public sealed class FakeEventPublisher : IEventPublisher
    {
        public List<(string Sender, string Message)> WorldMessages { get; } = [];

        public List<(uint GuildId, string Sender, string Message)> GuildMessages { get; } = [];

        public List<(uint GuildId, string Sender, string Message)> AllianceMessages { get; } = [];

        public List<GameEvent> Events { get; } = [];

        public ValueTask PlayerEnteredGameAsync(byte serverId, Guid characterId, string characterName) => ValueTask.CompletedTask;

        public ValueTask PlayerLeftGameAsync(byte serverId, Guid characterId, string characterName, uint guildId = 0) => ValueTask.CompletedTask;

        public ValueTask GuildMessageAsync(uint guildId, string sender, string message)
        {
            this.GuildMessages.Add((guildId, sender, message));
            return ValueTask.CompletedTask;
        }

        public ValueTask AllianceMessageAsync(uint guildId, string sender, string message)
        {
            this.AllianceMessages.Add((guildId, sender, message));
            return ValueTask.CompletedTask;
        }

        public ValueTask WorldChatMessageAsync(string sender, string message)
        {
            this.WorldMessages.Add((sender, message));
            return ValueTask.CompletedTask;
        }

        public ValueTask PlayerAlreadyLoggedInAsync(byte serverId, string loginName) => ValueTask.CompletedTask;

        public ValueTask GameEventAsync(GameEvent gameEvent)
        {
            this.Events.Add(gameEvent);
            return ValueTask.CompletedTask;
        }
    }

    public sealed class FakeDiscordGuildContext : IGuildServerContext
    {
        private readonly IGuildServerContext _inner = new InMemoryPersistenceContextProvider().CreateNewGuildContext();

        public Dictionary<string, GuildMembership> Memberships { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<Guid, string> GuildNames { get; } = [];

        public Dictionary<Guid, List<HNMO.DataModel.Entities.Guild>> Alliances { get; } = [];

        public bool HasChanges => false;

        public ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        public IDisposable SuspendChangeNotifications() => this._inner.SuspendChangeNotifications();

        public bool Detach(object item) => false;

        public void Attach(object item)
        {
        }

        public T CreateNew<T>(params object?[] args)
            where T : class => this._inner.CreateNew<T>(args);

        public object CreateNew(Type type, params object?[] args) => this._inner.CreateNew(type, args);

        public ValueTask<bool> DeleteAsync<T>(T obj)
            where T : class => ValueTask.FromResult(false);

        public Task<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken = default)
            where T : class => Task.FromResult<T?>(null);

        public Task<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken = default) => Task.FromResult<object?>(null);

        public ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken = default)
            where T : class => ValueTask.FromResult(Enumerable.Empty<T>());

        public ValueTask<IEnumerable> GetAsync(Type type, CancellationToken cancellationToken = default) => ValueTask.FromResult<IEnumerable>(Array.Empty<object>());

        public bool IsSupporting(Type type) => true;

        public void Dispose() => this._inner.Dispose();

        public ValueTask<GuildMembership?> GetGuildMembershipAsync(string characterName) =>
            ValueTask.FromResult(this.Memberships.TryGetValue(characterName, out var m) ? m : null);

        public ValueTask<IReadOnlyList<HNMO.DataModel.Entities.Guild>> GetAlliancesAsync(Guid guildId) =>
            ValueTask.FromResult<IReadOnlyList<HNMO.DataModel.Entities.Guild>>(this.Alliances.TryGetValue(guildId, out var list) ? list : []);

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetPersistentGuildNamesAsync(IReadOnlyCollection<Guid> guildIds) =>
            ValueTask.FromResult<IReadOnlyDictionary<Guid, string>>(
                this.GuildNames.Where(kv => guildIds.Contains(kv.Key)).ToDictionary(static kv => kv.Key, static kv => kv.Value));

        public ValueTask<bool> GuildWithNameExistsAsync(string name) => this._inner.GuildWithNameExistsAsync(name);

        public ValueTask<Guid?> GetPersistentGuildIdByNameAsync(string name) => this._inner.GetPersistentGuildIdByNameAsync(name);

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetMemberNamesAsync(Guid guildId) => this._inner.GetMemberNamesAsync(guildId);

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetGuildMasterNamesAsync(CancellationToken cancellationToken = default) => this._inner.GetGuildMasterNamesAsync(cancellationToken);

        public ValueTask<IReadOnlyList<HNMO.DataModel.Entities.Guild>> GetGuildsOrderedByNameAsync(int skip, int count, CancellationToken cancellationToken = default) => this._inner.GetGuildsOrderedByNameAsync(skip, count, cancellationToken);

        public ValueTask<IReadOnlyList<HNMO.DataModel.Entities.Guild>> SearchGuildsAsync(string searchTerm, int skip, int count, CancellationToken cancellationToken = default) => this._inner.SearchGuildsAsync(searchTerm, skip, count, cancellationToken);

        public ValueTask<IReadOnlyCollection<Guid>> GetAllianceMasterIdsAsync(IReadOnlyCollection<Guid> guildIds) => this._inner.GetAllianceMasterIdsAsync(guildIds);

        public ValueTask<int> CountGuildsAsync(string? searchTerm = null, CancellationToken cancellationToken = default) => this._inner.CountGuildsAsync(searchTerm!, cancellationToken);

        public ValueTask<GuildStatistics> GetGuildStatisticsAsync(CancellationToken cancellationToken = default) => this._inner.GetGuildStatisticsAsync(cancellationToken);
    }

    public sealed class FakeDiscordPlayerContext : IPlayerContext
    {
        public List<AccountExternalLink> Links { get; } = [];

        public List<GuildChatBinding> Bindings { get; } = [];

        public Dictionary<string, Guid> CharacterAccounts { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, CharacterStatus> CharacterStatuses { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, Guid> LoginAccounts { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<Guid, DateTime?> ChatBans { get; } = [];

        public int DbCallCount { get; set; }

        public bool HasChanges => false;

        public ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        public IDisposable SuspendChangeNotifications() => NoOpDisposable.Instance;

        public bool Detach(object item) => false;

        public void Attach(object item)
        {
        }

        public T CreateNew<T>(params object?[] args)
            where T : class
        {
            var instance = Activator.CreateInstance<T>();
            if (instance is AccountExternalLink link)
            {
                link.Id = Guid.NewGuid();
                this.Links.Add(link);
            }
            else if (instance is GuildChatBinding binding)
            {
                binding.Id = Guid.NewGuid();
                this.Bindings.Add(binding);
            }

            return instance;
        }

        public object CreateNew(Type type, params object?[] args) => throw new NotSupportedException();

        public ValueTask<bool> DeleteAsync<T>(T obj)
            where T : class
        {
            if (obj is AccountExternalLink link)
            {
                return ValueTask.FromResult(this.Links.Remove(link));
            }

            if (obj is GuildChatBinding binding)
            {
                return ValueTask.FromResult(this.Bindings.Remove(binding));
            }

            return ValueTask.FromResult(false);
        }

        public Task<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken = default)
            where T : class => Task.FromResult<T?>(null);

        public Task<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken = default) => Task.FromResult<object?>(null);

        public ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken = default)
            where T : class
        {
            if (typeof(T) == typeof(GuildChatBinding))
            {
                return ValueTask.FromResult(this.Bindings.Cast<T>());
            }

            return ValueTask.FromResult(Enumerable.Empty<T>());
        }

        public ValueTask<IEnumerable> GetAsync(Type type, CancellationToken cancellationToken = default) => ValueTask.FromResult<IEnumerable>(Array.Empty<object>());

        public bool IsSupporting(Type type) => true;

        public void Dispose()
        {
        }

        public ValueTask<Guid?> GetAccountIdByCharacterNameAsync(string characterName, CancellationToken cancellationToken = default)
        {
            this.DbCallCount++;
            return ValueTask.FromResult(this.CharacterAccounts.TryGetValue(characterName, out var id) ? id : (Guid?)null);
        }

        public ValueTask<Guid?> GetAccountIdByLoginNameAsync(string loginName, CancellationToken cancellationToken = default)
        {
            this.DbCallCount++;
            return ValueTask.FromResult(this.LoginAccounts.TryGetValue(loginName, out var id) ? id : (Guid?)null);
        }

        public ValueTask<CharacterStatus?> GetCharacterStatusAsync(string characterName, CancellationToken cancellationToken = default)
        {
            this.DbCallCount++;
            return ValueTask.FromResult(this.CharacterStatuses.TryGetValue(characterName, out var status) ? status : (CharacterStatus?)null);
        }

        public ValueTask<DateTime?> GetAccountChatBanUntilAsync(Guid accountId, CancellationToken cancellationToken = default)
        {
            this.DbCallCount++;
            return ValueTask.FromResult(this.ChatBans.GetValueOrDefault(accountId));
        }

        public ValueTask<AccountExternalLink?> GetAccountExternalLinkAsync(Guid accountId, string provider, CancellationToken cancellationToken = default)
        {
            this.DbCallCount++;
            return ValueTask.FromResult(this.Links.FirstOrDefault(l => l.AccountId == accountId && l.Provider == provider));
        }

        public ValueTask<AccountExternalLink?> GetAccountExternalLinkByUserAsync(string provider, string externalUserId, CancellationToken cancellationToken = default)
        {
            this.DbCallCount++;
            return ValueTask.FromResult(this.Links.FirstOrDefault(l => l.Provider == provider && l.ExternalUserId == externalUserId));
        }

        public ValueTask<AccountExternalLink?> GetAccountExternalLinkByCodeAsync(string provider, string codeHash, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Links.FirstOrDefault(l => l.Provider == provider && l.CodeHash == codeHash));

        public ValueTask<IReadOnlyList<AccountExternalLink>> GetAccountExternalLinksAsync(string provider, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AccountExternalLink>>(this.Links.Where(l => l.Provider == provider && accountIds.Contains(l.AccountId)).ToList());

        public ValueTask<IReadOnlyList<AccountExternalLink>> GetAccountExternalLinksAsync(Guid accountId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AccountExternalLink>>(this.Links.Where(l => l.AccountId == accountId).ToList());

        public ValueTask<(Guid AccountId, string? CharacterName, string? PreviousUserId)?> TryLinkAccountAsync(
            string provider,
            string codeHash,
            DateTime nowUtc,
            string externalUserId,
            string externalUserName,
            CancellationToken cancellationToken)
        {
            var match = this.Links.FirstOrDefault(l =>
                l.Provider == provider
                && string.Equals(l.CodeHash, codeHash, StringComparison.Ordinal)
                && l.CodeExpiresAt is { } exp
                && exp >= nowUtc);
            if (match is null)
            {
                return ValueTask.FromResult<(Guid, string?, string?)?>(null);
            }

            var prevOnAccount = match.ExternalUserId is not null && match.ExternalUserId != externalUserId
                ? match.ExternalUserId
                : null;

            this.Links.RemoveAll(l => l != match && l.Provider == provider && l.ExternalUserId == externalUserId);
            match.ExternalUserId = externalUserId;
            match.ExternalUserName = externalUserName;
            match.LinkedAt = nowUtc;
            match.CodeHash = null;
            match.CodeExpiresAt = null;
            return ValueTask.FromResult<(Guid, string?, string?)?>((match.AccountId, match.CharacterName, prevOnAccount));
        }

        public ValueTask<LetterBody?> GetLetterBodyByHeaderIdAsync(Guid headerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> CanSaveLetterAsync(LetterHeader letterHeader, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<AccountState?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<Account?> GetAccountByLoginNameAsync(string loginName, string password, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<Account?> GetAccountByLoginNameAsync(string loginName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IEnumerable<Account>> GetAccountsOrderedByLoginNameAsync(int skip, int count, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IEnumerable<Account>> SearchAccountsAsync(string searchTerm, int skip, int count, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<(IReadOnlyList<Account> Accounts, int Total)> SearchAccountPageAsync(string text, AccountState? state, int offset, int limit, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<AccountStatistics> GetAccountStatisticsAsync(DateTime registeredSince, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<MiniGameRankingSummary>> GetMiniGameLeaderboardAsync(IReadOnlyCollection<Guid> miniGameIds, DateTime? since, int count, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<Account?> GetAccountByCharacterNameAsync(string characterName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<CastleSiegePendingReward>> GetPendingCastleSiegeRewardsAsync(Guid characterId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<CashShopStorageItem>> GetCashShopStorageItemsAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<CashShopCoinGrant>> GetPendingCashShopCoinGrantsAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<CashShopCoinGrant>> GetLatestCashShopCoinGrantsAsync(Guid accountId, int maximumCount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<CashShopCoinGrant>> GetCashShopCoinHistoryAsync(Guid accountId, int offset, int maximumCount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyDictionary<string, int>> GetJewelBankBalancesAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<AssetOperation?> GetAssetOperationAsync(Guid operationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<AssetOperation>> GetPendingAssetOperationsAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<AssetOperationSummary>> GetRecentAssetOperationsAsync(int maximumCount, IReadOnlyCollection<string>? kinds = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<AssetCommitStatus> SaveChangesWithAssetOperationAsync(AssetOperationRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void AcceptChangesOfCommittedOperation()
        {
        }

        public ValueTask<CashShopCoinGrant?> GetCashShopCoinGrantByReferenceAsync(string reference, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<GuildChatBinding>> GetGuildChatBindingsAsync(Guid guildId, Guid allianceMasterGuildId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyDictionary<string, Guid>> GetAccountIdsByCharacterNamesAsync(IReadOnlyCollection<string> characterNames, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<GensMember?> GetGensMemberAsync(Guid characterId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<GensAbuse?> GetGensAbuseAsync(Guid killerId, Guid victimId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<CharacterSummary>> GetCharacterRankingAsync(Guid levelAttributeId, Guid masterLevelAttributeId, Guid resetsAttributeId, int count, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<CharacterSummary?> GetCharacterSummaryAsync(string characterName, Guid levelAttributeId, Guid masterLevelAttributeId, Guid resetsAttributeId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        private sealed class NoOpDisposable : IDisposable
        {
            public static readonly NoOpDisposable Instance = new();

            public void Dispose()
            {
            }
        }
    }
}
