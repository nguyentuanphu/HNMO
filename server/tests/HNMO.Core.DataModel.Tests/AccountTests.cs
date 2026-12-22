// <copyright file="AccountTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>
/// Tests accounts, their grants, and the other entities with behaviour.
/// </summary>
[TestFixture]
internal class AccountTests
{
    private static readonly DateTime Now = new(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc);

    /// <summary>DM-039.</summary>
    /// <param name="seconds">The end of the grant, in seconds from now.</param>
    /// <param name="kind">The kind of the end.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase(null, DateTimeKind.Utc, true)]
    [TestCase(1, DateTimeKind.Utc, true)]
    [TestCase(0, DateTimeKind.Utc, false)]
    [TestCase(-1, DateTimeKind.Utc, false)]
    [TestCase(1, DateTimeKind.Unspecified, true)]
    [TestCase(0, DateTimeKind.Unspecified, false)]
    public void GrantEndsAtItsTime(int? seconds, DateTimeKind kind, bool expected)
    {
        var grant = new AccountAttributeGrant { ValidUntil = seconds is { } value ? DateTime.SpecifyKind(Now.AddSeconds(value), kind) : null };
        Assert.That(grant.IsValidAt(Now), Is.EqualTo(expected));
        Assert.That(grant.IsValidAt(DateTime.SpecifyKind(Now, DateTimeKind.Unspecified)), Is.EqualTo(expected));
    }

    /// <summary>
    /// The server may run in any time zone, so the zone is set for the test. Where that is not possible, the test needs a zone other than UTC.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void OnlyLocalTimesAreConverted()
    {
        var zone = Environment.GetEnvironmentVariable("TZ");
        try
        {
            Environment.SetEnvironmentVariable("TZ", "Asia/Ho_Chi_Minh");
            TimeZoneInfo.ClearCachedData();
            Assume.That(TimeZoneInfo.Local.GetUtcOffset(Now), Is.Not.EqualTo(TimeSpan.Zero));

            var local = Now.ToLocalTime();
            Assert.That(local, Is.Not.EqualTo(Now));
            Assert.That(new AccountAttributeGrant { ValidUntil = local.AddSeconds(1) }.IsValidAt(Now), Is.True);
            Assert.That(new AccountAttributeGrant { ValidUntil = local }.IsValidAt(Now), Is.False);
            Assert.That(new AccountAttributeGrant { ValidUntil = Now.AddSeconds(1) }.IsValidAt(local), Is.True);
            Assert.That(new AccountAttributeGrant { ValidUntil = Now }.IsValidAt(local), Is.False);
            var unspecified = DateTime.SpecifyKind(Now, DateTimeKind.Unspecified);
            Assert.That(new AccountAttributeGrant { ValidUntil = unspecified.AddSeconds(1) }.IsValidAt(Now), Is.True);
            Assert.That(new AccountAttributeGrant { ValidUntil = unspecified }.IsValidAt(Now), Is.False);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TZ", zone);
            TimeZoneInfo.ClearCachedData();
        }
    }

    /// <summary>The text does not say which culture the value follows, so the test only has a whole number. The culture is unconfirmed.</summary>
    [Test]
    public void GrantShowsItsEnd()
    {
        var attribute = new AttributeDefinition(Guid.NewGuid(), "Attribute A", null);
        var grant = new AccountAttributeGrant { Attribute = attribute, Value = 7 };
        Assert.That(grant.ToString(), Is.EqualTo($"{attribute}: 7"));
        grant.ValidUntil = Now;
        Assert.That(grant.ToString(), Is.EqualTo($"{attribute}: 7 (until 2026-12-21 10:00:00Z)"));
        Assert.That(new AccountAttributeGrant().ToString(), Is.EqualTo(": 0"));
    }

    [Test]
    public void AccountShowsItsLoginName()
    {
        Assert.That(new Account { LoginName = "account-a", EMail = "a@example.com" }.ToString(), Is.EqualTo("account-a"));
        Assert.That(new Account().ToString(), Is.Empty);
        Assert.That(new Account().RegistrationDate.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    [Test]
    public void GuildMemberTakesItsId()
    {
        var id = Guid.NewGuid();
        Assert.That(new GuildMember(id).Id, Is.EqualTo(id));
        Assert.That(new GuildMember().Id, Is.EqualTo(Guid.Empty));
    }

    [Test]
    public void AppearanceGivesItsItems()
    {
        var data = new TestAppearance();
        data.EquippedItems.Add(new() { ItemSlot = 7 });
        var changes = 0;
        IAppearanceData appearance = data;
        appearance.AppearanceChanged += (_, _) => changes++;

        Assert.That(appearance.EquippedItems, Is.SameAs(data.EquippedItems));
        data.CharacterClass = new CharacterClass();
        Assert.That(appearance.CharacterClass, Is.SameAs(data.CharacterClass));
        (data.Pose, data.CharacterStatus, data.FullAncientSetEquipped) = (CharacterPose.Leaning, CharacterStatus.GameMaster, true);
        Assert.That((appearance.Pose, appearance.CharacterStatus, appearance.FullAncientSetEquipped), Is.EqualTo((CharacterPose.Leaning, CharacterStatus.GameMaster, true)));
        Assert.That(changes, Is.Zero, "The text names no change which raises the event.");
    }

    private class TestAppearance : AppearanceData
    {
        public TestAppearance()
        {
            this.EquippedItems = [];
        }
    }
}
