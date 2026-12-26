// <copyright file="BotKnowledge.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Interfaces;
using Topic = HNMO.GameLogic.Bots.BotReplies.Topic;

/// <summary>
/// What a bot can tell a player about itself and the game (see <see cref="BotReplies"/>): where it is, what it hunts, where a
/// character like the one of the player trains, and which event is next. Everything is read from the running server at the
/// moment of the answer.
/// </summary>
internal static class BotKnowledge
{
    /// <summary>How far around itself a bot looks for the monster it names.</summary>
    private const int LookAroundRange = 12;

    private static readonly TimeSpan EventPreview = TimeSpan.FromHours(24);

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");

    /// <summary>
    /// The words of a question which ask for one kind of event, and the part of its English name.
    /// </summary>
    private static readonly (string Word, string Name)[] EventNames =
    [
        ("blood castle", "Blood Castle"),
        ("bc", "Blood Castle"),
        ("devil square", "Devil Square"),
        ("ds", "Devil Square"),
        ("chaos castle", "Chaos Castle"),
    ];

    /// <summary>
    /// Gets the answers to a question about the bot or the game.
    /// </summary>
    /// <param name="topic">The subject.</param>
    /// <param name="bot">The asked bot.</param>
    /// <param name="player">The asking player.</param>
    /// <param name="question">The simplified text of the question (see <see cref="BotReplies.Simplify"/>).</param>
    /// <param name="number">Which of several results is asked for: 0 for the first, 1 after "another one" and so on.</param>
    /// <param name="isVietnamese">Whether the answers are in Vietnamese; English otherwise.</param>
    /// <returns>Answers which say the same in other words; none, if the bot doesn't know.</returns>
    public static string[] GetAnswers(Topic topic, OfflinePlayer bot, Player player, string question, int number, bool isVietnamese) => topic switch
    {
        Topic.Where => GetPlace(bot, isVietnamese),
        Topic.Level => GetLevel(bot, isVietnamese),
        Topic.Hunting => GetPrey(bot, isVietnamese),
        Topic.Training => GetTrainingMap(player, number, isVietnamese),
        Topic.TrainingWay => GetWay(player, number, isVietnamese),
        Topic.Event => GetEvent(bot.GameContext, question, number, isVietnamese),
        _ => [],
    };

