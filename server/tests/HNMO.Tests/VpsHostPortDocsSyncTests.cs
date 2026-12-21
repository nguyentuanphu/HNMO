// <copyright file="VpsHostPortDocsSyncTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Keeps host public port guidance in <c>README.md</c>, <c>friends/README.md</c>, <c>docs/deploy/vps.md</c>,
/// <c>client/web/tools/hnmo/README.txt</c>, <c>server/docs/ops/vps-deploy-checklist.md</c>, and
/// <c>vps-preflight.{sh,ps1}</c> synchronized with <see cref="HnmoSeasonInstance.AllSeasons"/>,
/// <see cref="HostSettings"/>, and <c>DataInitializationBase.cs</c>, while ensuring loopback/admin ports
/// and stale ports are never listed in user-facing host port guidance.
/// </summary>
[TestFixture]
public class VpsHostPortDocsSyncTests
{
    private static readonly string[] ForbiddenGuidancePorts =
    [
        "8090",
        "8095", "8096", "8097", "8098", "55432",
        "54405", "54406", "55901", "55980",
        "54506", "56001", "56080",
        "54606", "56101", "56180",
        "54706", "56201", "56280",
    ];

    /// <summary>
    /// Verifies that all host port guidance docs and preflight scripts agree with the real realm/endpoint table
    /// (Web 8080 or 443, Desktop S6.3 44406 / 45901-45906 / 45980 +100/+200/+300, optional external Classic Windows
    /// client 44405 +100/+200/+300, fixed RHEL firewalld lines, EN + VI copy, and zero loopback/admin/stale ports).
    /// </summary>
    [Test]
    public void HostPortGuidanceDocsAndPreflightMatchRealEndpointTable()
    {
        var repoRoot = FindRepoRoot();
        var defaults = new HostSettings();
        Assert.That(defaults.WebPort, Is.EqualTo(8080));
        Assert.That(defaults.ConnectServerPort, Is.EqualTo(44406));

        var dataInitText = File.ReadAllText(Path.Combine(repoRoot, "server", "src", "Persistence", "Initialization", "DataInitializationBase.cs"));
        var connectBaseMatch = Regex.Match(dataInitText, @"private async ValueTask CreateConnectServerDefinitionAsync\([\s\S]*?var port = (\d+);");
        var gameBaseMatch = Regex.Match(dataInitText, @"private async ValueTask CreateGameServerDefinitionsAsync\([\s\S]*?var port = (\d+);");
        var chatMatch = Regex.Match(dataInitText, @"private async ValueTask CreateChatServerDefinitionAsync\([\s\S]*?endPoint\.NetworkPort = (\d+);");
        Assert.That(connectBaseMatch.Success, Is.True);
        Assert.That(gameBaseMatch.Success, Is.True);
        Assert.That(chatMatch.Success, Is.True);
        var baseLegacyConnectPort = int.Parse(connectBaseMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var baseGamePort = int.Parse(gameBaseMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var baseChatPort = int.Parse(chatMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(baseLegacyConnectPort, Is.EqualTo(44405));
        Assert.That(baseGamePort, Is.EqualTo(45901));
        Assert.That(baseChatPort, Is.EqualTo(45980));

        var requiredTokens = new List<string> { defaults.WebPort.ToString(System.Globalization.CultureInfo.InvariantCulture), "443" };
        var optionalClassicClientPorts = new List<string>();
        var allPublicGamePorts = new List<int>();
        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            var legacyConnect = baseLegacyConnectPort + season.PortOffset;
            var connect = defaults.ConnectServerPort + season.PortOffset;
            var gameStart = baseGamePort + season.PortOffset;
            var gameEnd = gameStart + 5;
            var chat = baseChatPort + season.PortOffset;
            optionalClassicClientPorts.Add(legacyConnect.ToString(System.Globalization.CultureInfo.InvariantCulture));
            requiredTokens.Add(connect.ToString(System.Globalization.CultureInfo.InvariantCulture));
            requiredTokens.Add($"{gameStart}-{gameEnd}");
            requiredTokens.Add(chat.ToString(System.Globalization.CultureInfo.InvariantCulture));
            allPublicGamePorts.Add(connect);
            allPublicGamePorts.Add(chat);
            for (var p = gameStart; p <= gameEnd; p++)
            {
                allPublicGamePorts.Add(p);
            }
        }

        var expectedOptionalEn = $"Only if you use an external Classic Windows client (1.04.03 / 0.97d): TCP {optionalClassicClientPorts[0]} (+100 S9 {optionalClassicClientPorts[1]} / +200 Arena {optionalClassicClientPorts[2]} / +300 Classic {optionalClassicClientPorts[3]}).";
        var expectedOptionalVi = $"Chỉ mở nếu dùng client Classic Windows bên ngoài (1.04.03 / 0.97d): TCP {optionalClassicClientPorts[0]} (+100 S9 {optionalClassicClientPorts[1]} / +200 Arena {optionalClassicClientPorts[2]} / +300 Classic {optionalClassicClientPorts[3]}).";

        var docPaths = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["README.md"] = Path.Combine(repoRoot, "README.md"),
            ["friends/README.md"] = Path.Combine(repoRoot, "friends", "README.md"),
            ["docs/deploy/vps.md"] = Path.Combine(repoRoot, "docs", "deploy", "vps.md"),
            ["client/web/tools/hnmo/README.txt"] = Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "README.txt"),
            ["server/docs/ops/vps-deploy-checklist.md"] = Path.Combine(repoRoot, "server", "docs", "ops", "vps-deploy-checklist.md"),
        };

        var contents = docPaths.ToDictionary(kvp => kvp.Key, kvp => File.ReadAllText(kvp.Value), StringComparer.Ordinal);
        foreach (var (name, text) in contents)
        {
            foreach (var token in requiredTokens)
            {
                Assert.That(text, Does.Contain(token), $"{name} missing canonical public port token '{token}'");
            }

            foreach (var optPort in optionalClassicClientPorts)
            {
                Assert.That(text, Does.Contain(optPort), $"{name} missing optional external Classic Windows client port '{optPort}'");
            }

            foreach (var offsetToken in new[] { "+100", "+200", "+300" })
            {
                Assert.That(text, Does.Contain(offsetToken), $"{name} missing realm offset '{offsetToken}'");
            }

            var normalized = Regex.Replace(text.Replace("`", string.Empty, StringComparison.Ordinal), @"\s+", " ");
            Assert.That(normalized, Does.Contain(expectedOptionalEn), $"{name} missing optional external Classic Windows client EN line");
            Assert.That(normalized, Does.Contain(expectedOptionalVi), $"{name} missing optional external Classic Windows client VI line");
            Assert.That(Regex.IsMatch(text, @"Tiếng Việt|\[VI\]|Cổng", RegexOptions.IgnoreCase), Is.True, $"{name} missing VI guidance");
        }

        foreach (var name in new[] { "README.md", "friends/README.md", "docs/deploy/vps.md" })
        {
            var text = contents[name];
            foreach (var bad in ForbiddenGuidancePorts)
            {
                Assert.That(Regex.IsMatch(text, $@"\b{Regex.Escape(bad)}\b"), Is.False, $"{name} must not list stale/loopback/admin port '{bad}'");
            }
        }

        var readmeTxt = contents["client/web/tools/hnmo/README.txt"];
        var rhelMatch = Regex.Match(readmeTxt, @"RHEL / Oracle Linux / Fedora:[\s\S]*?restorecon -Rv /opt/hnmo[\s\S]*?\)");
        var vpsSectionMatch = Regex.Match(readmeTxt, @"VPS / public server[\s\S]*?LICENSES");
        Assert.That(rhelMatch.Success, Is.True);
        Assert.That(vpsSectionMatch.Success, Is.True);
        foreach (var bad in ForbiddenGuidancePorts)
        {
            Assert.That(Regex.IsMatch(rhelMatch.Value, $@"\b{Regex.Escape(bad)}\b"), Is.False, $"README.txt RHEL section must not list '{bad}'");
            Assert.That(Regex.IsMatch(vpsSectionMatch.Value, $@"\b{Regex.Escape(bad)}\b"), Is.False, $"README.txt VPS section must not list '{bad}'");
        }

        Assert.That(Regex.IsMatch(rhelMatch.Value, @"\b44405\b"), Is.False, "README.txt RHEL firewalld section must stay focused on canonical required ports");

        const string expectedFirewalld = "sudo firewall-cmd --permanent --add-port=8080/tcp --add-port=44406/tcp --add-port=45901-45906/tcp --add-port=45980/tcp";
        Assert.That(readmeTxt, Does.Contain(expectedFirewalld));
        Assert.That(readmeTxt, Does.Contain("sudo firewall-cmd --reload"));
        Assert.That(contents["docs/deploy/vps.md"], Does.Contain(expectedFirewalld));
        Assert.That(contents["docs/deploy/vps.md"], Does.Contain("sudo firewall-cmd --reload"));

        var checklistGuidance = Regex.Replace(contents["server/docs/ops/vps-deploy-checklist.md"], @"`{1,3}[^`]*(?:pg_dump|psql)[^`]*`{1,3}", string.Empty);
        foreach (var bad in ForbiddenGuidancePorts)
        {
            Assert.That(Regex.IsMatch(checklistGuidance, $@"\b{Regex.Escape(bad)}\b"), Is.False, $"vps-deploy-checklist.md guidance must not list '{bad}'");
        }

        var preflightSh = File.ReadAllText(Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "vps-preflight.sh"));
        var preflightPs1 = File.ReadAllText(Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "vps-preflight.ps1"));
        foreach (var port in allPublicGamePorts)
        {
            var token = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.That(preflightSh, Does.Contain(token));
            Assert.That(preflightPs1, Does.Contain(token));
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "README.md"))
                && Directory.Exists(Path.Combine(dir.FullName, "docs", "deploy"))
                && Directory.Exists(Path.Combine(dir.FullName, "server", "src")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root from TestDirectory.");
    }
}
