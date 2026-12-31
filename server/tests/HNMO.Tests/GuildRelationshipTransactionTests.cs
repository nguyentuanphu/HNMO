// <copyright file="GuildRelationshipTransactionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// N29: Verifies guild alliance and hostility changes are saved in one transaction and roll back memory on failure.
/// </summary>
[TestFixture]
public class GuildRelationshipTransactionTests
{
    private static async Task<(GuildServer Server, TxControl Control, uint GuildAId, uint GuildBId)> CreateTwoGuildsAsync()
    {
        var inner = new InMemoryPersistenceContextProvider();
        var control = new TxControl();
        var provider = ContextProviderProxy.Wrap(inner, control);
        var publisher = new Mock<IGuildChangePublisher>();
        var server = new GuildServer(publisher.Object, provider, NullLogger<GuildServer>.Instance);

        using var ctx = inner.CreateNewContext();
        var m1 = ctx.CreateNew<BasicModel.Character>();
        m1.Name = "AlphaGM";
        var m2 = ctx.CreateNew<BasicModel.Character>();
        m2.Name = "BetaGM";

        await server.CreateGuildAsync("Alpha", m1.Name, m1.Id, new byte[16], 0).ConfigureAwait(false);
        await server.CreateGuildAsync("Beta", m2.Name, m2.Id, new byte[16], 0).ConfigureAwait(false);

        var idA = await server.GetGuildIdByNameAsync("Alpha").ConfigureAwait(false);
        var idB = await server.GetGuildIdByNameAsync("Beta").ConfigureAwait(false);
        return (server, control, idA, idB);
    }

    /// <summary>CreateAllianceAsync saves in one transaction and restores both guilds in memory when save fails.</summary>
    [Test]
    public async Task CreateAlliance_WhenSaveFails_SavesOnceAndRestoresMemoryAsync()
    {
        var (server, provider, idA, idB) = await CreateTwoGuildsAsync().ConfigureAwait(false);

        provider.ResetTxStats();
        provider.FailNextSave = true;
        var failedResult = await server.CreateAllianceAsync(idA, idB).ConfigureAwait(false);
        Assert.That(failedResult, Is.EqualTo(AllianceCreationResult.Error));
        Assert.That(provider.TxSaveCalls, Is.EqualTo(1));

        var relAfterFail = await server.GetGuildRelationshipAsync(idA, idB).ConfigureAwait(false);
        Assert.That(relAfterFail, Is.EqualTo(GuildRelationship.None));

        // Verify Alpha was not left as self-referencing alliance master in memory either.
        provider.FailNextSave = false;
        provider.ResetTxStats();
        var okResult = await server.CreateAllianceAsync(idA, idB).ConfigureAwait(false);
        Assert.That(okResult, Is.EqualTo(AllianceCreationResult.Success));
        Assert.That(provider.TxSaveCalls, Is.EqualTo(1));
        Assert.That(await server.GetGuildRelationshipAsync(idA, idB).ConfigureAwait(false), Is.EqualTo(GuildRelationship.Union));
    }

    /// <summary>RemoveAllianceAsync and DisbandAllianceAsync restore alliance state in memory when save fails.</summary>
    [Test]
    public async Task RemoveAndDisbandAlliance_WhenSaveFails_RestoresMemoryAsync()
    {
        var (server, provider, idA, idB) = await CreateTwoGuildsAsync().ConfigureAwait(false);
        Assert.That(await server.CreateAllianceAsync(idA, idB).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));

        provider.ResetTxStats();
        provider.FailNextSave = true;
        Assert.That(await server.RemoveAllianceAsync(idB).ConfigureAwait(false), Is.False);
        Assert.That(provider.TxSaveCalls, Is.EqualTo(1));
        Assert.That(await server.GetGuildRelationshipAsync(idA, idB).ConfigureAwait(false), Is.EqualTo(GuildRelationship.Union));