    /// <summary>
    /// Gets the maps where a character can train, the best first: the ones it may warp to and whose strongest monster it can
    /// fight without dying, by the same rule a bot chooses its own map (see <see cref="BotNavigator.BestSafeLevel"/>).
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The maps with the way to them and the level of the strongest monster to fight there.</returns>
    internal static IReadOnlyList<(GameMapDefinition Map, WarpInfo Warp, int MonsterLevel)> GetTrainingMaps(Player player)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return [];
        }

        var judge = new SafeTargetJudge(player);
        var level = player.Attributes?[Stats.Level] ?? 1;
        return player.GameContext.Configuration.WarpList
            .Where(warp => warp.Gate?.Map is { } map
                           && character.GetEffectiveMoveLevelRequirement(warp.LevelRequirement) <= level
                           && !map.TryGetRequirementError(player, out _))
            .OrderBy(warp => warp.LevelRequirement)
            .DistinctBy(warp => warp.Gate!.Map!.Number)
            .Select(warp => (Map: warp.Gate!.Map!, Warp: warp, MonsterLevel: BotNavigator.BestSafeLevel(judge, warp.Gate!.Map!)))
            .Where(entry => entry.MonsterLevel > 0)
            .OrderByDescending(entry => entry.MonsterLevel)
            .ToList();
    }

    private static string[] GetPlace(OfflinePlayer bot, bool isVietnamese)
    {
        if (bot.CurrentMap?.Definition is not { } map)
        {
            return [];
        }

        var name = GetName(map.Name, isVietnamese);
        var (x, y) = (bot.Position.X, bot.Position.Y);
        return isVietnamese
            ? [$"{name}, chỗ {x} {y}", $"đang ở {name} ({x}, {y})", $"{name} nè, toạ độ {x} {y}"]
            : [$"{name}, around {x} {y}", $"I'm in {name} ({x}, {y})", $"at {name}, {x} {y}"];
    }

    private static string[] GetLevel(OfflinePlayer bot, bool isVietnamese)
    {
        if (bot.Attributes is not { } attributes)
        {
            return [];
        }

        var level = (int)attributes[Stats.Level];
        var masterLevel = (int)attributes[Stats.MasterLevel];
        var resets = (int)attributes[Stats.Resets];
        var levels = level + (masterLevel > 0 ? $" + {masterLevel} master" : string.Empty) + (resets > 0 ? $", {resets} reset" : string.Empty);
        if (bot.SelectedCharacter?.CharacterClass is not { } characterClass)
        {
            return isVietnamese ? [$"cấp {levels}", $"mình cấp {levels}"] : [$"level {levels}", $"I'm level {levels}"];
        }

        var name = GetName(characterClass.Name, isVietnamese);
        return isVietnamese
            ? [$"{name}, cấp {levels}", $"mình cấp {levels}, {name}"]
            : [$"{name}, level {levels}", $"I'm level {levels}, {name}"];
    }

    private static string[] GetPrey(OfflinePlayer bot, bool isVietnamese)
    {
        if (bot.CurrentMap is not { } map)
        {
            return [];
        }

        var place = GetName(map.Definition.Name, isVietnamese);
        if (bot.IsAtSafezone())
        {
            return isVietnamese
                ? [$"đang nghỉ chút ở {place}", $"về {place} mua đồ chút"]
                : [$"taking a break in {place}", $"back in {place} for supplies"];
        }

        var prey = map.GetAttackablesInRange(bot.Position, LookAroundRange)
            .OfType<Monster>()
            .Where(monster => monster.IsAlive && monster.SummonedBy is null && monster.Definition.ObjectKind == NpcObjectKind.Monster)
            .MinBy(monster => monster.GetDistanceTo(bot.Position))
            ?.Definition;
        if (prey is null)
        {
            return isVietnamese
                ? [$"đang đi tìm bãi ở {place}", $"đang kiếm quái ở {place}"]
                : [$"looking for a spot in {place}", $"searching for monsters in {place}"];
        }

        var name = GetName(prey.Designation, isVietnamese);
        return isVietnamese
            ? [$"đang đánh {name} ở {place}", $"{name} nè, ở {place}", $"đang đánh {name}"]
            : [$"hunting {name} in {place}", $"{name} here in {place}", $"hunting {name}"];
    }

    private static string[] GetTrainingMap(Player player, int number, bool isVietnamese)
    {
        if (GetTrainingMaps(player).ElementAtOrDefault(number) is not { Map: { } map } entry)
        {
            return [];
        }

        var level = (int)(player.Attributes?[Stats.Level] ?? 1);
        var name = GetName(map.Name, isVietnamese);
        if (map.Number == player.CurrentMap?.Definition.Number)
        {
            return isVietnamese
                ? [$"cấp {level} thì ở {name} là hợp rồi", $"bạn đang ở {name}, chỗ đó được đó"]
                : [$"{name} is fine for level {level}", $"stay in {name}, it's good for you"];
        }

        return isVietnamese
            ? [$"cấp {level} thì {name} được đó", $"thử {name} đi, quái tới cấp {entry.MonsterLevel}", $"đi {name} thử xem"]
            : [$"{name} is good for level {level}", $"try {name}, monsters up to {entry.MonsterLevel}", $"go to {name}"];
    }

    private static string[] GetWay(Player player, int number, bool isVietnamese)
    {
        if (GetTrainingMaps(player).ElementAtOrDefault(number) is not { Warp: { } warp })
        {
            return [];
        }

        var name = GetName(warp.Name, isVietnamese);
        var costs = WarpAction.GetCosts(player, warp).ToString("N0", isVietnamese ? Vietnamese : English);
        return isVietnamese
            ? [$"bấm M chọn {name}, {costs} Zen", $"mở bảng M rồi chọn {name}"]
            : [$"press M and pick {name}, {costs} Zen", $"open the map list (M), pick {name}"];
    }

    private static string[] GetEvent(IGameContext gameContext, string question, int number, bool isVietnamese)
    {
        var now = DateTime.UtcNow;
        var text = $" {question} ";
        var asked = EventNames.FirstOrDefault(entry => text.Contains($" {entry.Word} ", StringComparison.Ordinal)).Name;

        // Two lists of the same events: the English names tell the kind, the other ones are said.
        var english = UpcomingEvents.Get(gameContext.PlugInManager, now, gameContext.ServerTimeZone, EventPreview, English);
        var spoken = isVietnamese ? UpcomingEvents.Get(gameContext.PlugInManager, now, gameContext.ServerTimeZone, EventPreview, Vietnamese) : english;
        var next = spoken
            .Zip(english)
            .Where(pair => asked is null || pair.Second.Name.Contains(asked, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.First)
            .ElementAtOrDefault(number);
        if (next.Name is not { Length: > 0 } name)
        {
            return [];
        }

        var minutes = Math.Max(1, (int)Math.Ceiling((next.StartsAtUtc - now).TotalMinutes));
        var (hours, rest) = (minutes / 60, minutes % 60);
        if (isVietnamese)
        {
            var time = hours > 0 ? $"{hours} giờ {rest} phút" : $"{rest} phút";
            return [$"{name}, {time} nữa", $"còn {time} nữa là {name}"];
        }

        var inTime = hours > 0 ? $"{hours} h {rest} min" : $"{rest} min";
        return [$"{name} in {inTime}", $"next is {name}, {inTime} left"];
    }

    private static string GetName(LocalizedString name, bool isVietnamese)
        => name.GetTranslation(isVietnamese ? Vietnamese : English) ?? name.ValueInNeutralLanguage;
}
