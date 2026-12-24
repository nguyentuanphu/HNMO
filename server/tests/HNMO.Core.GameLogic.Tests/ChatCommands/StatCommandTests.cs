// <copyright file="StatCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the commands which show and change stats, levels, points and money.</summary>
[TestFixture]
internal sealed class StatCommandTests : ChatCommandTestBase
{
    private Model.AttributeDefinition _energy = null!;
    private Model.AttributeDefinition _strength = null!;

    /// <summary>What a game master is shown, of its own character or of another one, whose name is written in any case.</summary>
    /// <param name="message">The message.</param>
    /// <param name="expected">What is shown.</param>
    /// <returns>The task.</returns>
    [TestCase("/getlevel", "Level of Admin: 20")]
    [TestCase("/getlevel bOB", "Level of Bob: 20")]
    [TestCase("/getlevel Nobody", "There is no character Nobody.")]
    [TestCase("/getmasterlevel Bob", "Master level of Bob: 3")]
    [TestCase("/getleveluppoints Bob", "Free points of Bob: 30")]
    [TestCase("/getmasterleveluppoints Bob", "Free master points of Bob: 4")]
    [TestCase("/getmoney Bob", "Zen of Bob: 500")]
    [TestCase("/get ene Bob", "Bob: 100")]
    [TestCase("/get STR", "Admin: 200")]
    [TestCase("/get cmd", "This character has no stat cmd.")]
    [TestCase("/get luck", "There is no attribute luck.")]
    public async Task ShowAsync(string message, string expected)
    {
        Assert.That(await this.WriteAsync(this.Admin, message).ConfigureAwait(false), Is.EqualTo($"BlueNormal: {expected}"));
        Assert.That(Log(this.Bob), Is.Empty);
    }

    /// <summary>What a game master changes of another player.</summary>
    /// <param name="message">The message.</param>
    /// <param name="answer">What the game master is told.</param>
    /// <param name="told">What the player is told.</param>
    /// <param name="values">Level, experience, points, master level, master experience, master points, money and energy after it.</param>
    /// <returns>The task.</returns>
    [TestCase("/setlevel 30 Bob", "The level is now 30.", "level 30", "30 319580 30 3 7 4 500 100")]
    [TestCase("/setlevel 1 Bob", "The level is now 1.", "level 1", "1 0 30 3 7 4 500 100")]
    [TestCase("/setlevel 400 Bob", "The level is now 400.", "level 400", "400 3822148080 30 3 7 4 500 100")]
    [TestCase("/setlevel 0 Bob", "The level must be between 1 and 400.", "", null)]
    [TestCase("/setlevel 401 Bob", "The level must be between 1 and 400.", "", null)]
    [TestCase("/setmasterlevel 200 Bob", "The master level is now 200.", "master level 200", "20 5 30 200 20217500000 4 500 100")]
    [TestCase("/setmasterlevel 201 Bob", "The level must be between 1 and 200.", "", null)]
    [TestCase("/setleveluppoints 0 Bob", "The number of free points is now 0.", "stats", "20 5 0 3 7 4 500 100")]
    [TestCase("/setleveluppoints -1 Bob", "This number of points isn't possible.", "", null)]
    [TestCase("/setmasterleveluppoints 9 Bob", "The number of free master points is now 9.", "master stats", "20 5 30 3 7 9 500 100")]
    [TestCase("/setmasterleveluppoints -1 Bob", "This number of master points isn't possible.", "", null)]
    [TestCase("/setmoney 1000 Bob", "The amount of Zen is now 1000.", "money 1000", "20 5 30 3 7 4 1000 100")]
    [TestCase("/setmoney 0 Bob", "The amount of Zen is now 0.", "money 0", "20 5 30 3 7 4 0 100")]
    [TestCase("/setmoney 1001 Bob", "The amount must be between 0 and 1000.", "", null)]
    [TestCase("/setmoney -1 Bob", "The amount must be between 0 and 1000.", "", null)]
    [TestCase("/set ene 0 Bob", "ene of Bob is now 0.", "stats", "20 5 30 3 7 4 500 0")]
    [TestCase("/set ene 110 Bob", "ene of Bob is now 110.", "stats", "20 5 30 3 7 4 500 110")]
    [TestCase("/set ene 111 Bob", "ene must be between 0 and 110.", "", null)]
    [TestCase("/set ene -1 Bob", "ene must be between 0 and 110.", "", null)]
    [TestCase("/set str 65536 Bob", "str must be between 0 and 65535.", "", null)]
    [TestCase("/set cmd 5 Bob", "This character has no stat cmd.", "", null)]
    public async Task ChangeAsync(string message, string answer, string told, string? values)
    {
        Assert.That(await this.WriteAsync(this.Admin, message).ConfigureAwait(false), Is.EqualTo($"BlueNormal: {answer}"));
        Assert.That(Log(this.Bob), Is.EqualTo(told));
        Assert.That(Describe(this.Bob), Is.EqualTo(values ?? "20 5 30 3 7 4 500 100"));
        Assert.That(Describe(this.Admin), Is.EqualTo("20 5 30 3 7 4 500 100"));
        Assert.That(await this.WriteAsync(this.Bob, message).ConfigureAwait(false), Is.Empty);
        Assert.That(this.World.Logger.Errors.Count, Is.EqualTo(1), "Bob is no game master");
        this.World.Logger.Errors.Clear();
    }

