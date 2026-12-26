// <copyright file="DuelSpectatorsUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.Persistence.Initialization.Updates;

/// <summary>Tests that a duel can be watched, with new and with updated data.</summary>
[TestFixture]
internal class DuelSpectatorsUpdateTest
{
    /// <summary>New data lets ten players watch; the update gives it to old data and keeps the number of a host.</summary>
    /// <param name="isClassic">If set to <c>true</c>, the Classic data is checked.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ADuelCanBeWatchedAsync(bool isClassic)
    {
        var (context, configuration) = isClassic
            ? await TestGameConfiguration.CreateClassicAsync().ConfigureAwait(false)
            : await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var duel = configuration.DuelConfiguration!;
        Assert.That(duel.MaximumSpectatorsPerDuelRoom, Is.EqualTo(10));

        UpdatePlugInBase update = isClassic ? new DuelSpectatorsUpdatePlugIn097d() : new DuelSpectatorsUpdatePlugInSeason6();
        duel.MaximumSpectatorsPerDuelRoom = 0;
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        Assert.That(duel.MaximumSpectatorsPerDuelRoom, Is.EqualTo(10));

        duel.MaximumSpectatorsPerDuelRoom = 25;
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        Assert.That(duel.MaximumSpectatorsPerDuelRoom, Is.EqualTo(25));
    }
}
