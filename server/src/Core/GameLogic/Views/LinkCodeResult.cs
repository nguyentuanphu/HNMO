// <copyright file="LinkCodeResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>Whether a player gets a code to link its account. The numbers are those of the packet.</summary>
public enum LinkCodeResult
{
    /// <summary>Here is a code.</summary>
    Success = 0,

    /// <summary>There can't be a code now.</summary>
    NotAvailable = 1,

    /// <summary>The last code was made just before.</summary>
    TooSoon = 2,
}
