// <copyright file="ObfuscatedJsonRoundTripTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Packaging;

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Xml.Linq;

/// <summary>
/// The release build renames private types. A private type which is written or read as JSON then fails, but only in the
/// package. These tests run such code from the assemblies after obfuscating them with the real release templates, and also
/// from the normal assemblies, as a control. The code runs in another process, see <see cref="RunProbe"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ObfuscatedJsonRoundTripTest
{
    private string _workDirectory = null!;
    private string _repositoryRoot = null!;

    /// <summary>
    /// Creates the work directory.
    /// </summary>
    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        this._repositoryRoot = FindRepositoryRoot();
        this._workDirectory = Path.Combine(Path.GetTempPath(), "hnmo-obfuscated-json-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._workDirectory);
    }

    /// <summary>
    /// Removes the work directory.
    /// </summary>
    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        Directory.Delete(this._workDirectory, recursive: true);
    }

    /// <summary>
    /// Tests that the Discord webhook message has all its fields, and that the wait time of Discord's rate limit is read.
    /// </summary>
    /// <param name="obfuscated">If set to <c>true</c>, the obfuscated assembly is tested.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void DiscordWebhookMessageIsSent(bool obfuscated)
    {
        var assemblyPath = this.GetAssemblyPath("HNMO.Discord.dll", AppContext.BaseDirectory, "obfuscar.xml.in", obfuscated, isDesktop: false);
        var timestamp = new DateTime(2026, 12, 22, 3, 0, 0, DateTimeKind.Utc);
        var bodies = JsonSerializer.Deserialize<List<string>>(RunProbe("json-discord", assemblyPath, AppContext.BaseDirectory))!;

        Assert.That(bodies, Has.Count.EqualTo(2), "The message must be posted, and posted again after the rate limit.");
        Assert.That(bodies[1], Is.EqualTo(bodies[0]));
        using var message = JsonDocument.Parse(bodies[0]);
        var sentEmbed = message.RootElement.GetProperty("embeds")[0];
        Assert.Multiple(() =>
        {
            Assert.That(sentEmbed.GetProperty("title").GetString(), Is.EqualTo("Title"));
            Assert.That(sentEmbed.GetProperty("description").GetString(), Is.EqualTo("Text"));
            Assert.That(sentEmbed.GetProperty("color").GetInt32(), Is.EqualTo(0x123456));
            Assert.That(sentEmbed.GetProperty("timestamp").GetDateTime().ToUniversalTime(), Is.EqualTo(timestamp));
            Assert.That(sentEmbed.GetProperty("footer").GetProperty("text").GetString(), Is.EqualTo("Footer"));
            Assert.That(message.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength(), Is.Zero);
        });
    }

    /// <summary>
    /// Tests that an interrupted download of the game client's update continues where it stopped, the next time it is started.
    /// </summary>
    /// <param name="obfuscated">If set to <c>true</c>, the obfuscated assembly is tested.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void InterruptedClientUpdateContinues(bool obfuscated)
    {
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Name;
        var launcherDirectory = Path.Combine(this._repositoryRoot, "server", "src", "ClientLauncher", "bin", configuration);
        Assert.That(Path.Combine(launcherDirectory, "HNMO.dll"), Does.Exist, "Build server/src/HNMO.sln first.");

        var assemblyPath = this.GetAssemblyPath("HNMO.dll", launcherDirectory, "obfuscar-client.xml.in", obfuscated, isDesktop: true);

        using var result = JsonDocument.Parse(RunProbe("json-client-update", assemblyPath, launcherDirectory, Path.Combine(this._workDirectory, "download-" + obfuscated)));
        Assert.Multiple(() =>
        {
            Assert.That(result.RootElement.GetProperty("firstError").GetString(), Is.EqualTo("HttpRequestException"));
            Assert.That(result.RootElement.GetProperty("requests").EnumerateArray().Select(request => request.GetString()), Is.EqualTo(new[] { "bytes=100000- \"world-v1\"" }), "Only the missing part must be requested.");
            Assert.That(result.RootElement.GetProperty("isComplete").GetBoolean(), Is.True);
        });
    }

    /// <summary>
    /// Tests that every type which a module of the server writes or reads as JSON keeps its names in the package. A new type
    /// needs a name which the release template keeps, or <c>JsonPropertyName</c> on every property and no constructor arguments.
    /// </summary>
    [Test]
    public void EveryJsonTypeOfTheServerKeepsItsNames()
    {
        using var types = new PackagedJsonTypes(Path.Combine(this._repositoryRoot, "client", "web", "tools", "hnmo", "obfuscar.xml.in"), AppContext.BaseDirectory);
        var renamed = types.FindRenamedTypes();
        Assert.Multiple(() =>
        {
            Assert.That(types.MissingModules, Is.Empty);
            Assert.That(types.CheckedTypes, Is.GreaterThan(300), "The search must find the types.");
            Assert.That(renamed, Is.Empty);
        });
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "client", "web", "tools", "hnmo", "run-obfuscar.mjs")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }

    /// <summary>
    /// Runs a command of the probe program. The tested assemblies are never loaded in this process: the plug-in manager
    /// searches all loaded assemblies, so a second copy of one breaks the tests which run later.
    /// </summary>
    private static string RunProbe(params string[] arguments)
    {
        var baseDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var probe = Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "HNMO.FolderProbe", "bin", Path.GetFileName(baseDirectory), "HNMO.FolderProbe.dll"));
        Assert.That(probe, Does.Exist, "The probe program is not built.");

        var startInfo = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        startInfo.ArgumentList.Add(probe);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["HNMO_DEVELOPER_HUB"] = "off";
        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"The probe {arguments[0]} took too long.");
        }

        Assert.That(process.ExitCode, Is.Zero, $"The probe {arguments[0]} failed:\n{error.Result}");
        return output.Result;
    }

    private string GetAssemblyPath(string fileName, string sourceDirectory, string templateName, bool obfuscated, bool isDesktop)
    {
        var assemblyPath = Path.Combine(sourceDirectory, fileName);
        return obfuscated ? this.Obfuscate(assemblyPath, templateName, isDesktop) : assemblyPath;
    }

    /// <summary>
    /// Obfuscates one assembly with its module settings of the release template.
    /// </summary>
    private string Obfuscate(string assemblyPath, string templateName, bool isDesktop)
    {
        var fileName = Path.GetFileName(assemblyPath);
        var inputDirectory = Path.Combine(this._workDirectory, "obfuscated-" + Path.GetFileNameWithoutExtension(fileName));
        Directory.CreateDirectory(inputDirectory);
        var result = Path.Combine(inputDirectory, fileName);
        File.Copy(assemblyPath, result);

        // The other modules are left out, because obfuscating all of them takes minutes.
        var toolsDirectory = Path.Combine(this._repositoryRoot, "client", "web", "tools", "hnmo");
        var template = XDocument.Load(Path.Combine(toolsDirectory, templateName));
        template.Descendants("Module").Where(module => !module.Attribute("file")!.Value.EndsWith("/" + fileName, StringComparison.Ordinal)).Remove();
        Assert.That(template.Descendants("Module").Count(), Is.EqualTo(1), $"{templateName} has to contain {fileName}.");
        var templatePath = Path.Combine(this._workDirectory, templateName);
        template.Save(templatePath);

        var startInfo = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in new[] { Path.Combine(toolsDirectory, "run-obfuscar.mjs"), "--config", templatePath, "--in-dir", inputDirectory, "--net-major", "10", "--extra-search", Path.GetDirectoryName(assemblyPath)! })
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (isDesktop)
        {
            startInfo.ArgumentList.Add("--desktop");
        }

        // The script installs the obfuscator, if it's missing. Both tests share it.
        startInfo.Environment.TryAdd("HNMO_OBFUSCAR_TOOL_DIR", Path.Combine(this._workDirectory, "tool"));

        using var process = StartNode(startInfo);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"Obfuscating {fileName} took too long.");
        }

        Assert.That(process.ExitCode, Is.Zero, $"Obfuscating {fileName} failed:\n{output.Result}\n{error.Result}");
        Assert.That(File.ReadAllBytes(result), Is.Not.EqualTo(File.ReadAllBytes(assemblyPath)), $"{fileName} wasn't obfuscated.");
        return result;
    }

    private static Process StartNode(ProcessStartInfo startInfo)
    {
        try
        {
            return Process.Start(startInfo)!;
        }
        catch (System.ComponentModel.Win32Exception) when (Environment.GetEnvironmentVariable("CI") is null)
        {
            Assert.Ignore("Node.js is required to run the obfuscator.");
            throw;
        }
    }
}
