// <copyright file="LogoExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Guild;

/// <summary>
/// Writes the logos of guilds.
/// </summary>
internal static class LogoExtensions
{
    /// <summary>Writes a logo as far as there is room.</summary>
    /// <param name="logo">The logo, if there is one.</param>
    /// <param name="target">The place in the packet.</param>
    public static void CopyLogoTo(this byte[]? logo, Span<byte> target) => logo.AsSpan().CopyLogoTo(target);

    /// <summary>Writes a logo as far as there is room.</summary>
    /// <param name="logo">The logo.</param>
    /// <param name="target">The place in the packet.</param>
    public static void CopyLogoTo(this Span<byte> logo, Span<byte> target) => logo[..Math.Min(logo.Length, target.Length)].CopyTo(target);
}
