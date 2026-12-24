// <copyright file="EntitlementWire.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Security.Core;

using System.Globalization;
using System.IO;
using System.Text.Json;

/// <summary>
/// How a question and its answer cross the border to the native library: small UTF-8 JSON texts, so that a field can be added
/// later without a new interface. A field which is missing or has the wrong type makes the question unreadable; one which isn't
/// known is ignored.
/// </summary>
internal static class EntitlementWire
{
    /// <summary>Writes a question about the limits.</summary>
    /// <param name="query">The question.</param>
    /// <param name="listFolder">The folder of the signed list of files, when the library has to check the files itself.</param>
    /// <param name="contentRoot">The folder the paths in the list start from.</param>
    /// <param name="othersInGame">The players in the game, for a question about one more.</param>
    /// <returns>The text.</returns>
    internal static byte[] WriteQuery(EntitlementQuery query, string? listFolder = null, string? contentRoot = null, int? othersInGame = null)
        => Write(json =>
        {
            json.WriteBase64String("licence"u8, query.Licence ?? []);
            json.WriteString("machine"u8, query.MachineId);
            json.WriteString("legacyMachine"u8, query.LegacyMachineId ?? string.Empty);
            json.WriteBoolean("legacyRetired"u8, query.IsLegacyRetired);
            json.WriteString("season"u8, query.Season);
            json.WriteString("today"u8, query.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            json.WriteBoolean("keepOnNewComputer"u8, query.KeepsPlanOnNewComputer);
            json.WriteBoolean("withdrawn"u8, query.IsWithdrawn);
            json.WriteBoolean("overdue"u8, query.IsConfirmationOverdue);
            json.WriteBase64String("withdrawals"u8, query.WithdrawalList ?? []);
            json.WriteNumber("package"u8, (int)query.Package);
            if (listFolder is not null && contentRoot is not null)
            {
                json.WriteString("listFolder"u8, listFolder);
                json.WriteString("contentRoot"u8, contentRoot);
            }

            if (othersInGame is { } others)
            {
                json.WriteNumber("othersInGame"u8, others);
            }
        });

    /// <summary>Reads a question about the limits.</summary>
    /// <param name="text">The text.</param>
    /// <param name="query">The question.</param>
    /// <param name="othersInGame">The players in the game; <c>-1</c> when it isn't given.</param>
    /// <returns>Whether it could be read.</returns>
    internal static bool TryReadQuery(ReadOnlySpan<byte> text, out EntitlementQuery query, out int othersInGame)
    {
        query = new EntitlementQuery();
        othersInGame = -1;
        try
        {
            using var json = JsonDocument.Parse(text.ToArray());
            var root = json.RootElement;
            var package = (SecurityIntegrityStatus)root.GetProperty("package"u8).GetInt32();
            if (!Enum.IsDefined(package)
                || !DateOnly.TryParseExact(root.GetProperty("today"u8).GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var today))
            {
                return false;
            }

            if (TryGetFolders(root, out var listFolder, out var contentRoot))
            {
                package = PackageCheck.Check(listFolder, contentRoot);
            }

            query = new EntitlementQuery
            {
                Licence = OrNull(root.GetProperty("licence"u8).GetBytesFromBase64()),
                MachineId = root.GetProperty("machine"u8).GetString() ?? string.Empty,
                LegacyMachineId = root.GetProperty("legacyMachine"u8).GetString() is { Length: > 0 } legacy ? legacy : null,
                IsLegacyRetired = root.GetProperty("legacyRetired"u8).GetBoolean(),
                Season = root.GetProperty("season"u8).GetString() ?? string.Empty,
                Today = today,
                KeepsPlanOnNewComputer = root.GetProperty("keepOnNewComputer"u8).GetBoolean(),
                IsWithdrawn = root.GetProperty("withdrawn"u8).GetBoolean(),
                IsConfirmationOverdue = root.GetProperty("overdue"u8).GetBoolean(),
                WithdrawalList = OrNull(root.GetProperty("withdrawals"u8).GetBytesFromBase64()),
                Package = package,
            };
            if (root.TryGetProperty("othersInGame"u8, out var others))
            {
                othersInGame = others.GetInt32();
            }

            return true;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    /// <summary>Writes an answer.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="isAdmitted">Whether one more player may enter, when that was asked.</param>
    /// <returns>The text.</returns>
    internal static byte[] WriteAnswer(EntitlementAnswer answer, bool? isAdmitted = null)
        => Write(json =>
        {
            json.WriteNumber("reason"u8, (int)answer.Reason);
            json.WriteNumber("players"u8, answer.MaximumPlayers);
            json.WriteNumber("folders"u8, answer.Folders);
            json.WriteBoolean("paid"u8, answer.HasPaidPlan);
            if (isAdmitted is { } admitted)
            {
                json.WriteBoolean("admitted"u8, admitted);
            }
        });

    /// <summary>Reads an answer.</summary>
    /// <param name="text">The text.</param>
    /// <param name="isAdmitted">Whether one more player may enter; <c>false</c> when that wasn't asked.</param>
    /// <returns>The answer; <c>null</c> when it can't be read.</returns>
    internal static EntitlementAnswer? ReadAnswer(ReadOnlySpan<byte> text, out bool isAdmitted)
    {
        isAdmitted = false;
        try
        {
            using var json = JsonDocument.Parse(text.ToArray());
            var root = json.RootElement;
            isAdmitted = root.TryGetProperty("admitted"u8, out var admitted) && admitted.GetBoolean();
            return new EntitlementAnswer(
                (EntitlementReason)root.GetProperty("reason"u8).GetInt32(),
                root.GetProperty("players"u8).GetInt32(),
                root.GetProperty("folders"u8).GetInt32(),
                root.GetProperty("paid"u8).GetBoolean());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Writes a question about the files of a folder.</summary>
    /// <param name="listFolder">The folder of the signed list of files.</param>
    /// <param name="contentRoot">The folder the paths in the list start from.</param>
    /// <returns>The text.</returns>
    internal static byte[] WriteFolders(string listFolder, string contentRoot)
        => Write(json =>
        {
            json.WriteString("listFolder"u8, listFolder);
            json.WriteString("contentRoot"u8, contentRoot);
        });

    /// <summary>Reads a question about the files of a folder.</summary>
    /// <param name="text">The text.</param>
    /// <param name="listFolder">The folder of the signed list of files.</param>
    /// <param name="contentRoot">The folder the paths in the list start from.</param>
    /// <returns>Whether it could be read.</returns>
    internal static bool TryReadFolders(ReadOnlySpan<byte> text, out string listFolder, out string contentRoot)
    {
        (listFolder, contentRoot) = (string.Empty, string.Empty);
        try
        {
            using var json = JsonDocument.Parse(text.ToArray());
            return TryGetFolders(json.RootElement, out listFolder, out contentRoot);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool TryGetFolders(JsonElement root, out string listFolder, out string contentRoot)
    {
        listFolder = root.TryGetProperty("listFolder"u8, out var list) ? list.GetString() ?? string.Empty : string.Empty;
        contentRoot = root.TryGetProperty("contentRoot"u8, out var content) ? content.GetString() ?? string.Empty : string.Empty;
        return listFolder.Length > 0 && contentRoot.Length > 0;
    }

    private static byte[]? OrNull(byte[] bytes) => bytes.Length > 0 ? bytes : null;

    private static byte[] Write(Action<Utf8JsonWriter> write)
    {
        using var memory = new MemoryStream();
        using (var json = new Utf8JsonWriter(memory))
        {
            json.WriteStartObject();
            write(json);
            json.WriteEndObject();
        }

        return memory.ToArray();
    }
}
