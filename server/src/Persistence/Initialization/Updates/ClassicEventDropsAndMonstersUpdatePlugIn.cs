// <copyright file="ClassicEventDropsAndMonstersUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Removes the drops for closed events on existing Classic 0.97d databases, and fills the empty places of Devil Square 3 and 4.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("5B0E6B1D-3C0F-4A53-9C1E-6A7D2F4B8E19")]
public class ClassicEventDropsAndMonstersUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Classic 0.97d: event ticket drops and Devil Square monsters";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Monsters no longer drop ticket ingredients for Devil Square 5 to 7 and Blood Castle 7 and 8, which are closed in Classic 0.97d. Devil Square 3 and 4 get Cursed Wizard and Alquamos in place of two monsters which Classic doesn't have.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        Version097d.ClassicEventData.ReplaceDevilSquareMonsters(gameConfiguration);
        await Version097d.ClassicEventData.RemoveClosedEventDropsAsync(context, gameConfiguration).ConfigureAwait(false);
    }
}
