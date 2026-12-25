// <copyright file="TestToolsService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Preset character loadouts for bulk test accounts (C5).</summary>
public enum TestAccountPreset
{
    Lv1Empty,
    Lv400StarterKit,
    Lv400FullSet,
}

/// <summary>Rights level for bulk GM accounts (C5).</summary>
public enum TestGmRights
{
    Helper,
    GameMaster,
}

/// <summary>Behaviour mode for server-side simulated test bots (C5).</summary>
public enum TestBotBehaviour
{
    Idle,
    Wander,
    Hunt,
}

/// <summary>Credential generated once by Test Tools (never persisted in plaintext).</summary>
/// <param name="LoginName">Account login name.</param>
/// <param name="Password">One-time generated password.</param>
/// <param name="Kind">Account kind (Test / Helper / GM).</param>
/// <param name="CharacterName">Created character name.</param>
public sealed record GeneratedTestCredential(string LoginName, string Password, string Kind, string CharacterName);

/// <summary>Server-side simulated bot instance (C5).</summary>
public sealed class SimulatedTestBot
{
    public required string Name { get; init; }

    public byte MapNumber { get; set; }

    public byte X { get; set; }

    public byte Y { get; set; }

    public TestBotBehaviour Behaviour { get; set; }

    public long TicksCompleted { get; set; }
}

/// <summary>
/// Host-only Test Tools service (C5): bulk test/GM accounts, simulated bots, and safe test-data cleanup.
/// Refuses every operation when <see cref="AdminPanelEnvironment.AreTestToolsAvailable"/> is <c>false</c>.
/// </summary>
public sealed class TestToolsService : IDisposable
{
    private readonly IPersistenceContextProvider _persistence;
    private readonly ISharedPersistenceContextProvider? _sharedPersistence;
    private readonly GameConfiguration? _gameConfiguration;
    private readonly string? _registryPath;
    private readonly IHubFeatureGate _featureGate;
    private readonly object _botGate = new();
    private readonly List<SimulatedTestBot> _bots = [];
    private Timer? _botTimer;
    private long _botErrors;
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="TestToolsService"/> class.</summary>
    /// <param name="persistence">Persistence context provider.</param>
    /// <param name="gameConfiguration">Optional game configuration.</param>
    /// <param name="registryPath">Optional test account registry file override.</param>
    /// <param name="featureGate">Optional Hub feature gate override.</param>
    /// <param name="sharedPersistence">The accounts of all seasons, when they are in another database.</param>
    public TestToolsService(
        IPersistenceContextProvider persistence,
        GameConfiguration? gameConfiguration = null,
        string? registryPath = null,
        IHubFeatureGate? featureGate = null,
        ISharedPersistenceContextProvider? sharedPersistence = null)
    {
        this._persistence = persistence;
        this._sharedPersistence = sharedPersistence is not null && SharedPersistenceResolver.IsSeparateProvider(persistence, sharedPersistence) ? sharedPersistence : null;
        this._gameConfiguration = gameConfiguration;
        this._registryPath = registryPath;
        this._featureGate = featureGate ?? HubFeatureGate.Default;
        this._featureGate.FeatureAvailabilityChanged += this.OnFeatureAvailabilityChanged;
    }

    /// <summary>Gets the active simulated bots count.</summary>
    public int ActiveBotCount
    {
        get
        {
            lock (this._botGate)
            {
                return this._bots.Count;
            }
        }
    }

    /// <summary>Gets total bot ticks executed.</summary>
    public long TotalBotTicks
    {
        get
        {
            lock (this._botGate)
            {
                return this._bots.Sum(b => b.TicksCompleted);
            }
        }
    }

    /// <summary>Gets total errors observed during bot simulation.</summary>
    public long BotErrors => Interlocked.Read(ref this._botErrors);

