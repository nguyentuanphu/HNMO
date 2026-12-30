// <copyright file="InstallFolderGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// Result of checking whether a Desktop Client or Server directory violates separate-folder isolation.
/// </summary>
public sealed record InstallFolderCheckResult(
    bool IsConflict,
    IReadOnlyList<string> DetectedMarkers,
    string RecommendedClientFolder,
    string Message);

/// <summary>
/// Enforces the separate-folder handshake (<c>SO-CL-01..02</c>) so Desktop Client and Server packs
/// are never unpacked or launched inside the same directory tree.
/// </summary>
public static class InstallFolderGuard
{
    private static readonly string[] ServerFileMarkers =
    [
        "HNMO Server.exe",
        "HNMO.Server.dll",
        "HNMO.Server.exe",
        "HNMO.Host.exe",
        "HNMO.AdminPanel.dll",
    ];

    private static readonly string[] ClientFileMarkers =
    [
        "MuClient.exe",
        "HNMO.ClientLauncher.exe",
        "HNMO.exe",
    ];

    /// <summary>
    /// Returns the recommended default Desktop Client install directory (<c>&lt;system-drive&gt;\HNMO-Client</c>).
    /// </summary>
    public static string DefaultClientInstallDirectory()
    {
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory);
        if (string.IsNullOrWhiteSpace(systemRoot))
        {
            systemRoot = "/";
        }

        return Path.Combine(systemRoot, "HNMO-Client");
    }

    /// <summary>
    /// Checks whether <paramref name="clientDirectory"/> (or its parent) contains HNMO Server artifacts.
    /// </summary>
    public static InstallFolderCheckResult DetectServerInstallConflict(
        string? clientDirectory,
        string language = "en")
    {
        var recommended = DefaultClientInstallDirectory();
        if (string.IsNullOrWhiteSpace(clientDirectory))
        {
            return new InstallFolderCheckResult(false, Array.Empty<string>(), recommended, string.Empty);
        }

        var fullDir = Path.GetFullPath(clientDirectory);
        var markers = new List<string>();
        CollectServerMarkers(fullDir, markers);

        var parentDir = Directory.GetParent(fullDir)?.FullName;
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            CollectServerMarkers(parentDir, markers);
        }

        if (markers.Count == 0)
        {
            return new InstallFolderCheckResult(false, Array.Empty<string>(), recommended, string.Empty);
        }

        var isVi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
        var message = isVi
            ? $"Không thể chạy Desktop Client bên trong thư mục Server ({string.Join(", ", markers)}). Hãy giải nén Client vào một thư mục riêng, ví dụ {recommended}."
            : $"Cannot launch Desktop Client inside an HNMO Server folder ({string.Join(", ", markers)}). Extract the Client into its own separate folder such as {recommended}.";

        return new InstallFolderCheckResult(true, markers, recommended, message);
    }

    /// <summary>
    /// Checks whether <paramref name="serverDirectory"/> contains Desktop Client artifacts (bidirectional guard).
    /// </summary>
    public static InstallFolderCheckResult DetectClientInstallConflict(
        string? serverDirectory,
        string language = "en")
    {
        var recommended = DefaultClientInstallDirectory();
        if (string.IsNullOrWhiteSpace(serverDirectory))
        {
            return new InstallFolderCheckResult(false, Array.Empty<string>(), recommended, string.Empty);
        }

        var fullDir = Path.GetFullPath(serverDirectory);
        var markers = new List<string>();
        foreach (var marker in ClientFileMarkers)
        {
            if (File.Exists(Path.Combine(fullDir, marker)))
            {
                markers.Add(marker);
            }
        }

        var dataLocalDir = Path.Combine(fullDir, "Data", "Local");
        if (Directory.Exists(dataLocalDir))
        {
            markers.Add("Data/Local");
        }

        if (markers.Count == 0)
        {
            return new InstallFolderCheckResult(false, Array.Empty<string>(), recommended, string.Empty);
        }

        var isVi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
        var message = isVi
            ? $"Phát hiện tệp Desktop Client ({string.Join(", ", markers)}) trong thư mục Server. Hãy tách Client sang thư mục riêng như {recommended}."
            : $"Desktop Client files ({string.Join(", ", markers)}) detected inside Server directory. Move the Client to its own separate folder such as {recommended}.";

        return new InstallFolderCheckResult(true, markers, recommended, message);
    }

    private static void CollectServerMarkers(string directory, List<string> markers)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var marker in ServerFileMarkers)
        {
            if (File.Exists(Path.Combine(directory, marker)) && !markers.Contains(marker))
            {
                markers.Add(marker);
            }
        }

        if (Directory.Exists(Path.Combine(directory, "app", "server")) && !markers.Contains("app/server"))
        {
            markers.Add("app/server");
        }
    }
}
