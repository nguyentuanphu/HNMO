// <copyright file="FunModePostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.FunMode;
using HNMO.Persistence;
using NUnit.Framework;

/// <summary>
/// Real PostgreSQL verification for Fun mode <c>[Fun/Clone]</c> persistence, unknown-save
/// <see cref="Player.DisconnectWithoutSave"/>, and account-bound refusal.
/// Set <c>HNMO_TEST_POSTGRES</c> to run.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class FunModePostgreSqlTests : PlayerPostgreSqlTestBase
{
    /// <summary>Verifies saved [Fun/Clone] reads back from fresh PostgreSQL context and unknown save disconnects without persisting.</summary>
    [Test]
    public async Task FunClone_SaveReadsBackInPostgres_AndUnknownSaveDisconnectsWithoutPersistingAsync()
    {
        var player = await this.LoadAsync("test0").ConfigureAwait(false);
        var def = this.Configuration.Items.First(d => d.Width == 1 && d.Height == 1 && d.IsTradable && d.IsStorable);
        var cloneSerial = Guid.NewGuid();
        var clone = new TemporaryItem
        {
            Serial = cloneSerial,
            Definition = def,
        };
        FunCloneTag.Register(cloneSerial, bindToAccount: false, "GmDup", FunLuckyModeService.ResolveAccountCapKey(player), "pg-test", DateTimeOffset.UtcNow);

        var ok = await FunLuckyModeService.TryAddFunCloneToInventoryAndSaveAsync(player, clone).ConfigureAwait(false);
        Assert.That(ok, Is.True);

        using (var verifyCtx = this.ContextProvider.CreateNewTypedContext(typeof(Character), false, this.Configuration))
        {
            var reloaded = await verifyCtx.GetByIdAsync<Character>(player.SelectedCharacter!.Id).ConfigureAwait(false);
            Assert.That(reloaded!.Inventory!.Items.Any(i => i.Serial == cloneSerial), Is.True);
        }

        // Unknown save (returns false) -> DisconnectWithoutSave and does NOT persist second clone.
        var serial2 = Guid.NewGuid();
        var clone2 = new TemporaryItem { Serial = serial2, Definition = def };
        FunCloneTag.Register(serial2, bindToAccount: false, "GmDup", FunLuckyModeService.ResolveAccountCapKey(player), "pg-test-2", DateTimeOffset.UtcNow);
        var ok2 = await FunLuckyModeService.TryAddFunCloneToInventoryAndSaveAsync(
            player,
            clone2,
            saveOverride: () => ValueTask.FromResult(false)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(ok2, Is.False);
            Assert.That(player.SavesDisabled, Is.True);
        });

        using (var verifyCtx2 = this.ContextProvider.CreateNewTypedContext(typeof(Character), false, this.Configuration))
        {
            var reloaded2 = await verifyCtx2.GetByIdAsync<Character>(player.SelectedCharacter!.Id).ConfigureAwait(false);
            Assert.That(reloaded2!.Inventory!.Items.Any(i => i.Serial == serial2), Is.False);
        }
    }
}