    /// <summary>Gets a snapshot of active bots.</summary>
    public IReadOnlyList<SimulatedTestBot> GetBots()
    {
        lock (this._botGate)
        {
            return this._bots.ToList();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        this._featureGate.FeatureAvailabilityChanged -= this.OnFeatureAvailabilityChanged;
        this.StopAllBots();
    }

    private void OnFeatureAvailabilityChanged(object? sender, EventArgs e)
    {
        if (!this._featureGate.IsFeatureAllowed("scale-bots:test-bots"))
        {
            this.StopAllBots();
        }
    }

    /// <summary>Creates bulk test accounts with the chosen preset.</summary>
    public async Task<IReadOnlyList<GeneratedTestCredential>> CreateTestAccountsAsync(
        string nameStart,
        int count,
        TestAccountPreset preset,
        CancellationToken cancellationToken = default)
    {
        this.EnsureTestToolsAllowed();
        var prefix = SanitizePrefix(nameStart, "qatest");
        var clamped = Math.Clamp(count, 1, 100);
        var created = new List<GeneratedTestCredential>(clamped);
        var accounts = new List<Account>(clamped);

        var config = this._gameConfiguration ?? (await this._persistence.CreateNewContext().GetAsync<GameConfiguration>(cancellationToken).ConfigureAwait(false)).FirstOrDefault() ?? new GameConfiguration();
        using var context = this._persistence.CreateNewPlayerContext(config);
        var existingAccounts = (await context.GetAsync<Account>(cancellationToken).ConfigureAwait(false))
            .Select(a => a.LoginName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        await this.AddSharedLoginsAsync(config, existingAccounts, cancellationToken).ConfigureAwait(false);
        var dkClass = config.CharacterClasses?.FirstOrDefault(c => c.Number == 4) ?? config.CharacterClasses?.FirstOrDefault();

        var suffix = 1;
        for (var i = 0; i < clamped; i++)
        {
            string login;
            do
            {
                login = Truncate10($"{prefix}{suffix++}");
            }
            while (!existingAccounts.Add(login));

            var password = GeneratePassword();
            var account = context.CreateNew<Account>();
            accounts.Add(account);
            account.LoginName = login;
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password);
            account.State = AccountState.Normal;
            account.EMail = $"{login}@test.local";
            account.Vault = context.CreateNew<ItemStorage>();

            var charName = Truncate10($"c_{login}");
            var character = context.CreateNew<Character>();
            character.Name = charName;
            if (dkClass is not null)
            {
                // As the game itself does it. The base values of the class are no attributes of a character: with those, it couldn't
                // enter the game.
                context.InitializeNewCharacter(character, dkClass);
            }

            character.Inventory ??= context.CreateNew<ItemStorage>();
            character.Inventory.Money = preset switch
            {
                TestAccountPreset.Lv400StarterKit => 1_000_000,
                TestAccountPreset.Lv400FullSet => 50_000_000,
                _ => 0,
            };

            if (preset != TestAccountPreset.Lv1Empty)
            {
                SetLevel(character, config, 400);
            }

            if (dkClass is not null)
            {
                context.FillVitalAttributes(account, character, config);
            }

            account.Characters.Add(character);
            created.Add(new GeneratedTestCredential(login, password, $"Test ({preset})", charName));
        }

        await this.CreateSharedAccountsAsync(config, accounts, cancellationToken).ConfigureAwait(false);
        if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Could not save changes to the database.");
        }

        TestAccountRegistry.Register(created.Select(c => c.LoginName), this._registryPath);
        RecordAudit($"Created {created.Count} test account(s) (prefix='{prefix}', preset={preset}).");
        return created;
    }

    private static void SetLevel(Character character, GameConfiguration configuration, short level)
    {
        if (character.Attributes.FirstOrDefault(a => a.Definition == Stats.Level) is not { } attribute)
        {
            return;
        }

        level = configuration.MaximumLevel > 0 ? Math.Min(level, configuration.MaximumLevel) : level;
        attribute.Value = level;
        character.Experience = GameContext.BuildExperienceTable(configuration.ExperienceFormula, level)[level];
        var pointsPerLevel = character.CharacterClass?.StatAttributes.FirstOrDefault(a => a.Attribute == Stats.PointsPerLevelUp)?.BaseValue ?? 0;
        character.LevelUpPoints = (int)((level - 1) * pointsPerLevel);
    }

