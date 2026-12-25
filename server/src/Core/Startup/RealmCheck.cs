// <copyright file="RealmCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.IO;

/// <summary>Checks the name of the realm before anything else asks for it.</summary>
/// <remarks>It has its own list, because <see cref="HNMO.Interfaces.HnmoSeasonInstance"/> can't be used at all when the name is wrong.</remarks>
public static class RealmCheck
{
    private static readonly string[] Realms = ["s6", "s9", "arena", "classic"];

    /// <summary>Checks the name of the realm.</summary>
    /// <param name="season">The value of <c>HNMO_SEASON</c>. Without one, it's the first realm.</param>
    /// <param name="error">Gets the message for the host if the name is wrong.</param>
    /// <returns>The exit code of the program; <c>null</c> if it can go on.</returns>
    public static int? GetExitCode(string? season, TextWriter error)
    {
        var name = season?.Trim();
        if (string.IsNullOrEmpty(name) || Realms.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        var allowed = string.Join(", ", Realms);
        error.WriteLine($"HNMO_SEASON has the unknown value \"{name}\". Allowed values: {allowed}.");
        error.WriteLine($"HNMO_SEASON có giá trị không hợp lệ \"{name}\". Các giá trị được phép: {allowed}.");
        return 1;
    }
}
