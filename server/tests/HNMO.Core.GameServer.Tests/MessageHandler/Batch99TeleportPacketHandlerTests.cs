// <copyright file="Batch99TeleportPacketHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameServer.MessageHandler;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;
using TeleportPacket = HNMO.Network.Packets.ClientToServer.TeleportTarget;

/// <summary>Batch 99: verifies <see cref="TeleportTargetHandlerPlugIn"/> routes through <see cref="HNMO.GameLogic.TeleportTarget"/> validation.</summary>
[TestFixture]
internal sealed class Batch99TeleportPacketHandlerTests : HandlerTestBase
{
    private const short TeleportAllySkill = 15;

    /// <summary>Handler teleports a party member to a valid walkable tile and rejects safezone tiles via <see cref="HNMO.GameLogic.TeleportTarget"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PacketHandlerUsesTeleportTargetValidationAsync()
    {
        this.World.StoredValues.Add((Stats.Level, 1f));
        this.World.StoredValues.Add((Stats.MaximumMana, 200f));
        this.World.StoredValues.Add((Stats.CurrentMana, 100f));
        var skill = new Model.Skill
        {
            Id = Guid.NewGuid(),
            Number = TeleportAllySkill,
            Range = 6,
            SkillType = SkillType.Other,
        };
        skill.ConsumeRequirements.Add(new Model.AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = 10 });
        var playerChar = this.World.Character(100, 100);
        playerChar.Name = "Caster";
        playerChar.LearnedSkills.Add(new Model.SkillEntry { Id = Guid.NewGuid(), Skill = skill });
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        this.Player.Account = new Model.Account { Id = Guid.NewGuid() };
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        Assert.That(await this.Player.EnterWorldAsync(playerChar).ConfigureAwait(false), Is.True);
        this.Player.Attributes![Stats.CurrentMana] = 100f;
        this.Player.Attributes[Stats.IsFrozen] = 0f;
        this.Player.Attributes[Stats.IsStunned] = 0f;

        var memberChar = this.World.Character(98, 100);
        memberChar.Name = "Ally";
        var (member, _) = await this.World.EnterAsync(memberChar).ConfigureAwait(false);
        await using var disposeMember = member.ConfigureAwait(false);
        member.Attributes![Stats.IsFrozen] = 0f;
        member.Attributes[Stats.IsStunned] = 0f;
        this.World.PartyManager.CreateParty(this.Player, member);

        var handler = new TeleportTargetHandlerPlugIn();

        // Safezone tile must be rejected by TeleportTarget.IsValidOn(allowSafezone: false).
        this.World.FirstMap.Terrain.SafezoneMap[103, 100] = true;
        var blockedPacket = new byte[TeleportPacket.Length];
        blockedPacket[0] = 0xC3;
        blockedPacket[1] = (byte)blockedPacket.Length;
        blockedPacket[2] = TeleportPacket.Code;
        var blocked = new TeleportPacket(blockedPacket) { TargetId = member.Id, TeleportTargetX = 103, TeleportTargetY = 100 };
        _ = blocked;
        await handler.HandlePacketAsync(this.Player, blockedPacket).ConfigureAwait(false);
        Assert.That(member.Position, Is.EqualTo(new Point(98, 100)));

        // Valid walkable non-safezone tile succeeds.
        this.World.FirstMap.Terrain.SafezoneMap[103, 100] = false;
        this.World.FirstMap.Terrain.WalkMap[103, 100] = true;
        var validPacket = new byte[TeleportPacket.Length];
        validPacket[0] = 0xC3;
        validPacket[1] = (byte)validPacket.Length;
        validPacket[2] = TeleportPacket.Code;
        var valid = new TeleportPacket(validPacket) { TargetId = member.Id, TeleportTargetX = 103, TeleportTargetY = 100 };
        _ = valid;
        await handler.HandlePacketAsync(this.Player, validPacket).ConfigureAwait(false);
        Assert.That(
            member.Position,
            Is.EqualTo(new Point(103, 100)),
            $"skill={this.Player.SkillList?.GetSkill((ushort)TeleportAllySkill) is not null}, obj={this.Player.CurrentMap?.GetObject(member.Id)?.GetType().Name}, party={this.Player.Party is not null && this.Player.Party == member.Party}, pPos={this.Player.Position}, mPos={member.Position}, pAlive={this.Player.IsAlive}, mAlive={member.IsAlive}, mSafe={member.IsInSafezone}, mana={this.Player.Attributes[Stats.CurrentMana]}, pkt={Convert.ToHexString(validPacket)}");
    }
}