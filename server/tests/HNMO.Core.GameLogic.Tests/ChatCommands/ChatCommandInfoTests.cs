// <copyright file="ChatCommandInfoTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Players;

/// <summary>Tests for what a client learns about the commands.</summary>
[TestFixture]
internal class ChatCommandInfoTests : ChatCommandTestBase
{
    /// <summary>Only what the character may use is told, in the order of the commands.</summary>
    [Test]
    public async Task AvailableAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, TrackChatCommandPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, ListCommand>();
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, HelpCommand>();
        Assert.That(this.Bob.GetAvailableChatCommandInfos().Select(x => x.Command), Is.EqualTo(new[] { "/help", "/list" }));
        Assert.That(this.Admin.GetAvailableChatCommandInfos().Select(x => (x.Command, x.MinimumCharacterStatus)), Is.EqualTo(new[] { ("/help", CharacterStatus.Normal), ("/list", CharacterStatus.Normal), ("/track", CharacterStatus.GameMaster) }));
        await using var stranger = new Player(this.World, new PlayerViews(), this.World.Random);
        Assert.That(stranger.GetAvailableChatCommandInfos(), Is.Empty);
    }

    /// <summary>The names have the language of the player.</summary>
    /// <param name="language">The language of the account.</param>
    /// <param name="name">The expected name.</param>
    /// <param name="description">The expected description.</param>
    [TestCase("en", "List command", "Lists all the commands.")]
    [TestCase("vi", "Lệnh liệt kê", "Liệt kê mọi lệnh.")]
    public void Language(string language, string name, string description)
    {
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, ListCommand>();
        var account = this.Bob.Account!;
        account.LanguageIsoCode = language;
        this.Bob.Account = account;
        var command = this.Bob.GetAvailableChatCommandInfos().Single();
        Assert.That((command.Name, command.Description, command.Parameters.Count), Is.EqualTo((name, description, 0)));
    }

    /// <summary>A command without a description still has its key.</summary>
    [Test]
    public void Unknown()
    {
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, PlainCommand>();
        var command = this.Bob.GetAvailableChatCommandInfos().Single();
        Assert.That((command.Command, command.Name, command.Description, command.Parameters.Count), Is.EqualTo(("/plain", "/plain", string.Empty, 0)));
    }

    /// <summary>Each value has its type, its limits and what it stands for.</summary>
    [Test]
    public void Parameters()
    {
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, ItemChatCommandPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, StartEventChatCommandPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, GuildMoveChatCommandPlugIn>();
        var commands = this.Admin.GetAvailableChatCommandInfos().ToDictionary(x => x.Command, x => x.Parameters.Select(Describe).ToList());
        Assert.That(commands["/guildmove"], Is.EqualTo(new[] { "GuildName guild String True  - GuildName ", "Map mapIdOrName String True  - Map ", "X x Byte False  - MapCoordinateX ", "Y y Byte False  - MapCoordinateY " }));
        Assert.That(commands["/startevent"], Is.EqualTo(new[] { "Event event String True bc,cc,ds,it,kanturu - None " }));
        Assert.That(commands["/item"], Has.Count.EqualTo(10));
        Assert.That(commands["/item"][0], Is.EqualTo("Group group Byte True  - ItemGroup "));
        Assert.That(commands["/item"][1], Is.EqualTo("Number number Int16 True  - ItemNumber Group"));
        Assert.That(commands["/item"][4], Is.EqualTo("HasSkill sk Boolean False  - None "));
        Assert.That(commands["/item"][7], Is.EqualTo("AncientSet anc Byte False  0-2 None "));
    }

    private static string Describe(ChatCommandParameterInfo value)
        => $"{value.Name} {value.ShortName} {value.Type.Name} {value.IsRequired} {string.Join(',', value.ValidValues)} {value.Minimum}-{value.Maximum} {value.ValueReference} {value.ValueReferenceGroupWith}";

    [Core.PlugIns.PlugIn]
    [System.Runtime.InteropServices.Guid("0D1C4B52-58B2-4B0A-8C56-3C1B5B2F9E31")]
    private sealed class PlainCommand : IChatCommandPlugIn
    {
        public string Key => "/plain";

        public CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

        public ValueTask HandleCommandAsync(Player player, string command) => default;
    }
}
