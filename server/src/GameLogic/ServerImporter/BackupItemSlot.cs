// <copyright file="BackupItemSlot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ServerImporter;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.GremoryCase;

/// <summary>Saved minimal item snapshot inside a merchant shop backup.</summary>
public sealed class BackupItemSlot
{
    /// <summary>Gets or sets slot index.</summary>
    public byte ItemSlot { get; set; }

    /// <summary>Gets or sets item group.</summary>
    public byte Group { get; set; }

    /// <summary>Gets or sets item number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets item level.</summary>
    public byte Level { get; set; }

    /// <summary>Gets or sets durability.</summary>
    public double Durability { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has its skill.</summary>
    public bool HasSkill { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has luck.</summary>
    public bool HasLuck { get; set; }

    /// <summary>Gets or sets the level of the item's normal option (0: none).</summary>
    public byte OptionLevel { get; set; }

    /// <summary>Gets or sets the item's excellent options as bits (bit n-1 for excellent option n).</summary>
    public byte ExcellentBits { get; set; }

    /// <summary>
    /// Gets or sets the whole item with its sockets, ancient set and every option. A backup which was written before
    /// this existed doesn't have it; its item is restored with the fields above.
    /// </summary>
    public GremoryCaseItem? Item { get; set; }
}
