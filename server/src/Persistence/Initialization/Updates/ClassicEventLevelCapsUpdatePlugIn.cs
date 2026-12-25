// <copyright file="ClassicEventLevelCapsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Raises Blood Castle 6 and Devil Square 4 maximum character and special character levels to
/// <see cref="ClassicRules.MaximumLevel"/> (350) on existing Classic 0.97d databases.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("886F1B35-744B-457B-AB40-FF4D784082AC")]
public class ClassicEventLevelCapsUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Classic 0.97d: raise BC6 and DS4 max level to 350";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Raises Blood Castle 6 and Devil Square 4 maximum character and special character levels to 350 on existing Classic 0.97d databases.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var definition in gameConfiguration.MiniGameDefinitions)
        {
            if ((definition.Type == MiniGameType.BloodCastle && definition.GameLevel == 6)
                || (definition.Type == MiniGameType.DevilSquare && definition.GameLevel == 4))
            {
                definition.MaximumCharacterLevel = ClassicRules.MaximumLevel;
                definition.MaximumSpecialCharacterLevel = ClassicRules.MaximumLevel;
            }
        }

        return ValueTask.CompletedTask;
    }
}
