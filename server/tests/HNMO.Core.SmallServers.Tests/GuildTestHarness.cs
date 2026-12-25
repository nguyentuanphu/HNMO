// <copyright file="GuildTestHarness.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Collections.Generic;
using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>A guild server with a stand-in for the database.</summary>
internal sealed class GuildTestHarness
{
    public GuildTestHarness()
    {
        var publisherMock = new Mock<IGuildChangePublisher>();
        publisherMock
            .Setup(p => p.AssignGuildToPlayerAsync(It.IsAny<byte>(), It.IsAny<string>(), It.IsAny<GuildMemberStatus>()))
            .Callback<byte, string, GuildMemberStatus>((srv, name, st) => this.AssignedEvents.Add((srv, name, st.GuildId, st.Position)))
            .Returns(ValueTask.CompletedTask);
        publisherMock
            .Setup(p => p.GuildPlayerKickedAsync(It.IsAny<string>()))
            .Callback<string>(name => this.KickedPlayers.Add(name))
            .Returns(ValueTask.CompletedTask);
        publisherMock
            .Setup(p => p.GuildDeletedAsync(It.IsAny<uint>()))
            .Callback<uint>(id => this.EventTimeline.Add($"GuildDeleted({id})"))
            .Returns(ValueTask.CompletedTask);
        publisherMock
            .Setup(p => p.AllianceCreatedAsync(It.IsAny<uint>(), It.IsAny<uint>()))
            .Callback<uint, uint>((m, t) => this.EventTimeline.Add($"AllianceCreated({m}, {t})"))
            .Returns(ValueTask.CompletedTask);
        publisherMock
            .Setup(p => p.AllianceDisbandedAsync(It.IsAny<uint>(), It.IsAny<uint>()))
            .Callback<uint, uint>((m, t) => this.EventTimeline.Add($"AllianceDisbanded({m}, {t})"))
            .Returns(ValueTask.CompletedTask);
        publisherMock
            .Setup(p => p.GuildHostilityChangedAsync(
                It.IsAny<uint>(),
                It.IsAny<IReadOnlyList<uint>>(),
                It.IsAny<uint>(),
                It.IsAny<IReadOnlyList<uint>>(),
                It.IsAny<bool>()))
            .Callback<uint, IReadOnlyList<uint>, uint, IReadOnlyList<uint>, bool>((a, ga, b, gb, created) =>
            {
                this.HostilityEvents.Add((a, ga, b, gb, created));
                this.EventTimeline.Add($"Hostility({a}, {b}, {created})");
            })
            .Returns(ValueTask.CompletedTask);

        var persistenceMock = new Mock<IPersistenceContextProvider>();
        persistenceMock.Setup(p => p.CreateNewGuildContext()).Returns(() =>
        {
            this.CreatedContextCount++;
            return this.BuildGuildContextMock();
        });

        this.Sut = new GuildServer(publisherMock.Object, persistenceMock.Object, NullLogger<GuildServer>.Instance);
    }

    public GuildServer Sut { get; }

    public Dictionary<Guid, TestableGuild> Guilds { get; } = [];

    public Dictionary<Guid, DataModel.Entities.GuildMember> Members { get; } = [];

    public Dictionary<Guid, string> CharacterNames { get; } = [];

    public List<(byte ServerId, string CharacterName, uint GuildId, GuildPosition Position)> AssignedEvents { get; } = [];

    public List<string> KickedPlayers { get; } = [];

    public List<string> EventTimeline { get; } = [];

    public List<(uint A, IReadOnlyList<uint> GroupA, uint B, IReadOnlyList<uint> GroupB, bool Created)> HostilityEvents { get; } = [];

    public int CreatedContextCount { get; set; }

    public int AllianceQueryCount { get; set; }

    /// <summary>Gets or sets what every save waits for.</summary>
    public Task SavesMayGoOn { get; set; } = Task.CompletedTask;

    /// <summary>Gets or sets the number of saves which work until one fails.</summary>
    public int? GoodSaves { get; set; }

    public int DisposedContextCount { get; set; }

    public int SaveCallCount { get; set; }

    public bool NextSaveResult { get; set; } = true;