    /// <summary>Creates bulk GM / Helper accounts.</summary>
    public async Task<IReadOnlyList<GeneratedTestCredential>> CreateGmAccountsAsync(
        string nameStart,
        int count,
        TestGmRights rights,
        CancellationToken cancellationToken = default)
    {
        this.EnsureTestToolsAllowed();
        var prefix = SanitizePrefix(nameStart, "qagm");
        var clamped = Math.Clamp(count, 1, 20);
        var created = new List<GeneratedTestCredential>(clamped);
        var accounts = new List<Account>(clamped);

        var config = this._gameConfiguration ?? new GameConfiguration();
        using var context = this._persistence.CreateNewPlayerContext(config);
        var existingAccounts = (await context.GetAsync<Account>(cancellationToken).ConfigureAwait(false))
            .Select(a => a.LoginName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        await this.AddSharedLoginsAsync(config, existingAccounts, cancellationToken).ConfigureAwait(false);

        var suffix = 1;
        for (var i = 0; i < clamped; i++)
        {
            string login;
            do
            {
                login = Truncate10($"{prefix}{suffix++}");
            }
            while (!existingAccounts.Add(login));

            var password = GeneratePassword();
            var account = context.CreateNew<Account>();
            accounts.Add(account);
            account.LoginName = login;
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password);
            account.State = AccountState.GameMaster;
            account.EMail = $"{login}@test.local";
            account.Vault = context.CreateNew<ItemStorage>();

            created.Add(new GeneratedTestCredential(login, password, rights == TestGmRights.Helper ? "Helper" : "GM", "—"));
        }

        await this.CreateSharedAccountsAsync(config, accounts, cancellationToken).ConfigureAwait(false);
        if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Could not save changes to the database.");
        }

