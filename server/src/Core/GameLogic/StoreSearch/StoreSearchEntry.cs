// <copyright file="StoreSearchEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.StoreSearch;

/// <summary>A single matching item entry from an open personal store on the current game server.</summary>
public sealed record StoreSearchEntry(
    string Seller,
    ushort SellerId,
    string StoreName,
    short MapNumber,
    string MapName,
    byte X,
    byte Y,
    string Name,
    byte Group,
    short Number,
    byte Level,
    int Durability,
    bool Excellent,
    int Price,
    string Currency);
