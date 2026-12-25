// <copyright file="NativeRequirement.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Security.Core;

using System.Runtime.InteropServices;

/// <summary>Which systems this release brought the native security library for.</summary>
public static class NativeRequirement
{
    /// <summary>Gets this program's system, as in the folder names of a package (<c>win-x64</c>, <c>linux-arm64</c>, …).</summary>
    public static string CurrentRid { get; } = RidOf(
        OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux",
        RuntimeInformation.ProcessArchitecture);

    /// <summary>Gets a value indicating whether the library came with this release for this system, so that it has to be there.</summary>
    public static bool IsRequiredHere { get; } = IsRequired(NativeRequirementList.Rids, CurrentRid);

    /// <summary>Whether a list of systems contains one.</summary>
    /// <param name="rids">The systems, separated by <c>+</c>.</param>
    /// <param name="rid">The system.</param>
    /// <returns>Whether it is in the list.</returns>
    internal static bool IsRequired(string? rids, string rid)
        => rids is { Length: > 0 }
            && rids.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(rid, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The system of a program. The library is loaded into the program, so the program's own architecture counts: on an ARM
    /// computer HNMO may run as an x64 program.
    /// </summary>
    /// <param name="system">The system's short name.</param>
    /// <param name="program">The program's architecture.</param>
    /// <returns>The name.</returns>
    internal static string RidOf(string system, Architecture program) => $"{system}-{program.ToString().ToLowerInvariant()}";
}