        TestAccountRegistry.Register(created.Select(c => c.LoginName), this._registryPath);
        RecordAudit($"Created {created.Count} {rights} account(s) (prefix='{prefix}').");
        return created;
    }

    /// <summary>Starts server-side simulated bots across the chosen maps.</summary>
    public int StartBots(int count, IReadOnlyList<byte> maps, TestBotBehaviour behaviour, bool startBackgroundTimer = true)
    {
        this.EnsureTestToolsAllowed();
        if (HNMO.GameLogic.Bots.BotLimit.IsLimited)
        {
            throw new InvalidOperationException("Simulated bots need a linked HNMO account.");
        }

        var clamped = Math.Clamp(count, 1, 100);
        var mapList = maps.Count > 0 ? maps : new byte[] { 0 };

        lock (this._botGate)
        {
            this._bots.Clear();
            for (var i = 0; i < clamped; i++)
            {
                var map = mapList[i % mapList.Count];
                this._bots.Add(new SimulatedTestBot
                {
                    Name = $"bot_{i + 1:D2}",
                    MapNumber = map,
                    X = (byte)(120 + (i % 20)),
                    Y = (byte)(120 + ((i / 20) % 20)),
                    Behaviour = behaviour,
                });
            }

            if (startBackgroundTimer && this._botTimer is null)
            {
                this._botTimer = new Timer(_ => this.TickBots(1), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            }
        }

        RecordAudit($"Started {clamped} simulated bot(s) (maps=[{string.Join(',', mapList)}], behaviour={behaviour}).");
        return clamped;
    }

    /// <summary>Advances all active bots by <paramref name="ticks"/> simulation steps.</summary>
    public void TickBots(int ticks = 1)
    {
        if (!this._featureGate.IsFeatureAllowed("scale-bots:test-bots"))
        {
            this.StopAllBots();
            return;
        }

        var effectiveTicks = ticks;
        if (effectiveTicks == 1 && TestModeSpeedController.Default.GetSnapshot() is { IsTestModeEnabled: true, SpeedMultiplier: >= TestModeSpeedController.MinMultiplier and var mult })
        {
            effectiveTicks = Math.Clamp(mult, 1, TestModeSpeedController.MaxMultiplier);
        }

        try
        {
            lock (this._botGate)
            {
                foreach (var bot in this._bots)
                {
                    for (var t = 0; t < effectiveTicks; t++)
                    {
                        if (bot.Behaviour != TestBotBehaviour.Idle)
                        {
                            var delta = (int)((bot.TicksCompleted % 4) switch { 0 => 1, 1 => 1, 2 => -1, _ => -1 });
                            bot.X = (byte)Math.Clamp(bot.X + delta, 10, 240);
                            bot.Y = (byte)Math.Clamp(bot.Y + (bot.Behaviour == TestBotBehaviour.Hunt ? delta : 0), 10, 240);
                        }

                        bot.TicksCompleted++;
                    }
                }
            }
        }
        catch
        {
            Interlocked.Increment(ref this._botErrors);
        }
    }

    /// <summary>Stops all simulated bots.</summary>
    public int StopAllBots()
    {
        int stopped;
        lock (this._botGate)
        {
            stopped = this._bots.Count;
            this._bots.Clear();
            this._botTimer?.Dispose();
            this._botTimer = null;
        }

        if (stopped > 0 && AdminPanelEnvironment.AreTestToolsAvailable)
        {
            RecordAudit($"Stopped {stopped} simulated bot(s).");
        }

        return stopped;
    }

    /// <summary>Deletes ONLY accounts registered by Test Tools and stops all bots.</summary>
    public async Task<int> DeleteAllTestDataAsync(CancellationToken cancellationToken = default)
    {
        this.EnsureTestToolsAllowed();
        this.StopAllBots();
        var testLogins = TestAccountRegistry.List(this._registryPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var deleted = 0;
        if (testLogins.Count > 0)
        {
            var config = this._gameConfiguration ?? new GameConfiguration();
            await this.DeleteSharedAccountsAsync(config, testLogins, cancellationToken).ConfigureAwait(false);
            using var context = this._persistence.CreateNewPlayerContext(config);
            var accounts = (await context.GetAsync<Account>(cancellationToken).ConfigureAwait(false)).ToList();
            foreach (var account in accounts)
            {
                if (testLogins.Contains(account.LoginName))
                {
                    await context.DeleteAsync(account).ConfigureAwait(false);
                    deleted++;
                }
            }

            if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("Could not save changes to the database.");
            }
        }

        TestModeSpeedController.Default.KeepUsed(testLogins);
        TestAccountRegistry.Clear(this._registryPath);
        TestModeSpeedController.Default.Reset(isHostCaller: true, actor: "host", out _);
        RecordAudit($"Deleted all test data ({deleted} test/GM account(s) removed; real accounts untouched).");
        return deleted;
    }

    private async ValueTask AddSharedLoginsAsync(GameConfiguration config, HashSet<string> logins, CancellationToken cancellationToken)
    {
        if (this._sharedPersistence is null)
        {
            return;
        }

        using var shared = this._sharedPersistence.CreateSharedPlayerContext(config);
        logins.UnionWith((await shared.GetAccountsOrderedByLoginNameAsync(0, int.MaxValue, cancellationToken).ConfigureAwait(false)).Select(static account => account.LoginName));
    }

    /// <summary>The login reads the shared accounts, so an account of this season alone could not sign in.</summary>
    private async ValueTask CreateSharedAccountsAsync(GameConfiguration config, IReadOnlyList<Account> accounts, CancellationToken cancellationToken)
    {
        if (this._sharedPersistence is null)
        {
            return;
        }

        using var shared = this._sharedPersistence.CreateSharedPlayerContext(config);
        foreach (var account in accounts)
        {
            var copy = shared.CreateNew<Account>();
            copy.LoginName = account.LoginName;
            copy.PasswordHash = account.PasswordHash;
            copy.State = account.State;
            copy.EMail = account.EMail;
            copy.RegistrationDate = DateTime.UtcNow;
        }

        await shared.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask DeleteSharedAccountsAsync(GameConfiguration config, IEnumerable<string> logins, CancellationToken cancellationToken)
    {
        if (this._sharedPersistence is null)
        {
            return;
        }

        using var shared = this._sharedPersistence.CreateSharedPlayerContext(config);
        foreach (var login in logins)
        {
            if (await shared.GetAccountByLoginNameAsync(login, cancellationToken).ConfigureAwait(false) is { } account)
            {
                await shared.DeleteAsync(account).ConfigureAwait(false);
            }
        }

        await shared.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets the current test-mode speed and fast click-to-move snapshot.</summary>
    /// <returns>Current snapshot (always <c>1x</c> / off when Test mode is disabled).</returns>
    public TestModeSpeedSnapshot GetTestSpeedSnapshot() => TestModeSpeedController.Default.GetSnapshot();

    /// <summary>Gets recent audit entries for test-mode speed changes and blocked attempts.</summary>
    /// <returns>Newest-first audit entries.</returns>
    public IReadOnlyList<TestModeSpeedAuditEntry> GetTestSpeedAudit() => TestModeSpeedController.Default.GetAuditEntries();

    /// <summary>
    /// Updates test-mode game speed (<c>1</c> = off or <c>2..100</c>) and fast click-to-move on the host computer.
    /// </summary>
    /// <param name="speedMultiplier">Requested speed multiplier (<c>1</c> or <c>2..100</c>).</param>
    /// <param name="fastClickToMove">Whether fast click-to-move is enabled.</param>
    /// <param name="isHostCaller">Whether the caller sits directly on the host computer.</param>
    /// <param name="actor">Actor name for audit logging.</param>
    /// <returns>Updated snapshot.</returns>
    public TestModeSpeedSnapshot SetTestSpeed(int speedMultiplier, bool fastClickToMove, bool isHostCaller, string? actor = null)
    {
        EnsureTestModeEnabled();
        if (!TestModeSpeedController.Default.TryUpdate(speedMultiplier, fastClickToMove, isHostCaller, actor ?? "host", out var error))
        {
            throw new InvalidOperationException(error ?? "Unable to update test-mode speed.");
        }

        return TestModeSpeedController.Default.GetSnapshot();
    }

    /// <summary>Resets test-mode game speed to <c>1x</c> and disables fast click-to-move.</summary>
    /// <param name="isHostCaller">Whether the caller sits directly on the host computer.</param>
    /// <param name="actor">Actor name for audit logging.</param>
    /// <returns>Reset snapshot.</returns>
    public TestModeSpeedSnapshot ResetTestSpeed(bool isHostCaller, string? actor = null)
    {
        EnsureTestModeEnabled();
        if (!TestModeSpeedController.Default.Reset(isHostCaller, actor ?? "host", out var error))
        {
            throw new InvalidOperationException(error ?? "Unable to reset test-mode speed.");
        }

        return TestModeSpeedController.Default.GetSnapshot();
    }

    /// <summary>The speed needs Test mode only: whatever else is switched off, the host can always turn it off.</summary>
    private static void EnsureTestModeEnabled()
    {
        if (!AdminPanelEnvironment.AreTestToolsAvailable)
        {
            throw new InvalidOperationException("Test tools are only available when Test mode is enabled.");
        }
    }

    private void EnsureTestToolsAllowed()
    {
        EnsureTestModeEnabled();

        if (!this._featureGate.IsFeatureAllowed("scale-bots:test-bots"))
        {
            throw new InvalidOperationException("Test tools are disabled by Hub feature policy (scale-bots:test-bots).");
        }
    }

    private static string SanitizePrefix(string? raw, string fallback)
    {
        var sb = new StringBuilder();
        foreach (var ch in (raw ?? string.Empty).Trim())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }

        return sb.Length > 0 ? sb.ToString()[..Math.Min(sb.Length, 7)] : fallback;
    }

    private static string Truncate10(string value) =>
        value.Length <= 10 ? value : value[..10];

    private static string GeneratePassword()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
        var chars = new char[14];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }

        return new string(chars);
    }

    private static void RecordAudit(string details)
    {
        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"test-tools-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Administration,
            Account = "host",
            Details = details,
        });
    }
}
