// <copyright file="WorldsOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.Worlds;

/// <summary>
/// Audited Admin Panel operations for managing multi-world databases, templates, Sydney opening dates,
/// and one-off character transfers (ROADMAP 15.7).
/// </summary>
/// <param name="worldRegistry">Shared world registry.</param>
/// <param name="serverProvider">Running server provider.</param>
/// <param name="persistenceProvider">Default persistence context provider.</param>
/// <param name="executor">Authorized audit executor.</param>
/// <param name="loginServer">Reserves the account while one of its characters moves; refuses when it is online.</param>
public sealed class WorldsOperations(
    WorldRegistryService worldRegistry,
    IServerProvider serverProvider,
    IPersistenceContextProvider persistenceProvider,
    AdminOperationExecutor executor,
    ILoginServer? loginServer = null)
{
    /// <summary>Gets all configured worlds with live online counts (read-only; gated by Viewer).</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Worlds list.</returns>
    [NotExposedToAgents("World database topology management uses the interactive Admin Panel /worlds page.")]
    public async ValueTask<IReadOnlyList<WorldDefinition>> GetWorldsAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(AdminRoles.Viewer, cancellationToken).ConfigureAwait(false);
        var liveServers = serverProvider.Servers.OfType<IGameServer>().ToArray();
        var worlds = worldRegistry.GetWorlds();
        var liveLookup = liveServers.ToLookup(s => s.Id);
        using var context = persistenceProvider.CreateNewContext();
        var definitions = (await context.GetAsync<GameServerDefinition>(cancellationToken).ConfigureAwait(false))
            .ToDictionary(d => (int)d.ServerID);
        var rateStore = GameServerRateStore.OpenDefault();

        foreach (var world in worlds)
        {
            var matched = world.ServerIds
                .SelectMany(id => liveLookup[id])
                .ToArray();
            if (matched.Length > 0)
            {
                world.CachedOnlinePlayers = matched.Sum(s => s is IGameServerContextProvider provider
                    ? provider.Context.LoadIndicatorPlayerCount
                    : s.CurrentConnections);
            }

            PopulateLiveRates(world, definitions, liveLookup, rateStore);
        }

        return worlds;
    }

    /// <summary>Gets the season's basic EXP rate multiplier from <see cref="GameConfiguration"/> (read-only; defaults to <c>1.0</c>).</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The basic experience rate multiplier.</returns>
    [NotExposedToAgents("World database topology management uses the interactive Admin Panel /worlds page.")]
    public async ValueTask<double> GetBaseExperienceRateAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(AdminRoles.Viewer, cancellationToken).ConfigureAwait(false);
        using var context = persistenceProvider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>(cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        return config is { ExperienceRate: > 0 } ? config.ExperienceRate : 1.0;
    }

    /// <summary>Ensures the default "main" world exists and is registered (explicit write path).</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Audited operation result.</returns>
    [NotExposedToAgents("World database topology management uses the interactive Admin Panel /worlds page.")]
    public ValueTask<JsonObject> EnsureDefaultWorldAsync(CancellationToken cancellationToken = default)
        => executor.ExecuteAsync(
            AdminRoles.Administrator,
            "world_ensure_default",
            new { },
            _ =>
            {
                var liveServers = serverProvider.Servers.OfType<IGameServer>().ToArray();
                if (liveServers.Length > 0 && worldRegistry.GetWorldContextProvider("main") is null)
                {
                    worldRegistry.RegisterWorldContextProvider("main", persistenceProvider);
                }

                worldRegistry.EnsureDefaultWorld(liveServers.Select(s => s.Id));
                return ValueTask.FromResult(AdminReadResult.From(new { summary = "Ensured default world." }));
            },
            cancellationToken);

    /// <summary>Gets recorded one-off character transfers.</summary>
    /// <returns>Transfer audit records.</returns>
    [NotExposedToAgents("Transfer audit history is inspected directly on the Admin Panel /worlds page.")]
    public IReadOnlyList<WorldTransferRecord> GetTransfers() => worldRegistry.GetTransfers();

    /// <summary>Creates or updates a world's database/rates/opening settings and applies changed rates to live matching servers.</summary>
    /// <param name="world">World definition.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Audited operation result.</returns>
    [NotExposedToAgents("Modifying world database endpoints and opening dates requires interactive Admin Panel review.")]
    public async ValueTask<JsonObject> SaveWorldAsync(WorldDefinition world, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        var existing = worldRegistry.GetWorlds()
            .FirstOrDefault(w => string.Equals(w.WorldId, world.WorldId?.Trim(), StringComparison.OrdinalIgnoreCase));
        var applyExp = true;
        var applyDrop = true;
        var applyZen = true;
        if (existing is not null)
        {
            using var context = persistenceProvider.CreateNewContext();
            var definitions = (await context.GetAsync<GameServerDefinition>(cancellationToken).ConfigureAwait(false))
                .ToDictionary(d => (int)d.ServerID);
            var liveLookup = serverProvider.Servers.OfType<IGameServer>().ToLookup(s => s.Id);
            if (TryGetLiveRates(existing.ServerIds, definitions, liveLookup, GameServerRateStore.OpenDefault(), out var live))
            {
                applyExp = Math.Abs(world.ExperienceMultiplier - live.ExpMin) > 0.0001;
                applyDrop = Math.Abs(world.DropMultiplier - live.DropMin) > 0.0001;
                applyZen = Math.Abs(world.ZenMultiplier - live.ZenMin) > 0.0001;
            }
        }

        return await this.SaveWorldAsync(world, applyExp, applyDrop, applyZen, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Creates or updates a world's database/rates/opening settings and applies only the specified rates to live matching servers.</summary>
    /// <param name="world">World definition.</param>
    /// <param name="applyExperience">Whether to write <see cref="WorldDefinition.ExperienceMultiplier"/> to the world's servers.</param>
    /// <param name="applyDrop">Whether to write <see cref="WorldDefinition.DropMultiplier"/> to the world's servers.</param>
    /// <param name="applyZen">Whether to write <see cref="WorldDefinition.ZenMultiplier"/> to the world's servers.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Audited operation result.</returns>
    [NotExposedToAgents("Modifying world database endpoints and opening dates requires interactive Admin Panel review.")]
    public ValueTask<JsonObject> SaveWorldAsync(
        WorldDefinition world,
        bool applyExperience,
        bool applyDrop,
        bool applyZen,
        CancellationToken cancellationToken = default)
        => executor.ExecuteAsync(
            AdminRoles.Administrator,
            "world_upsert",
            new { world.WorldId, world.NameEn, world.DatabaseName, world.ExperienceMultiplier, world.DropMultiplier, world.ZenMultiplier, world.TransferEnabled },
            async _ =>
            {
                var saved = worldRegistry.UpsertWorld(world);
                await this.ApplyLiveRatesIfHostedAsync(saved, applyExperience, applyDrop, applyZen, cancellationToken).ConfigureAwait(false);
                return AdminReadResult.From(new { saved.WorldId, saved.DatabaseName, saved.IsRunning, summary = $"Saved world '{saved.WorldId}'." });
            },
            cancellationToken);

    /// <summary>Starts or stops a world and its assigned game servers.</summary>
    /// <param name="worldId">World identifier.</param>
    /// <param name="start"><c>true</c> to start, <c>false</c> to stop.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Audited operation result.</returns>
    [NotExposedToAgents("Starting or stopping an entire game world requires interactive Admin Panel confirmation.")]
    public ValueTask<JsonObject> SetWorldRunningAsync(string worldId, bool start, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync(
            AdminRoles.Operator,
            "world_toggle_run",
            new { worldId, start },
            async _ =>
            {
                var updated = await worldRegistry.SetWorldRunningAsync(worldId, start, serverProvider).ConfigureAwait(false);
                return AdminReadResult.From(new { updated.WorldId, updated.IsRunning, summary = $"World '{updated.WorldId}' running={updated.IsRunning}." });
            },
            cancellationToken);

    /// <summary>Creates a new world cloned from an existing template world.</summary>
    /// <param name="request">Template creation request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Created world summary.</returns>
    [NotExposedToAgents("Provisioning a new world database from a template requires interactive Admin Panel confirmation.")]
    public ValueTask<JsonObject> CreateFromTemplateAsync(WorldTemplateCreateRequest request, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync(
            AdminRoles.Administrator,
            "world_create_template",
            new { request.SourceWorldId, request.NewWorldId, request.DatabaseName, request.Mode, request.OpeningSydneyText, request.TransferEnabled },
            async _ =>
            {
                if (request.Mode == WorldTemplateMode.CopiedCharacters && !worldRegistry.IsCharacterTransferAvailable)
                {
                    throw new AdminOperationException(
                        AdminOperationException.L(
                            "Copying characters to another world isn't available yet. All characters stay where they are.",
                            "Chức năng sao chép nhân vật sang thế giới khác chưa sẵn sàng. Mọi nhân vật vẫn giữ nguyên."),
                        AdminOperationErrorKind.Conflict);
                }

                if (worldRegistry.GetWorldContextProvider(request.SourceWorldId) is null && string.Equals(request.SourceWorldId, "main", StringComparison.OrdinalIgnoreCase))
                {
                    worldRegistry.RegisterWorldContextProvider("main", persistenceProvider);
                }

                var created = await worldRegistry.CreateWorldFromTemplateAsync(request).ConfigureAwait(false);
                await this.ApplyLiveRatesIfHostedAsync(created, true, true, true, cancellationToken).ConfigureAwait(false);
                return AdminReadResult.From(new { created.WorldId, created.DatabaseName, created.TemplateMode, openingSydney = created.FormatOpeningSydney() });
            },
            cancellationToken);

    /// <summary>Gets a value indicating whether characters can be moved or copied to another world.</summary>
    public bool IsCharacterTransferAvailable
    {
        [NotExposedToAgents("It only tells the page whether the choice is there; the operations refuse by themselves.")]
        get => worldRegistry.IsCharacterTransferAvailable;
    }

    /// <summary>Performs a one-off character transfer between two isolated world databases.</summary>
    /// <param name="sourceWorldId">Source world ID.</param>
    /// <param name="targetWorldId">Destination world ID.</param>
    /// <param name="accountLogin">Account login name.</param>
    /// <param name="characterName">Character name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Transfer audit summary.</returns>
    [NotExposedToAgents("One-off cross-world character transfers modify separate world databases and require interactive confirmation.")]
    public ValueTask<JsonObject> TransferCharacterOnceAsync(
        string sourceWorldId,
        string targetWorldId,
        string accountLogin,
        string characterName,
        CancellationToken cancellationToken = default)
        => executor.ExecuteAsync(
            AdminRoles.Administrator,
            "world_transfer_character",
            new { sourceWorldId, targetWorldId, accountLogin, characterName },
            async _ =>
            {
                if (!worldRegistry.IsCharacterTransferAvailable)
                {
                    throw new AdminOperationException(
                        AdminOperationException.L(
                            "Moving a character to another world isn't available yet. The character stays where it is.",
                            "Chức năng chuyển nhân vật sang thế giới khác chưa sẵn sàng. Nhân vật vẫn giữ nguyên."),
                        AdminOperationErrorKind.Conflict);
                }

                // The account must be offline, and stays unable to log in while its character moves: a character
                // in play would be copied with stale progress, and a save after the move could bring it back.
                var login = accountLogin.Trim();
                var reservation = RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
                if (loginServer is not null && !await loginServer.TryReserveAccountAsync(login, reservation).ConfigureAwait(false))
                {
                    throw new AdminOperationException(
                        AdminOperationException.L(
                            "The account is logged in. Log it out before moving one of its characters.",
                            "Tài khoản đang đăng nhập. Vui lòng đăng xuất trước khi chuyển nhân vật."),
                        AdminOperationErrorKind.Conflict);
                }

                try
                {
                    var record = await worldRegistry.TransferCharacterOnceAsync(sourceWorldId, targetWorldId, accountLogin, characterName, "admin", cancellationToken).ConfigureAwait(false);
                    return AdminReadResult.From(new { record.TransferId, record.SourceWorldId, record.TargetWorldId, record.CharacterName, record.TransferredAtUtc });
                }
                finally
                {
                    if (loginServer is not null)
                    {
                        await loginServer.ReleaseAccountReservationAsync(login, reservation).ConfigureAwait(false);
                    }
                }
            },
            cancellationToken);

    private static void PopulateLiveRates(
        WorldDefinition world,
        IReadOnlyDictionary<int, GameServerDefinition> definitions,
        ILookup<int, IGameServer> liveLookup,
        GameServerRateStore rateStore)
    {
        if (!TryGetLiveRates(world.ServerIds, definitions, liveLookup, rateStore, out var live))
        {
            return;
        }

        world.ExperienceMultiplier = live.ExpMin;
        world.LiveExperienceMax = Math.Abs(live.ExpMax - live.ExpMin) > 0.0001 ? live.ExpMax : null;
        world.DropMultiplier = live.DropMin;
        world.LiveDropMax = Math.Abs(live.DropMax - live.DropMin) > 0.0001 ? live.DropMax : null;
        world.ZenMultiplier = live.ZenMin;
        world.LiveZenMax = Math.Abs(live.ZenMax - live.ZenMin) > 0.0001 ? live.ZenMax : null;
    }

    private static bool TryGetLiveRates(
        IEnumerable<int> serverIds,
        IReadOnlyDictionary<int, GameServerDefinition> definitions,
        ILookup<int, IGameServer> liveLookup,
        GameServerRateStore rateStore,
        out (double ExpMin, double ExpMax, double DropMin, double DropMax, double ZenMin, double ZenMax) result)
    {
        var rates = new List<(double Exp, double Drop, double Zen)>();
        foreach (var sid in serverIds.Distinct())
        {
            if (definitions.TryGetValue(sid, out var def))
            {
                var exp = def.ExperienceRate > 0 ? def.ExperienceRate : 1.0f;
                var (drop, zen) = rateStore.GetRates(def.ServerID);
                rates.Add((exp, drop, zen));
            }
            else if (liveLookup[sid].OfType<IGameServerContextProvider>().FirstOrDefault() is { } provider)
            {
                var (drop, zen) = rateStore.GetRates(provider.Context.Id);
                rates.Add((provider.Context.ExperienceRate, drop, zen));
            }
        }

        if (rates.Count == 0)
        {
            result = default;
            return false;
        }

        result = (
            rates.Min(r => r.Exp),
            rates.Max(r => r.Exp),
            rates.Min(r => r.Drop),
            rates.Max(r => r.Drop),
            rates.Min(r => r.Zen),
            rates.Max(r => r.Zen));
        return true;
    }

    /// <summary>
    /// A world's rates are the rates of its own game servers (the same values the Servers &amp; Rates page edits):
    /// each server multiplies the game's base experience rate, and has its own drop and Zen rate. The game's base
    /// rates aren't touched, so saving one world never changes another world's rates.
    /// </summary>
    private async ValueTask ApplyLiveRatesIfHostedAsync(
        WorldDefinition world,
        bool applyExperience,
        bool applyDrop,
        bool applyZen,
        CancellationToken cancellationToken)
    {
        if ((!applyExperience && !applyDrop && !applyZen) || world.ServerIds.Count == 0)
        {
            return;
        }

        using var context = persistenceProvider.CreateNewContext();
        var definitions = await context.GetAsync<GameServerDefinition>(cancellationToken).ConfigureAwait(false);
        var own = definitions.Where(d => world.ServerIds.Contains(d.ServerID)).ToList();
        if (own.Count == 0)
        {
            return;
        }

        if (applyExperience)
        {
            var experience = double.IsFinite(world.ExperienceMultiplier) ? (float)Math.Max(0.1, world.ExperienceMultiplier) : 1.0f;
            foreach (var definition in own)
            {
                definition.ExperienceRate = experience;
            }

            await AdminChangeExecution.SaveAsync(context, cancellationToken).ConfigureAwait(false);
        }

        if (applyDrop || applyZen)
        {
            var drop = double.IsFinite(world.DropMultiplier) ? (float)Math.Max(0.1, world.DropMultiplier) : 1.0f;
            var zen = double.IsFinite(world.ZenMultiplier) ? (float)Math.Max(0.1, world.ZenMultiplier) : 1.0f;
            var rates = GameServerRateStore.OpenDefault();
            foreach (var definition in own)
            {
                var (curDrop, curZen) = rates.GetRates(definition.ServerID);
                rates.SetRates(definition.ServerID, applyDrop ? drop : curDrop, applyZen ? zen : curZen);
            }
        }
    }
}
