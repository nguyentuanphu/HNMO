// <copyright file="LoginRenameRequests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// The changes of login names which the host asked for (<c>save/login-renames.json</c>). They are carried out at the next
/// start of HNMO, before a season opens; the pages read here what became of them. The file is the progress record too: a
/// change which is <see cref="LoginRenameState.Running"/> is finished before anything else happens.
/// </summary>
public static class LoginRenameRequests
{
    /// <summary>The name of the file in the save folder.</summary>
    public const string FileName = "login-renames.json";

    /// <summary>So many ended changes stay in the file; the audit log has them all.</summary>
    private const int KeptEnded = 100;

    private static readonly object Gate = new();

    /// <summary>Reads the changes, oldest first.</summary>
    /// <param name="saveDirectory">The save folder of the package.</param>
    /// <returns>The changes.</returns>
    /// <exception cref="InvalidDataException">The file is damaged. A running change must not be forgotten.</exception>
    public static IReadOnlyList<LoginRenameRequest> Read(string saveDirectory)
    {
        lock (Gate)
        {
            return ReadFile(Path.Combine(saveDirectory, FileName));
        }
    }

    /// <summary>Adds a change which waits for the next start.</summary>
    /// <param name="saveDirectory">The save folder of the package.</param>
    /// <param name="oldName">The present login name.</param>
    /// <param name="newName">The new login name.</param>
    /// <param name="requestedBy">The admin who asked for it.</param>
    /// <param name="nowUtc">The time.</param>
    /// <returns><c>false</c>, when one of the two names is part of another change which waits.</returns>
    public static bool TryAdd(string saveDirectory, string oldName, string newName, string requestedBy, DateTime nowUtc)
    {
        lock (Gate)
        {
            var path = Path.Combine(saveDirectory, FileName);
            var all = ReadFile(path);
            if (all.Any(r => r.IsOpen && (r.Has(oldName) || r.Has(newName))))
            {
                return false;
            }

            var ended = all.Where(static r => !r.IsOpen).TakeLast(KeptEnded);
            WriteFile(path, [.. ended, .. all.Where(static r => r.IsOpen), new(oldName, newName, LoginRenameState.Waiting, requestedBy, nowUtc)]);
            return true;
        }
    }

    /// <summary>Takes back a change which still waits.</summary>
    /// <param name="saveDirectory">The save folder of the package.</param>
    /// <param name="oldName">The present login name.</param>
    /// <returns><c>false</c>, when none waits, for example because it's being carried out.</returns>
    public static bool TryCancel(string saveDirectory, string oldName)
    {
        lock (Gate)
        {
            var path = Path.Combine(saveDirectory, FileName);
            var all = ReadFile(path);
            var left = all.Where(r => r.State != LoginRenameState.Waiting || !IsSame(r.OldName, oldName)).ToList();
            if (left.Count == all.Count)
            {
                return false;
            }

            WriteFile(path, left);
            return true;
        }
    }

    /// <summary>Notes how far a change is.</summary>
    /// <param name="saveDirectory">The save folder of the package.</param>
    /// <param name="request">The change with its new state.</param>
    public static void Update(string saveDirectory, LoginRenameRequest request)
    {
        lock (Gate)
        {
            var path = Path.Combine(saveDirectory, FileName);
            WriteFile(path, [.. ReadFile(path).Select(r => IsSame(r.OldName, request.OldName) && IsSame(r.NewName, request.NewName) && r.RequestedUtc == request.RequestedUtc ? request : r)]);
        }
    }

    /// <summary>Tells whether an account may have its old name in one place and the new one in another. No season may open then.</summary>
    /// <param name="saveDirectory">The save folder of the package.</param>
    /// <returns><c>true</c>, if a change was interrupted, or if nobody can tell because the file is damaged.</returns>
    public static bool IsUnfinished(string saveDirectory)
    {
        try
        {
            return Read(saveDirectory).Any(static r => r.State is LoginRenameState.Running or LoginRenameState.Undoing);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Ends what was interrupted, after a backup was restored: every account has one name again, the one of the backup.</summary>
    /// <param name="saveDirectory">The save folder of the package.</param>
    /// <param name="nowUtc">The time.</param>
    public static void EndInterrupted(string saveDirectory, DateTime nowUtc)
    {
        lock (Gate)
        {
            var path = Path.Combine(saveDirectory, FileName);
            try
            {
                if (IsUnfinished(saveDirectory))
                {
                    WriteFile(path, [.. ReadFile(path).Select(r => r.State is LoginRenameState.Running or LoginRenameState.Undoing ? r with { State = LoginRenameState.Refused, EndedUtc = nowUtc, Reason = LoginRenameReason.Restored } : r)]);
                }
            }
            catch (InvalidDataException)
            {
                // Nothing in it matters any more.
                File.Move(path, path + ".damaged", overwrite: true);
            }
        }
    }

    private static bool IsSame(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static List<LoginRenameRequest> ReadFile(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) is JsonObject root && root["renames"] is JsonArray array
                ? [.. array.Select(static node => Parse((JsonObject)node!))]
                : throw new InvalidDataException($"{FileName} can't be read.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException or NullReferenceException or InvalidCastException)
        {
            throw new InvalidDataException($"{FileName} is damaged.", ex);
        }
    }

    // Written by hand: the names of the properties stay the same in a protected build.
    private static LoginRenameRequest Parse(JsonObject node) => new(
        node["old"]!.GetValue<string>(),
        node["new"]!.GetValue<string>(),
        StateOf(node["state"]!.GetValue<string>()),
        node["requestedBy"]?.GetValue<string>() ?? string.Empty,
        ParseTime(node["requestedUtc"]) ?? default)
    {
        EndedUtc = ParseTime(node["endedUtc"]),
        Backup = node["backup"]?.GetValue<string>(),
        Reason = node["reason"]?.GetValue<string>(),
        Detail = node["detail"]?.GetValue<string>(),
    };

    private static DateTime? ParseTime(JsonNode? node)
        => node is null ? null : DateTime.Parse(node.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static void WriteFile(string path, IEnumerable<LoginRenameRequest> requests)
    {
        var array = new JsonArray();
        foreach (var request in requests)
        {
            array.Add(new JsonObject
            {
                ["old"] = request.OldName,
                ["new"] = request.NewName,
                ["state"] = NameOf(request.State),
                ["requestedBy"] = request.RequestedBy,
                ["requestedUtc"] = request.RequestedUtc.ToString("O", CultureInfo.InvariantCulture),
                ["endedUtc"] = request.EndedUtc?.ToString("O", CultureInfo.InvariantCulture),
                ["backup"] = request.Backup,
                ["reason"] = request.Reason,
                ["detail"] = request.Detail,
            });
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(System.Text.Encoding.UTF8.GetBytes(new JsonObject { ["renames"] = array }.ToJsonString()));
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }

    private static LoginRenameState StateOf(string name)
        => Array.Find([LoginRenameState.Waiting, LoginRenameState.Running, LoginRenameState.Undoing, LoginRenameState.Done, LoginRenameState.Refused], s => NameOf(s) == name) is var state && NameOf(state) == name
            ? state
            : throw new FormatException($"Unknown state '{name}'.");

    private static string NameOf(LoginRenameState state) => state switch
    {
        LoginRenameState.Waiting => "waiting",
        LoginRenameState.Running => "running",
        LoginRenameState.Undoing => "undoing",
        LoginRenameState.Done => "done",
        _ => "refused",
    };
}
