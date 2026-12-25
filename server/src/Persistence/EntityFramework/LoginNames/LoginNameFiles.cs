// <copyright file="LoginNameFiles.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.LoginNames;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Interfaces;
using HNMO.Persistence.LoginNames;

/// <summary>The files of the save folder with login names in them.</summary>
/// <param name="saveDirectory">The save folder.</param>
/// <param name="settingsFile">The host settings.</param>
internal sealed class LoginNameFiles(string saveDirectory, string settingsFile)
{
    private const string StateFileName = "hnmo-state.json";

    private static readonly LoginNameState Settings = new("host settings", new LoginNamePlace("HostGameAccounts[]"), new LoginNamePlace("GiftDelegates[].GameAccounts[]"), new LoginNamePlace("TestAccountReviewAccounts[]"));

    private static readonly LoginNameState Worlds = new("worlds", new LoginNamePlace("Transfers[].AccountLogin"));

    private static readonly LoginNameState TestAccounts = new("test accounts", new LoginNamePlace("[]"));

    private static readonly LoginNameState ImportBackup = new("import backup", new LoginNamePlace("CreatedAccountLogins[]"));

    /// <summary>Goes through every file and calls the function for every state in it.</summary>
    /// <param name="visit">Gets the JSON of a state, and tells whether it changed it.</param>
    /// <param name="write">Whether changed files are written.</param>
    /// <param name="beforeWrite">Called before a file is written.</param>
    /// <returns>The names of the changed files.</returns>
    /// <exception cref="InvalidDataException">A file is damaged.</exception>
    public IReadOnlyList<string> Visit(Func<JsonNode, LoginNameState, bool> visit, bool write, Action<string>? beforeWrite = null)
    {
        var changed = new List<string>();
        foreach (var path in this.Find())
        {
            using var fileLock = write ? SharedStateFile.Lock(path) ?? throw new IOException($"{Path.GetFileName(path)} is in use.") : null;
            if (Read(path) is not { } root || !VisitFile(path, root, visit) || !write)
            {
                continue;
            }

            beforeWrite?.Invoke(Path.GetRelativePath(saveDirectory, path));
            Replace(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = !IsState(path) }));
            changed.Add(Path.GetRelativePath(saveDirectory, path));
        }

        return changed;
    }

    /// <summary>Finds a bank's report which hasn't been counted yet and names the login.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns><c>true</c>, if there is one.</returns>
    public bool HasOpenPaymentReport(string loginName)
    {
        var folder = Path.Combine(saveDirectory, "topup-reports");
        return Directory.Exists(folder)
            && Directory.EnumerateFiles(folder, "*.json").Any(f => File.ReadAllText(f).Contains(loginName, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsState(string path) => Path.GetFileName(path).StartsWith(StateFileName, StringComparison.Ordinal);

    private static JsonNode? Read(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
        }
        catch (JsonException) when (path.EndsWith(".bak", StringComparison.Ordinal))
        {
            // The file itself is there; nothing reads its damaged copy.
            return null;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} is damaged.", ex);
        }
    }

    private static bool VisitFile(string path, JsonNode root, Func<JsonNode, LoginNameState, bool> visit)
    {
        if (!IsState(path))
        {
            return visit(root, StateOf(path));
        }

        var changed = false;
        foreach (var state in LoginNameStates.All)
        {
            if ((root as JsonObject)?["sections"] is JsonObject sections && sections[state.Key] is { } section)
            {
                changed |= visit(section, state);
            }
        }

        return changed;
    }

    private static LoginNameState StateOf(string path) => Path.GetFileName(path) switch
    {
        "hnmo-worlds.json" => Worlds,
        TestAccountRegistry.FileName => TestAccounts,
        _ => Path.GetFileName(Path.GetDirectoryName(path)) == "import-backups" ? ImportBackup : Settings,
    };

    /// <summary>Writes the new text next to the file and puts it in its place, with the same rights.</summary>
    private static void Replace(string path, string text)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = File.GetUnixFileMode(path);
            }

            using (var stream = new FileStream(temporary, options))
            {
                stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }

            if (OperatingSystem.IsWindows())
            {
                File.Replace(temporary, path, destinationBackupFileName: null);
            }
            else
            {
                File.Move(temporary, path, overwrite: true);
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private IEnumerable<string> Find()
    {
        var states = HnmoSeasonInstance.AllSeasons.Select(s => Path.Combine(saveDirectory, s.Key)).Prepend(saveDirectory)
            .SelectMany(static folder => new[] { Path.Combine(folder, StateFileName), Path.Combine(folder, StateFileName + ".bak") });
        var imports = Path.Combine(saveDirectory, "import-backups");
        return states
            .Append(settingsFile)
            .Append(Path.Combine(saveDirectory, "hnmo-worlds.json"))
            .Append(Path.Combine(saveDirectory, TestAccountRegistry.FileName))
            .Where(File.Exists)
            .Concat(Directory.Exists(imports) ? Directory.GetFiles(imports, "*.json") : []);
    }
}