    /// <summary>All points are added, or none.</summary>
    /// <param name="message">The message.</param>
    /// <param name="expected">What the player is told.</param>
    /// <param name="energy">The energy after it.</param>
    /// <param name="points">The free points after it.</param>
    /// <returns>The task.</returns>
    [TestCase("/add ene 10", "Energy +10", 110, 20)]
    [TestCase("/addene 1", "Energy +1", 101, 29)]
    [TestCase("/add ene 11", "BlueNormal: Energy can't be higher than 110.", 100, 30)]
    [TestCase("/add ene 0", "", 100, 30)]
    [TestCase("/add ene 31", "BlueNormal: You don't have enough free points.", 100, 30)]
    [TestCase("/addstr 30", "Strength +30", 100, 0)]
    [TestCase("/addcmd 1", "BlueNormal: This character has no stat cmd.", 100, 30)]
    [TestCase("/add luck 1", "BlueNormal: There is no attribute luck.", 100, 30)]
    [TestCase("/add ene -1", "BlueNormal: The value of amount has the wrong form. It needs: UInt16", 100, 30)]
    public async Task AddPointsAsync(string message, string expected, int energy, int points)
    {
        Assert.That(await this.WriteAsync(this.Bob, message).ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That((this.Bob.Attributes![Stats.BaseEnergy], this.Bob.SelectedCharacter!.LevelUpPoints), Is.EqualTo(((float)energy, points)));
    }

    /// <summary>The other commands name their stat, too.</summary>
    /// <param name="message">The message.</param>
    /// <param name="name">The stat which this character doesn't have.</param>
    /// <returns>The task.</returns>
    [TestCase("/addagi 1", "agi")]
    [TestCase("/addvit 1", "vit")]
    public async Task MissingStatAsync(string message, string name)
        => Assert.That(await this.WriteAsync(this.Bob, message).ConfigureAwait(false), Is.EqualTo($"BlueNormal: This character has no stat {name}."));

    /// <inheritdoc />
    protected override void Prepare()
    {
        this.Add<AddStatChatCommandPlugIn>();
        this.Add<AddStrengthStatChatCommandPlugIn>();
        this.Add<AddAgilityStatChatCommandPlugIn>();
        this.Add<AddVitalityStatChatCommandPlugIn>();
        this.Add<AddEnergyStatChatCommandPlugIn>();
        this.Add<AddCommandStatChatCommandPlugIn>();
        this.Add<GetStatChatCommandPlugIn>();
        this.Add<GetLevelChatCommandPlugIn>();
        this.Add<GetMasterLevelChatCommandPlugIn>();
        this.Add<GetLevelUpPointsChatCommandPlugIn>();
        this.Add<GetMasterLevelUpPointsChatCommandPlugIn>();
        this.Add<GetMoneyChatCommandPlugIn>();
        this.Add<SetStatChatCommandPlugIn>();
        this.Add<SetLevelChatCommandPlugIn>();
        this.Add<SetMasterLevelChatCommandPlugIn>();
        this.Add<SetLevelUpPointsChatCommandPlugIn>();
        this.Add<SetMasterLevelUpPointsChatCommandPlugIn>();
        this.Add<SetMoneyChatCommandPlugIn>();
        this._energy = new() { Id = Stats.BaseEnergy.Id, Designation = "Energy", MaximumValue = 110 };
        this._strength = new() { Id = Stats.BaseStrength.Id, Designation = "Strength" };
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition(this._energy, 10, true) { Id = Guid.NewGuid() });
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition(this._strength, 10, true) { Id = Guid.NewGuid() });
    }

    /// <inheritdoc />
    protected override void Prepare(Model.Character character)
    {
        (character.LevelUpPoints, character.MasterLevelUpPoints, character.Experience, character.MasterExperience) = (30, 4, 5, 7);
        character.Inventory!.Money = 500;
        foreach (var (attribute, value) in new[] { (this._energy, 100f), (this._strength, 200f), (ModelBuilder.Stored(Stats.Level), 20f), (ModelBuilder.Stored(Stats.MasterLevel), 3f) })
        {
            character.Attributes.Add(new Model.StatAttribute(attribute, value) { Id = Guid.NewGuid() });
        }
    }

    private static string Describe(Player player)
    {
        var (character, attributes) = (player.SelectedCharacter!, player.Attributes!);
        return $"{attributes[Stats.Level]} {character.Experience} {character.LevelUpPoints} {attributes[Stats.MasterLevel]} {character.MasterExperience} {character.MasterLevelUpPoints} {player.Money} {attributes[Stats.BaseEnergy]}";
    }
}
