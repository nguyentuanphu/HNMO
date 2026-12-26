// <copyright file="WorldsFileLocationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Operations;

/// <summary>Next to a Shared Host, Season 6.3 keeps its worlds list in its own folder: two programs never write one file.</summary>
[TestFixture]
[NonParallelizable]
public class WorldsFileLocationTests
{
    private string? _before;

    /// <summary>Remembers the variable.</summary>
    [SetUp]
    public void SetUp() => this._before = Environment.GetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar);

    /// <summary>Restores the variable.</summary>
    [TearDown]
    public void TearDown() => Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, this._before);

    /// <summary>Season 6.3 uses <c>save/s6</c> next to a Shared Host and <c>save</c> otherwise (as the Shared Host itself does).</summary>
    /// <param name="split">The variable the launcher sets for the seasons next to a Shared Host.</param>
    /// <param name="folder">The expected folder in <c>save</c>.</param>
    [TestCase(null, "")]
    [TestCase("1", "s6")]
    public void SeasonSixHasItsOwnListNextToASharedHost(string? split, string folder)
    {
        Assume.That(HnmoSeasonInstance.Current, Is.EqualTo(HnmoSeasonInstance.SeasonSix));
        Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, split);

        var expected = Path.Combine(HnmoSaveFolder.Default.Directory, folder, HnmoSaveFolder.WorldsFileName);
        Assert.That(AdminOperationsExtensions.ResolveWorldsFile(), Is.EqualTo(expected));
    }
}
