// <copyright file="Resources.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Properties;

using System.ComponentModel;
using System.Globalization;
using System.Resources;

/// <summary>
/// The texts of the summaries and errors.
/// </summary>
public class Resources
{
    internal Resources()
    {
    }

    /// <summary>Gets the manager of the texts.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static ResourceManager ResourceManager { get; } = new("HNMO.DataModel.Properties.Resources", typeof(Resources).Assembly);

    /// <summary>Gets or sets the culture of the texts. Without one, that of the user interface is taken.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static CultureInfo? Culture { get; set; }

    /// <summary>Gets the text <c>AttributeRewardSummary</c>.</summary>
    public static string AttributeRewardSummary => GetText(nameof(AttributeRewardSummary));

    /// <summary>Gets the text <c>BattleZoneSummary</c>.</summary>
    public static string BattleZoneSummary => GetText(nameof(BattleZoneSummary));

    /// <summary>Gets the text <c>CastleNpcSummary</c>.</summary>
    public static string CastleNpcSummary => GetText(nameof(CastleNpcSummary));

    /// <summary>Gets the text <c>CastleSiegeScheduleSummary</c>.</summary>
    public static string CastleSiegeScheduleSummary => GetText(nameof(CastleSiegeScheduleSummary));

    /// <summary>Gets the text <c>CastleSiegeUpgradeSummary</c>.</summary>
    public static string CastleSiegeUpgradeSummary => GetText(nameof(CastleSiegeUpgradeSummary));

    /// <summary>Gets the text <c>CastleSiegeZoneSummary</c>.</summary>
    public static string CastleSiegeZoneSummary => GetText(nameof(CastleSiegeZoneSummary));

    /// <summary>Gets the text <c>DuelConfigSummary</c>.</summary>
    public static string DuelConfigSummary => GetText(nameof(DuelConfigSummary));

    /// <summary>Gets the text <c>EnterGateSummary</c>.</summary>
    public static string EnterGateSummary => GetText(nameof(EnterGateSummary));

    /// <summary>Gets the text <c>LevelValueSummary</c>.</summary>
    public static string LevelValueSummary => GetText(nameof(LevelValueSummary));

    /// <summary>Gets the text <c>QuestConditionLimitExceeded</c>.</summary>
    public static string QuestConditionLimitExceeded => GetText(nameof(QuestConditionLimitExceeded));

    /// <summary>Gets the text <c>QuestWireRewardLimitExceeded</c>.</summary>
    public static string QuestWireRewardLimitExceeded => GetText(nameof(QuestWireRewardLimitExceeded));

    /// <summary>Gets the text <c>RandomItemSummary</c>.</summary>
    public static string RandomItemSummary => GetText(nameof(RandomItemSummary));

    /// <summary>Gets the text <c>RectangleSummary</c>.</summary>
    public static string RectangleSummary => GetText(nameof(RectangleSummary));

    /// <summary>Gets the text <c>SkillRewardSummary</c>.</summary>
    public static string SkillRewardSummary => GetText(nameof(SkillRewardSummary));

    /// <summary>Gets the text <c>SpawnAreaSummary</c>.</summary>
    public static string SpawnAreaSummary => GetText(nameof(SpawnAreaSummary));

    /// <summary>Gets the text <c>SpawnPointSummary</c>.</summary>
    public static string SpawnPointSummary => GetText(nameof(SpawnPointSummary));

    /// <summary>Gets the text <c>SpawnWaveSummary</c>.</summary>
    public static string SpawnWaveSummary => GetText(nameof(SpawnWaveSummary));

    /// <summary>Gets the text <c>TerrainChangeSummary</c>.</summary>
    public static string TerrainChangeSummary => GetText(nameof(TerrainChangeSummary));

    /// <summary>Gets the text <c>TerrainRemove</c>.</summary>
    public static string TerrainRemove => GetText(nameof(TerrainRemove));

    /// <summary>Gets the text <c>TerrainSet</c>.</summary>
    public static string TerrainSet => GetText(nameof(TerrainSet));

    /// <summary>Gets the text <c>TerrainWithClientUpdate</c>.</summary>
    public static string TerrainWithClientUpdate => GetText(nameof(TerrainWithClientUpdate));

    /// <summary>Gets the text <c>TerrainWithoutClientUpdate</c>.</summary>
    public static string TerrainWithoutClientUpdate => GetText(nameof(TerrainWithoutClientUpdate));

    /// <summary>Gets the text <c>WaveSummary</c>.</summary>
    public static string WaveSummary => GetText(nameof(WaveSummary));

    /// <summary>Gets the culture whose texts are taken.</summary>
    internal static CultureInfo EffectiveCulture => Culture ?? CultureInfo.CurrentUICulture;

    private static string GetText(string key) => ResourceManager.GetString(key, Culture)!;
}
