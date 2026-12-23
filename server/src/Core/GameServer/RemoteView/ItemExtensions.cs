// <copyright file="ItemExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using HNMO.DataModel.Entities;

/// <summary>Extensions for how items look.</summary>
public static class ItemExtensions
{
    /// <summary>Gets how strongly an item glows.</summary>
    /// <param name="item">The item.</param>
    /// <returns>One of 8 steps, from 0 to 7.</returns>
    public static byte GetGlowLevel(this Item item) => GetGlowLevel(item.Level);

    /// <summary>Gets how strongly an item glows.</summary>
    /// <param name="item">The item.</param>
    /// <returns>One of 8 steps, from 0 to 7.</returns>
    public static byte GetGlowLevel(this ItemAppearance item) => GetGlowLevel(item.Level);

    private static byte GetGlowLevel(int level) => (byte)((level - 1) / 2);
}