    public DataModel.Entities.Guild SeedDbGuild(string guildName, string masterName, out Guid masterCharacterId)
    {
        masterCharacterId = Guid.NewGuid();
        this.CharacterNames[masterCharacterId] = masterName;
        var guild = new TestableGuild { Name = guildName, Logo = new byte[32] };
        var master = new TestableGuildMember(masterCharacterId)
        {
            GuildId = guild.Id,
            Status = GuildPosition.GuildMaster,
        };
        guild.Members.Add(master);
        this.Guilds[guild.Id] = guild;
        this.Members[masterCharacterId] = master;
        return guild;
    }

    private IGuildServerContext BuildGuildContextMock()
    {
        var ctx = new Mock<IGuildServerContext>();
        ctx.Setup(c => c.Dispose()).Callback(() => this.DisposedContextCount++);
        ctx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                await this.SavesMayGoOn;
                this.SaveCallCount++;
                var outcome = this.NextSaveResult && this.GoodSaves-- is not 0;
                this.NextSaveResult = true;
                return outcome;
            });
        ctx.Setup(c => c.CreateNew<DataModel.Entities.Guild>(It.IsAny<object?[]>()))
            .Returns(() =>
            {
                var g = new TestableGuild();
                this.Guilds[g.Id] = g;
                return g;
            });
        ctx.Setup(c => c.CreateNew<DataModel.Entities.GuildMember>(It.IsAny<object?[]>()))
            .Returns<object?[]>(args =>
            {
                var charId = args is { Length: > 0 } && args[0] is Guid g ? g : Guid.NewGuid();
                var m = new TestableGuildMember(charId);
                this.Members[charId] = m;
                return m;
            });
        ctx.Setup(c => c.GetByIdAsync<DataModel.Entities.Guild>(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => this.Guilds.TryGetValue(id, out var g) ? g : null);
        ctx.Setup(c => c.GetByIdAsync<DataModel.Entities.GuildMember>(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => this.Members.TryGetValue(id, out var m) ? m : null);
        ctx.Setup(c => c.DeleteAsync(It.IsAny<DataModel.Entities.Guild>()))
            .Returns<DataModel.Entities.Guild>(g =>
            {
                this.Guilds.Remove(g.Id);
                return ValueTask.FromResult(true);
            });
        ctx.Setup(c => c.DeleteAsync(It.IsAny<DataModel.Entities.GuildMember>()))
            .Returns<DataModel.Entities.GuildMember>(m =>
            {
                this.Members.Remove(m.Id);
                return ValueTask.FromResult(true);
            });
        ctx.Setup(c => c.GetMemberNamesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns<Guid, CancellationToken>((guildId, _) =>
            {
                var dict = new Dictionary<Guid, string>();
                if (this.Guilds.TryGetValue(guildId, out var g))
                {
                    foreach (var m in g.Members)
                    {
                        if (this.CharacterNames.TryGetValue(m.Id, out var n))
                        {
                            dict[m.Id] = n;
                        }
                    }
                }

                return ValueTask.FromResult<IReadOnlyDictionary<Guid, string>>(dict);
            });
        ctx.Setup(c => c.GuildWithNameExistsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>((name, _) => ValueTask.FromResult(this.Guilds.Values.Any(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase))));
        ctx.Setup(c => c.GetPersistentGuildIdByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>((name, _) =>
            {
                var match = this.Guilds.Values.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));
                return ValueTask.FromResult(match?.Id);
            });
        ctx.Setup(c => c.GetPersistentGuildNamesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Returns<IReadOnlyCollection<Guid>, CancellationToken>((ids, _) =>
            {
                var dict = new Dictionary<Guid, string>();
                foreach (var id in ids)
                {
                    if (this.Guilds.TryGetValue(id, out var g) && g.Name is not null)
                    {
                        dict[id] = g.Name;
                    }
                }

                return ValueTask.FromResult<IReadOnlyDictionary<Guid, string>>(dict);
            });
        ctx.Setup(c => c.GetAlliancesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns<Guid, CancellationToken>((masterGuid, _) =>
            {
                this.AllianceQueryCount++;
                IEnumerable<DataModel.Entities.Guild> list = this.Guilds.Values
                    .Where(g => (g.AllianceGuild as DataModel.Entities.Guild)?.Id == masterGuid)
                    .Cast<DataModel.Entities.Guild>()
                    .ToList();
                return ValueTask.FromResult(list);
            });
        return ctx.Object;
    }
}
