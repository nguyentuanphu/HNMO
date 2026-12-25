// <copyright file="SharedStateOfAllRealmsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Tests that the folder-wide settings which any season's panel saves into <c>save/hnmo-state.json</c>, and the state
/// which the Season 6.3 program writes there all the time, don't overwrite each other.
/// </summary>
[TestFixture]
public class SharedStateOfAllRealmsTests
{
    private string _directory = null!;

    /// <summary>Creates a fresh save folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._directory = Path.Combine(Path.GetTempPath(), $"hnmo-shared-realms-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._directory);
    }

    /// <summary>Removes the save folder.</summary>
    [TearDown]
    public void TearDown()
    {
        HostProfile.StateFilePathForTests = null;
        Directory.Delete(this._directory, true);
    }

    /// <summary>This program's panel saves while a real Season 6.3 program writes its own state into the same file.</summary>
    /// <param name="place">The place which saves.</param>
    /// <returns>The task.</returns>
    [TestCase("feature gate")]
    [TestCase("server settings")]
    [TestCase("phone reach")]
    public async Task PanelAndSeasonSixKeepEachOthersState(string place)
    {
        var file = Path.Combine(this._directory, HnmoStateStore.StateFileName);
        var store = HnmoStateStore.OpenShared(file)!;
        store.WriteSection("guilds", 0, JsonSerializerOptions.Default);
        store.WriteSection("obsolete", 1, JsonSerializerOptions.Default);
        store.WriteSection("kept", 7, JsonSerializerOptions.Default);

        var section = place == "phone reach" ? "hostPhoneReach" : HubFeatureGate.HostPauseSection;
        var go = Path.Combine(this._directory, "go");
        var stop = Path.Combine(this._directory, "stop");
        using var seasonSix = StartSeasonSix("state-run", file, "guilds", section, go, stop);
        var output = seasonSix.StandardOutput.ReadToEndAsync();
        Assert.That(SpinWait.SpinUntil(() => Directory.GetFiles(this._directory, "go.ready.*").Length == 1, TimeSpan.FromMinutes(1)), Is.True, "Season 6.3 didn't start.");
        await File.WriteAllTextAsync(go, string.Empty).ConfigureAwait(false);

        var gate = new HubFeatureGate(_ => FeatureGateWebSwitchesTests.AllowAllFree(), () => file, subscribeToDeveloperHub: false);
        const int saves = 15;
        for (var i = 1; i <= saves; i++)
        {
            string[] paused = i % 2 == 0 ? [] : ["studio-content:npcs"];
            switch (place)
            {
                case "feature gate":
                    gate.SetHostPausedFeatures(paused, file, realm: null);
                    gate.SetHostPausedFeatures(paused, file, HnmoSeasonInstance.Current);
                    break;
                case "server settings":
                    HubFeaturePolicyAdapter.SaveHostPauses(file, paused);
                    HubFeaturePolicyAdapter.SaveHostPausesForRealm(file, HnmoSeasonInstance.Current, paused);
                    break;
                default:
                    this.SavePhoneReach(file, $"https://play{i}.example.com/");
                    break;
            }

            // Season 6.3 saves again between any two saves of this panel.
            var before = HnmoStateStore.TryReadSections(file)!["guilds"].GetInt32();
            Assert.That(SpinWait.SpinUntil(() => HnmoStateStore.TryReadSections(file)!["guilds"].GetInt32() > before, TimeSpan.FromSeconds(30)), Is.True, "Season 6.3 stopped saving.");
        }

        await File.WriteAllTextAsync(stop, string.Empty).ConfigureAwait(false);
        var lines = (await output.WaitAsync(TimeSpan.FromMinutes(2)).ConfigureAwait(false)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        await seasonSix.WaitForExitAsync().ConfigureAwait(false);
        Assert.That(seasonSix.ExitCode, Is.Zero);

        var sections = HnmoStateStore.TryReadSections(file)!;
        Assert.Multiple(() =>
        {
            Assert.That(sections.Keys, Is.EquivalentTo(new[] { "guilds", "kept", section }), "A section which Season 6.3 removed must stay removed.");
            Assert.That(sections["guilds"].GetInt32(), Is.EqualTo(int.Parse(lines[0])).And.GreaterThanOrEqualTo(saves), "Season 6.3's last state must be in the file.");
            Assert.That(sections["kept"].GetInt32(), Is.EqualTo(7));
            Assert.That(sections[section].GetRawText(), Does.Contain(place == "phone reach" ? $"play{saves}.example.com" : "studio-content:npcs"));
            Assert.That(lines[1], Is.EqualTo(sections[section].GetRawText()), "The running Season 6.3 program must see what this panel saved.");
        });

        if (place != "phone reach")
        {
            var pauses = sections[section].Deserialize<HostFeaturePauseSettings>()!;
            Assert.That(pauses.PauseFeatures, Is.EqualTo(new[] { "studio-content:npcs" }));
            Assert.That(pauses.PauseFeaturesByRealm!.Keys, Is.EqualTo(new[] { HnmoSeasonInstance.Current }));
        }
    }

    /// <summary>Runs <see cref="PanelAndSeasonSixKeepEachOthersState"/> in a program which plays another season.</summary>
    /// <param name="season">The season of the panel.</param>
    /// <returns>The task.</returns>
    [TestCase(HnmoSeasonInstance.SeasonNine)]
    [TestCase(HnmoSeasonInstance.Classic)]
    [TestCase(HnmoSeasonInstance.Arena)]
    public async Task PanelOfAnotherSeason(string season)
    {
        var startInfo = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        startInfo.ArgumentList.Add("vstest");
        startInfo.ArgumentList.Add(typeof(SharedStateOfAllRealmsTests).Assembly.Location);
        startInfo.ArgumentList.Add($"--TestCaseFilter:FullyQualifiedName~{nameof(SharedStateOfAllRealmsTests)}.{nameof(this.PanelAndSeasonSixKeepEachOthersState)}");
        startInfo.Environment[HnmoSeasonInstance.EnvironmentVariableName] = season;
        startInfo.Environment["HNMO_DEVELOPER_HUB"] = "off";
        startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(5)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("The panel's program took too long.");
        }

        var text = await output.ConfigureAwait(false) + await error.ConfigureAwait(false);
        Assert.That(process.ExitCode, Is.Zero, text);
        Assert.That(text, Does.Match(@"Passed:\s+3\b"), text);
    }

    private static Process StartSeasonSix(params string[] arguments)
    {
        var baseDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var probe = Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "HNMO.FolderProbe", "bin", Path.GetFileName(baseDirectory), "HNMO.FolderProbe.dll"));
        Assert.That(probe, Does.Exist, "The probe program is not built.");
        var startInfo = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, UseShellExecute = false };
        startInfo.ArgumentList.Add(probe);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment[HnmoSeasonInstance.EnvironmentVariableName] = HnmoSeasonInstance.SeasonSix;
        startInfo.Environment["HNMO_DEVELOPER_HUB"] = "off";
        return Process.Start(startInfo)!;
    }

    /// <summary>Saves with the button of the real page.</summary>
    private void SavePhoneReach(string file, string url)
    {
        HostProfile.StateFilePathForTests = () => file;
        using var context = FeatureGateWebSwitchesTests.CreateHostProfileContext(new HubFeatureGate(_ => FeatureGateWebSwitchesTests.AllowAllFree(), () => file, subscribeToDeveloperHub: false));
        var page = context.Render<HostProfile>();
        page.WaitForState(() => page.FindAll("#profile-phone-reach").Count == 1, TimeSpan.FromSeconds(10));
        page.Find("#profile-tunnel-url").Input(url);
        page.Find("#profile-phone-save").Click();
        Assert.That(page.FindAll("#profile-phone-error"), Is.Empty);
    }
}
