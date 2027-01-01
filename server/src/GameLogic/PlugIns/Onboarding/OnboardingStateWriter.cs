// <copyright file="OnboardingStateWriter.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Onboarding;

using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.GameLogic.PlugIns.Missions;

/// <summary>
/// Writes the guide as JSON: the state of a character for the game client (HnmoOnboardingState) and the public steps and
/// starter kit for the website. Non-ASCII text (the Vietnamese texts) is escaped, so the JSON is plain ASCII.
/// </summary>
public static class OnboardingStateWriter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Writes the state of a character.
    /// </summary>
    /// <param name="engine">The engine.</param>
    /// <param name="characterId">The character id.</param>
    /// <param name="facts">What's known of the character (for the counts of the steps checked by looking).</param>
    /// <param name="target">Where the current step leads, if anywhere.</param>
    /// <param name="kitNew">Whether the starter kit was just given (the client tells it once).</param>
    /// <param name="classNumber">The class of the character (for the kit's class items).</param>
    /// <param name="boardEvent">What happened, if anything.</param>
    /// <param name="hasBuff">Whether an item (group and number) gives a buff in this realm; without it, all are taken as such.</param>
    /// <returns>The JSON.</returns>
    public static string WriteState(OnboardingEngine engine, string characterId, OnboardingFacts? facts, OnboardingTarget? target, bool kitNew, int classNumber, OnboardingBoardEvent? boardEvent, Func<short, short, bool>? hasBuff = null)
    {
        var configuration = engine.Configuration;
        var status = engine.StatusOf(characterId);
        var (completed, skipped) = engine.StepsOf(characterId);
        var progress = engine.Progress(characterId, facts);
        var steps = configuration.EnabledSteps().Where(s => engine.CanBeDone(s) || completed.Contains(s.Id)).ToList();
        var state = new
        {
            V = 1,
            Status = !configuration.GuideEnabled && status == OnboardingStatus.Active ? "off" : StatusName(status),
            Steps = steps.Select(s => new
            {
                s.Id,
                s.Kind,
                s.TitleEn,
                s.TitleVi,
                s.HintEn,
                s.HintVi,
                Target = Math.Max(1, s.Target),
                s.Optional,
                Done = completed.Contains(s.Id),
                Skipped = skipped.Contains(s.Id),
                Reward = Reward(engine.IsGiftGivenBefore(characterId, s.Id) ? new MissionReward() : s.Reward),
            }).ToList(),
            Current = progress is { } p ? new { p.Step.Id, p.Value, p.Target, Where = target } : null,
            Done = steps.Count(s => completed.Contains(s.Id)),
            Total = steps.Count,
            Final = Reward(engine.IsGiftGivenBefore(characterId, null) ? new MissionReward() : configuration.FinalReward),
            Owed = engine.Owed(characterId).Select(o => new
            {
                o.Kind,
                o.TitleEn,
                o.TitleVi,
                Zen = o.Zen,
                Coins = o.CoinsGiven ? 0 : o.Coins,
                o.CoinType,
                Items = o.Items.Select(Item).ToList(),
                BuffMinutes = hasBuff?.Invoke(o.BuffItemGroup, o.BuffItemNumber) is false ? 0 : o.BuffMinutes,
            }).ToList(),
            Kit = kitNew ? Kit(configuration.StarterKit, classNumber, null, parts: engine.KitPartsOf(characterId), hasBuff: hasBuff) : null,
            Event = boardEvent,
        };
        return JsonSerializer.Serialize(state, Options);
    }

    /// <summary>
    /// Writes the public steps and starter kit (no player data), for the website.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="itemName">Gives the name of an item, if known.</param>
    /// <param name="classes">The classes a new character can have (number and name).</param>
    /// <param name="hasBuff">Whether an item (group and number) gives a buff in this realm; without it, all are taken as such.</param>
    /// <param name="isCashShopAvailable">Whether players can open the cash shop; without it, its step isn't listed.</param>
    /// <returns>The JSON.</returns>
    public static string WritePublic(OnboardingConfiguration configuration, Func<short, short, string?>? itemName = null, IReadOnlyList<(int Number, string Name)>? classes = null, Func<short, short, bool>? hasBuff = null, bool isCashShopAvailable = true)
    {
        var value = new
        {
            V = 1,
            Enabled = true,
            configuration.GuideEnabled,
            configuration.NewCharacterMaxLevel,
            configuration.GiftsPerAccount,
            Steps = configuration.GuideEnabled
                ? configuration.EnabledSteps().Where(s => isCashShopAvailable || s.Kind != OnboardingStepKind.OpenCashShop).Select(s => new { s.Id, s.Kind, s.TitleEn, s.TitleVi, s.HintEn, s.HintVi, Target = Math.Max(1, s.Target), s.Optional, Reward = Reward(s.Reward, itemName) }).ToList()
                : null,
            Final = configuration.GuideEnabled ? Reward(configuration.FinalReward, itemName) : null,
            Kit = configuration.StarterKit.Enabled ? Kit(configuration.StarterKit, null, itemName, classes, hasBuff: hasBuff) : null,
        };
        return JsonSerializer.Serialize(value, Options);
    }

    private static string StatusName(OnboardingStatus status) => status switch
    {
        OnboardingStatus.Active => "active",
        OnboardingStatus.Done => "done",
        OnboardingStatus.Skipped => "skipped",
        _ => "none",
    };

    private static object Kit(StarterKitConfiguration kit, int? classNumber, Func<short, short, string?>? itemName, IReadOnlyList<(int Number, string Name)>? classes = null, (bool Money, bool Points)? parts = null, Func<short, short, bool>? hasBuff = null) => new
    {
        kit.PerAccount,
        MoneyPerAccount = kit.MoneyPerAccount && !kit.PerAccount,
        Zen = kit.ZenEnabled && parts is not { Money: false } ? kit.Zen : 0,
        Coins = kit.CoinsEnabled && parts is not { Money: false } ? kit.Coins : 0,
        kit.CoinType,
        Points = kit.PointsEnabled && parts is not { Points: false } ? kit.LevelUpPoints : 0,
        BuffMinutes = IsBuffGiven(kit, hasBuff) ? kit.ExperienceBuff.Minutes : 0,
        BuffName = IsBuffGiven(kit, hasBuff) ? itemName?.Invoke(kit.ExperienceBuff.ItemGroup, kit.ExperienceBuff.ItemNumber) : null,
        Items = !kit.ItemsEnabled
            ? []
            : (classNumber is { } number ? OnboardingEngine.KitItemsOf(kit, number) : kit.Items.Where(i => i.Count > 0).ToList())
                .Select(i => new
                {
                    i.Group,
                    i.Number,
                    i.Level,
                    i.Count,
                    i.Durability,
                    i.Skill,
                    i.Luck,
                    i.OptionLevel,
                    Excellent = i.ExcellentOptions,
                    i.ClassNumber,
                    ClassName = i.ClassNumber >= 0 ? classes?.FirstOrDefault(c => c.Number == i.ClassNumber).Name : null,
                    Name = itemName?.Invoke(i.Group, i.Number),
                }).ToList<object>(),
    };

    // The same rule as when the kit is given: an item which is switched off or does nothing gives no buff.
    private static bool IsBuffGiven(StarterKitConfiguration kit, Func<short, short, bool>? hasBuff)
        => kit.ExperienceBuff.Enabled && hasBuff?.Invoke(kit.ExperienceBuff.ItemGroup, kit.ExperienceBuff.ItemNumber) is not false;

    private static object Item(StarterKitItem i) => new { i.Group, i.Number, i.Level, i.Count, i.Durability, i.Skill, i.Luck, i.OptionLevel, Excellent = i.ExcellentOptions };

    private static object Reward(MissionReward reward, Func<short, short, string?>? itemName = null) => new
    {
        reward.Zen,
        reward.Coins,
        reward.CoinType,
        Items = reward.Items.Where(i => i.Count > 0).Select(i => new { i.Group, i.Number, i.Level, i.Count, Name = itemName?.Invoke(i.Group, i.Number) }).ToList(),
    };
}