        provider.ResetTxStats();
        Assert.That(await server.DisbandAllianceAsync(idA).ConfigureAwait(false), Is.False);
        Assert.That(provider.TxSaveCalls, Is.EqualTo(1));
        Assert.That(await server.GetGuildRelationshipAsync(idA, idB).ConfigureAwait(false), Is.EqualTo(GuildRelationship.Union));
    }

    /// <summary>SetHostilityAsync saves both guilds in one transaction and restores memory when save fails.</summary>
    [Test]
    public async Task SetHostility_WhenSaveFails_SavesOnceAndRestoresMemoryAsync()
    {
        var (server, provider, idA, idB) = await CreateTwoGuildsAsync().ConfigureAwait(false);

        provider.ResetTxStats();
        provider.FailNextSave = true;
        Assert.That(await server.SetHostilityAsync(idA, idB, create: true).ConfigureAwait(false), Is.False);
        Assert.That(provider.TxSaveCalls, Is.EqualTo(1));
        Assert.That(await server.GetGuildRelationshipAsync(idA, idB).ConfigureAwait(false), Is.EqualTo(GuildRelationship.None));

        provider.FailNextSave = false;
        provider.ResetTxStats();
        Assert.That(await server.SetHostilityAsync(idA, idB, create: true).ConfigureAwait(false), Is.True);
        Assert.That(provider.TxSaveCalls, Is.EqualTo(1));
        Assert.That(await server.GetGuildRelationshipAsync(idA, idB).ConfigureAwait(false), Is.EqualTo(GuildRelationship.Rival));

        provider.FailNextSave = true;
        provider.ResetTxStats();
        Assert.That(await server.SetHostilityAsync(idA, idB, create: false).ConfigureAwait(false), Is.False);
        Assert.That(provider.TxSaveCalls, Is.EqualTo(1));
        Assert.That(await server.GetGuildRelationshipAsync(idA, idB).ConfigureAwait(false), Is.EqualTo(GuildRelationship.Rival));
    }

    /// <summary>DisbandAllianceAsync clears AllianceGuild on offline/unloaded guilds persisted in the database.</summary>
    [Test]
    public async Task DisbandAlliance_IncludesOfflineUnloadedAllianceGuildsAsync()
    {
        var inner = new InMemoryPersistenceContextProvider();
        var control = new TxControl();
        var provider = ContextProviderProxy.Wrap(inner, control);
        var publisher = new Mock<IGuildChangePublisher>();

        var server = new GuildServer(publisher.Object, provider, NullLogger<GuildServer>.Instance);
        var masterCharId = Guid.NewGuid();
        await server.CreateGuildAsync("MasterG", "MasterGM", masterCharId, new byte[16], 0).ConfigureAwait(false);
        var masterShortId = await server.GetGuildIdByNameAsync("MasterG").ConfigureAwait(false);
        Assert.That(masterShortId, Is.Not.EqualTo(0u));

        Guid masterGuid;
        Guid offlineGuid;
        using (var setupCtx = inner.CreateNewGuildContext())
        {
            var master = (await setupCtx.GetAsync<HNMO.DataModel.Entities.Guild>().ConfigureAwait(false)).First(g => g.Name == "MasterG");
            master.AllianceGuild = master;

            var offline = setupCtx.CreateNew<BasicModel.Guild>();
            offline.Name = "OfflineG";
            offline.AllianceGuild = master;
            await setupCtx.SaveChangesAsync().ConfigureAwait(false);
            masterGuid = master.Id;
            offlineGuid = offline.Id;
        }

        Assert.That(await server.DisbandAllianceAsync(masterShortId).ConfigureAwait(false), Is.True);

        using var verifyCtx = inner.CreateNewGuildContext();
        var masterAfter = await verifyCtx.GetByIdAsync<HNMO.DataModel.Entities.Guild>(masterGuid).ConfigureAwait(false);
        var offlineAfter = await verifyCtx.GetByIdAsync<HNMO.DataModel.Entities.Guild>(offlineGuid).ConfigureAwait(false);
        Assert.That(masterAfter?.AllianceGuild, Is.Null);
        Assert.That(offlineAfter?.AllianceGuild, Is.Null);
    }

    /// <summary>After CreateAllianceAsync saves via txContext, inviting a member on the guild's own DatabaseContext succeeds.</summary>
    [Test]
    public async Task CreateAlliance_ThenInviteMember_SavesGuildOwnContextWithoutConflictAsync()
    {
        var (server, _, idA, idB) = await CreateTwoGuildsAsync().ConfigureAwait(false);
        Assert.That(await server.CreateAllianceAsync(idA, idB).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));

        var recruitId = Guid.NewGuid();
        await server.CreateGuildMemberAsync(idB, recruitId, "Recruit1", GuildPosition.NormalMember, 0).ConfigureAwait(false);
        var members = await server.GetGuildListAsync(idB).ConfigureAwait(false);
        Assert.That(members.Any(m => m.PlayerName == "Recruit1"), Is.True);
        Assert.That(await server.GetGuildRelationshipAsync(idA, idB).ConfigureAwait(false), Is.EqualTo(GuildRelationship.Union));
    }

    private sealed class TxControl
    {
        public bool FailNextSave { get; set; }

        public int TxSaveCalls { get; set; }

        public void ResetTxStats() => this.TxSaveCalls = 0;
    }

    private class ContextProviderProxy : DispatchProxy
    {
        private IPersistenceContextProvider _inner = null!;
        private TxControl _control = null!;

        public static IPersistenceContextProvider Wrap(IPersistenceContextProvider inner, TxControl control)
        {
            var proxy = Create<IPersistenceContextProvider, ContextProviderProxy>();
            var impl = (ContextProviderProxy)(object)proxy;
            impl._inner = inner;
            impl._control = control;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(this._inner, args);
            if (targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewGuildContext) && result is IGuildServerContext guildCtx)
            {
                return GuildContextProxy.Wrap(guildCtx, () =>
                {
                    this._control.TxSaveCalls++;
                    if (this._control.FailNextSave)
                    {
                        throw new InvalidOperationException("Simulated transaction save failure.");
                    }
                });
            }

            return result;
        }
    }

    private class GuildContextProxy : DispatchProxy
    {
        private IGuildServerContext _inner = null!;
        private Action _beforeSave = null!;

        public static IGuildServerContext Wrap(IGuildServerContext inner, Action beforeSave)
        {
            var proxy = Create<IGuildServerContext, GuildContextProxy>();
            var impl = (GuildContextProxy)(object)proxy;
            impl._inner = inner;
            impl._beforeSave = beforeSave;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IGuildServerContext.SaveChangesAsync))
            {
                this._beforeSave();
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }
}
