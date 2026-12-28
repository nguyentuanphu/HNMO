// <copyright file="BotIncludeBotsInLoadUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests for <see cref="BotIncludeBotsInLoadUpdatePlugIn"/> and <see cref="BotIncludeBotsInLoadUpdatePlugInClassic"/>.
/// </summary>
[TestFixture]
internal class BotIncludeBotsInLoadUpdateTest
{
    /// <summary>
    /// Verifies that <c>IncludeBotsInLoadIndicators = true</c> becomes <c>false</c> while all other saved
    /// <see cref="BotConfiguration"/> values stay unchanged, and a second run after the host turns it back on
    /// leaves it <c>true</c>.
    /// </summary>
    /// <param name="classic">Whether to test the Classic 0.97d plugin instead of Season 6/9/Arena.</param>
    /// <returns>The test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TrueBecomesFalseOnce_OtherValuesUnchanged_SecondRunKeepsHostChoiceAsync(bool classic)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var context = persistence.CreateNewContext();
        var gameConfig = context.CreateNew<GameConfiguration>();
        var savedConfig = new BotConfiguration
        {
            IncludeBotsInLoadIndicators = true,
            Enabled = true,
            NumberOfAccounts = 42,
            MaxWearItemLevel = 13,
            AllowAncientGear = true,
        };
        var plugIn = context.CreateNew<PlugInConfiguration>();
        plugIn.TypeId = typeof(BotFeaturePlugIn).GUID;
        plugIn.IsActive = true;
        plugIn.CustomConfiguration = JsonSerializer.Serialize(savedConfig);
        gameConfig.PlugInConfigurations.Add(plugIn);

        UpdatePlugInBase update = classic ? new BotIncludeBotsInLoadUpdatePlugInClassic() : new BotIncludeBotsInLoadUpdatePlugIn();
        Assert.Multiple(() =>
        {
            Assert.That(update.IsMandatory, Is.True);
            Assert.That(update.RunsOnNewDatabase, Is.False);
        });

        await update.ApplyUpdateAsync(context, gameConfig).ConfigureAwait(false);
        var updated = JsonSerializer.Deserialize<BotConfiguration>(plugIn.CustomConfiguration)!;
        Assert.Multiple(() =>
        {
            Assert.That(updated.IncludeBotsInLoadIndicators, Is.False);
            Assert.That(updated.Enabled, Is.True);
            Assert.That(updated.NumberOfAccounts, Is.EqualTo(42));
            Assert.That(updated.MaxWearItemLevel, Is.EqualTo(13));
            Assert.That(updated.AllowAncientGear, Is.True);
        });

        // Host switches it back on afterwards; a second run must change nothing.
        updated.IncludeBotsInLoadIndicators = true;
        plugIn.CustomConfiguration = JsonSerializer.Serialize(updated);
        await update.ApplyUpdateAsync(context, gameConfig).ConfigureAwait(false);

        var afterSecondRun = JsonSerializer.Deserialize<BotConfiguration>(plugIn.CustomConfiguration)!;
        Assert.That(afterSecondRun.IncludeBotsInLoadIndicators, Is.True);
    }

    /// <summary>
    /// Verifies that missing bot settings or a missing <c>IncludeBotsInLoadIndicators</c> property writes nothing.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task MissingSettingsOrMissingProperty_WritesNothingAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var context = persistence.CreateNewContext();
        var gameConfig = context.CreateNew<GameConfiguration>();

        var update = new BotIncludeBotsInLoadUpdatePlugIn();
        await update.ApplyUpdateAsync(context, gameConfig).ConfigureAwait(false);
        Assert.That(gameConfig.PlugInConfigurations, Is.Empty);

        var plugIn = context.CreateNew<PlugInConfiguration>();
        plugIn.TypeId = typeof(BotFeaturePlugIn).GUID;
        plugIn.IsActive = true;
        const string originalJson = """{"Enabled":true,"BotCount":15}""";
        plugIn.CustomConfiguration = originalJson;
        gameConfig.PlugInConfigurations.Add(plugIn);

        await update.ApplyUpdateAsync(context, gameConfig).ConfigureAwait(false);
        Assert.That(plugIn.CustomConfiguration, Is.EqualTo(originalJson));
    }

    /// <summary>
    /// Verifies that <see cref="BotIncludeBotsInLoadUpdatePlugIn"/> does not run on a new database.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public void NewDatabase_DoesNotRunUpdate()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new BotIncludeBotsInLoadUpdatePlugIn().RunsOnNewDatabase, Is.False);
            Assert.That(new BotIncludeBotsInLoadUpdatePlugInClassic().RunsOnNewDatabase, Is.False);
            Assert.That(new BotConfiguration().IncludeBotsInLoadIndicators, Is.False);
        });
    }
}
