// <copyright file="TeleportNpcConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for <see cref="TeleportNpcPlugIn"/>.</summary>
public class TeleportNpcConfiguration
{
    /// <summary>Gets or sets a value indicating whether the teleport NPC feature is active.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the NPC definition numbers handled by this plug-in.</summary>
    public IList<int> NpcNumbers { get; set; } = [247, 540];

    /// <summary>Gets or sets a value indicating whether talking closes the dialog after warping.</summary>
    public bool CloseAfterWarp { get; set; } = true;

    /// <summary>Gets or sets the configurable warp destinations.</summary>
    public IList<TeleportDestinationConfiguration> Destinations { get; set; } =
    [
        new() { Id = "lorencia", Enabled = true, NameEn = "Lorencia Safe Zone", NameVi = "Thành Lorencia", MapNumber = 0, TargetX = 130, TargetY = 127, MinLevel = 1, ZenCost = 0, AllowPk = true },
        new() { Id = "noria", Enabled = true, NameEn = "Noria Town", NameVi = "Thị Trấn Noria", MapNumber = 3, TargetX = 174, TargetY = 111, MinLevel = 10, ZenCost = 2000, AllowPk = true },
        new() { Id = "devias", Enabled = true, NameEn = "Devias Outpost", NameVi = "Băng Thành Devias", MapNumber = 2, TargetX = 211, TargetY = 41, MinLevel = 20, ZenCost = 5000, AllowPk = true },
        new() { Id = "atlans", Enabled = true, NameEn = "Atlans Harbor", NameVi = "Vùng Biển Atlans", MapNumber = 7, TargetX = 23, TargetY = 19, MinLevel = 60, ZenCost = 15000, AllowPk = true },
        new() { Id = "icarus", Enabled = true, NameEn = "Icarus Sky Gate", NameVi = "Bầu Trời Icarus", MapNumber = 10, TargetX = 15, TargetY = 13, MinLevel = 170, ZenCost = 50000, AllowPk = true },
    ];
}
