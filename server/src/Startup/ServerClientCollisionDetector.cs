// <copyright file="ServerClientCollisionDetector.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.IO;

/// <summary>Result of checking whether HNMO Server and HNMO Client were unpacked into the same folder.</summary>
internal sealed record ServerClientCollisionResult(
    bool HasCollision,
    string? MessageEn,
    string? MessageVi);

/// <summary>
/// Detects when HNMO Server and HNMO Client are unpacked into the same folder (which overwrites <c>HNMO.exe</c>
/// and causes confusing integrity errors) and emits a clear EN/VI instruction to separate them.
/// </summary>
internal static class ServerClientCollisionDetector
{
    /// <summary>Evaluates presence flags for server and client artifacts in the same folder.</summary>
    public static ServerClientCollisionResult Evaluate(
        bool hasServerArtifacts,
        bool hasClientArtifacts,
        string? folderDisplay = null)
    {
        if (!hasServerArtifacts || !hasClientArtifacts)
        {
            return new ServerClientCollisionResult(false, null, null);
        }

        var location = string.IsNullOrWhiteSpace(folderDisplay) ? "this folder" : folderDisplay.Trim();
        var msgEn =
            $"HNMO Server and HNMO Client appear to be unpacked into the same folder ({location}). " +
            "This overwrites HNMO.exe and breaks integrity verification. Please unpack HNMO Client into a separate folder.";
        var msgVi =
            $"Phát hiện HNMO Server và HNMO Client được giải nén vào cùng một thư mục ({location}). " +
            "Việc này ghi đè HNMO.exe và gây lỗi kiểm tra toàn vẹn. Vui lòng giải nén HNMO Client vào một thư mục riêng biệt.";
        return new ServerClientCollisionResult(true, msgEn, msgVi);
    }

    /// <summary>Inspects <paramref name="directory"/> on disk for co-located Server and Client artifacts.</summary>
    public static ServerClientCollisionResult DetectInDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return new ServerClientCollisionResult(false, null, null);
        }

        bool hasServer =
            File.Exists(Path.Combine(directory, "HNMO.Startup.dll")) ||
            File.Exists(Path.Combine(directory, "HNMO.Web.AdminPanel.dll")) ||
            File.Exists(Path.Combine(directory, "appsettings.json"));

        bool hasClient =
            File.Exists(Path.Combine(directory, "Data", "hnmo.pak")) ||
            File.Exists(Path.Combine(directory, "Data", "hnmo.pak.manifest.json")) ||
            File.Exists(Path.Combine(directory, "game", "HNMO-game.exe"));

        return Evaluate(hasServer, hasClient, directory);
    }
}
