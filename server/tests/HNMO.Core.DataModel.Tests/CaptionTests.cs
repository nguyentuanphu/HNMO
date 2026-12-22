// <copyright file="CaptionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.DataModel.Tests.Properties;
using Resources = HNMO.DataModel.Properties.Resources;

/// <summary>
/// Tests captions, cultures and errors. The texts of the resources belong only to these tests.
/// </summary>
[TestFixture]
internal class CaptionTests
{
    private static readonly CultureInfo English = new("en");

    private static readonly CultureInfo Vietnamese = new("vi");

    /// <summary>The kinds with captions.</summary>
    private enum SampleKind
    {
        FirstKind,
        SecondKind,
    }

    /// <summary>Values which can be combined.</summary>
    [Flags]
    private enum SampleFlags
    {
        FirstFlag = 1,
        OtherFlag = 2,
    }

    /// <summary>
    /// DM-055. The caption of the settings is a text. The plural of the vector needs a text which is missing.
    /// </summary>
    [Test]
    public void CaptionsWithoutTextsComeFromTheNames()
    {
        Assert.That(typeof(AreaSkillSettings).GetTypeCaption(English), Is.EqualTo("Area Skill Settings"));
        Assert.That(typeof(ExitGate).GetPropertyCaption("X1", English), Is.EqualTo("X1"));
        Assert.That(typeof(AreaSkillSettings).GetTypeDescription(English), Is.Empty);
        Assert.That(typeof(ExitGate).GetPropertyDescription("X1", English), Is.Empty);
        Assert.That(ModelResourceProvider.GetEnumCaption(typeof(CharacterPose), CharacterPose.Leaning, English), Is.EqualTo("Leaning"));
        Assert.That(MiniGameType.DevilSquare.GetEnumCaption(English), Is.EqualTo("DevilSquare"), "The words of an enum value stay together.");
    }

    /// <summary>
    /// DM-056.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="expected">The expected caption.</param>
    [TestCase("FooBar", "Foo Bar")]
    [TestCase("MonsterDefinition", "Monster")]
    [TestCase("MonsterDefinitions", "Monsters")]
    [TestCase("PowerUpDefinitionValue", "Power Up Value")]
    [TestCase("CastleSiegeNpcDefinition", "Castle Siege Npc")]
    [TestCase("ServerID", "Server ID")]
    [TestCase("X1", "X1")]
    [TestCase("ABCd", "ABCd")]
    [TestCase("Part2Name", "Part2Name")]
    [TestCase("aBcD", "a Bc D")]
    [TestCase("Definition", "Definition")]
    [TestCase("ADefinition", "ADefinition")]
    [TestCase("WCoinC", "WCoin C")]
    public void NamesAreSeparatedIntoWords(string name, string expected)
    {
        Assert.That(typeof(Account).GetPropertyCaption(name, English), Is.EqualTo(expected));
    }

    [Test]
    public void TextsAreTakenForTheCulture()
    {
        Assert.That(typeof(SampleDefinition).GetTypeCaption(English), Is.EqualTo("Caption of the sample"));
        Assert.That(typeof(SampleDefinition).GetTypeCaption(Vietnamese), Is.EqualTo("Tên của mẫu"));
        Assert.That(typeof(SampleDefinition).GetTypeCaption(new("vi-VN")), Is.EqualTo("Tên của mẫu"));
        Assert.That(typeof(SampleDefinition).GetPluralizedTypeCaption(Vietnamese), Is.EqualTo("Tên của các mẫu"));
        Assert.That(typeof(SampleDefinition).GetTypeDescription(Vietnamese), Is.EqualTo("Mô tả của mẫu"));
        Assert.That(typeof(SampleDefinition).GetPropertyCaption("Size", Vietnamese), Is.EqualTo("Tên của kích thước"));
        Assert.That(typeof(SampleDefinition).GetPropertyDescription("Size", Vietnamese), Is.EqualTo("Mô tả của kích thước"));
        Assert.That(typeof(SampleDefinition).GetPropertyCaption("Other", Vietnamese), Is.EqualTo("Other"));
    }

    /// <summary>The culture of the user interface counts, not the current culture.</summary>
    [Test]
    [SetCulture("en-US")]
    [SetUICulture("vi-VN")]
    public void MissingCultureIsThatOfTheUserInterface()
    {
        Assert.That(ModelResourceProvider.GetTypeCaption<SampleDefinition>(), Is.EqualTo("Tên của mẫu"));
        Assert.That(typeof(SampleDefinition).GetTypeCaption(), Is.EqualTo("Tên của mẫu"));
        Assert.That(ModelResourceProvider.GetPluralizedTypeCaption<SampleDefinition>(), Is.EqualTo("Tên của các mẫu"));
        Assert.That(ModelResourceProvider.GetTypeDescription<SampleDefinition>(), Is.EqualTo("Mô tả của mẫu"));
        Assert.That(ModelResourceProvider.GetPropertyCaption<SampleDefinition>("Size"), Is.EqualTo("Tên của kích thước"));
        Assert.That(ModelResourceProvider.GetPropertyDescription<SampleDefinition>("Size"), Is.EqualTo("Mô tả của kích thước"));
        Assert.That(SampleKind.FirstKind.GetEnumCaption(), Is.EqualTo("Tên của loại một"));
    }

    /// <summary>A given culture counts more than the culture of the user interface.</summary>
    [Test]
    [SetUICulture("vi-VN")]
    public void GivenCultureIsTaken()
    {
        Assert.That(ModelResourceProvider.GetTypeCaption<SampleDefinition>(English), Is.EqualTo("Caption of the sample"));
        Assert.That(ModelResourceProvider.GetPluralizedTypeCaption<SampleDefinition>(English), Is.EqualTo("Caption of the samples"));
        Assert.That(ModelResourceProvider.GetTypeDescription<SampleDefinition>(English), Is.EqualTo("Description of the sample"));
        Assert.That(ModelResourceProvider.GetPropertyCaption<SampleDefinition>("Size", English), Is.EqualTo("Caption of the size"));
        Assert.That(ModelResourceProvider.GetPropertyDescription<SampleDefinition>("Size", English), Is.EqualTo("Description of the size"));
        Assert.That(SampleKind.FirstKind.GetEnumCaption(English), Is.EqualTo("Caption of the first kind"));
    }

    /// <summary>The nearest class with a text counts. Without any text the caption comes from the class which was asked for.</summary>
    [Test]
    public void TextsAreInherited()
    {
        Assert.That(typeof(InheritedSample).GetTypeCaption(English), Is.EqualTo("Caption of the sample"));
        Assert.That(typeof(InheritedSample).GetPluralizedTypeCaption(English), Is.EqualTo("Caption of the samples"));
        Assert.That(typeof(InheritedSample).GetPropertyCaption("Size", English), Is.EqualTo("Caption of the inherited size"));
        Assert.That(typeof(InheritedSample).GetPropertyDescription("Size", English), Is.EqualTo("Description of the size"));
        Assert.That(typeof(InheritedGate).GetTypeCaption(English), Is.EqualTo("Inherited Gate"));
    }

    /// <summary>Without a plural text the caption comes from the name, not from the caption of the type. It is not made plural.</summary>
    [Test]
    public void MissingPluralIsMadeFromTheName()
    {
        Assert.That(typeof(SingleSampleDefinition).GetTypeCaption(English), Is.EqualTo("Caption without a plural"));
        Assert.That(typeof(SingleSampleDefinition).GetPluralizedTypeCaption(English), Is.EqualTo("Single Sample"));
    }

    /// <summary>
    /// An empty text is taken, only missing ones are skipped. An empty text without a translation also counts for the other languages.
    /// </summary>
    [Test]
    public void EmptyTextsAreTexts()
    {
        Assert.That(typeof(SampleDefinition).GetPropertyCaption("Blank", English), Is.Empty);
        Assert.That(typeof(SampleDefinition).GetPropertyCaption("Blank", Vietnamese), Is.Empty);
    }

    [Test]
    public void EnumsHaveCaptions()
    {
        Assert.That(SampleKind.FirstKind.GetEnumCaption(English), Is.EqualTo("Caption of the first kind"));
        Assert.That(ModelResourceProvider.GetEnumCaption(typeof(SampleKind), SampleKind.FirstKind, Vietnamese), Is.EqualTo("Tên của loại một"));
        Assert.That(SampleKind.SecondKind.GetEnumCaption(Vietnamese), Is.EqualTo("SecondKind"));
        Assert.That(((SampleKind)99).GetEnumCaption(English), Is.EqualTo("99"));
        Assert.That((SampleFlags.FirstFlag | SampleFlags.OtherFlag).GetEnumCaption(English), Is.EqualTo("FirstFlag, OtherFlag"));
    }

    /// <summary>DM-057 for the names of the days.</summary>
    [Test]
    public void DaysHaveNames()
    {
        string[] english = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
        string[] vietnamese = ["Chủ nhật", "Thứ hai", "Thứ ba", "Thứ tư", "Thứ năm", "Thứ sáu", "Thứ bảy"];
        using (CultureHelper.SetTemporaryCulture(English))
        {
            Assert.That(Enum.GetValues<DayOfWeek>().Select(CultureHelper.GetDayName), Is.EqualTo(english));
        }

        using (CultureHelper.SetTemporaryCulture(Vietnamese))
        {
            Assert.That(Enum.GetValues<DayOfWeek>().Select(CultureHelper.GetDayName), Is.EqualTo(vietnamese));
        }
    }

    /// <summary>The name follows the user interface. The text counts more than the name which the culture has.</summary>
    [Test]
    [SetCulture("en-US")]
    [SetUICulture("en-US")]
    public void TextOfADayComesFirst()
    {
        CultureInfo.CurrentUICulture = CreateCulture("vi");
        Assert.That(CultureHelper.GetDayName(DayOfWeek.Monday), Is.EqualTo("Thứ hai"));
    }

    /// <summary>
    /// Unconfirmed, but it follows from the rule that parents aren't asked and from the resource manager, which the days share with all other texts:
    /// A culture without own texts names the days itself, even if there are texts for its parent. No other test may use this culture:
    /// as soon as any text was read in it, the resource manager keeps the texts of the parent for it, and the names come from there.
    /// </summary>
    /// <param name="name">The name of the culture.</param>
    /// <param name="text">The text of the parent.</param>
    [TestCase("vi-001", "Chủ nhật")]
    [TestCase("fr-BE", "Sunday")]
    [SetCulture("en-US")]
    [SetUICulture("en-US")]
    public void CultureWithoutTextsNamesItsDays(string name, string text)
    {
        CultureInfo.CurrentUICulture = CreateCulture(name);
        Assert.That(CultureHelper.GetDayName(DayOfWeek.Sunday), Is.EqualTo("Day A"));

        Assert.That(Resources.TerrainSet, Is.Not.Empty);
        Assert.That(CultureHelper.GetDayName(DayOfWeek.Sunday), Is.EqualTo(text));
    }

    /// <summary>DM-057 for the cultures.</summary>
    [Test]
    [SetCulture("en-US")]
    [SetUICulture("fr-FR")]
    public void CulturesAreRestored()
    {
        using (CultureHelper.SetTemporaryCulture(Vietnamese))
        {
            Assert.That((CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture), Is.EqualTo((Vietnamese, Vietnamese)));
            using (CultureHelper.SetTemporaryCulture(English))
            {
                Assert.That((CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture), Is.EqualTo((English, English)));
            }

            Assert.That((CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture), Is.EqualTo((Vietnamese, Vietnamese)));
        }

        Assert.That((CultureInfo.CurrentCulture.Name, CultureInfo.CurrentUICulture.Name), Is.EqualTo(("en-US", "fr-FR")));
    }

    [Test]
    public void AvailableCulturesStartWithTheNeutralOne()
    {
        Assert.That(CultureHelper.GetAvailableCultures<ModelResources>().Select(x => x.Name), Is.EqualTo(new[] { "en", "vi" }));
        Assert.That(CultureHelper.GetAvailableCultures<ModelResources>().First().IsReadOnly, Is.True, "Nobody may change a culture which all callers share.");
        Assert.That(CultureHelper.GetAvailableCultures<ModelResources>(), Is.SameAs(CultureHelper.GetAvailableCultures<ModelResources>()));
    }

    /// <summary>DM-058.</summary>
    [Test]
    public void ErrorNamesPropertyAndParent()
    {
        const string message = "Property 'Inventory' of HeroChar is not initialized yet.";
        var parent = new Character { Name = "HeroChar" };

        Assert.That(Error.NotInitializedProperty(parent, "Inventory"), Is.TypeOf<InvalidOperationException>().And.Message.EqualTo(message));
        Assert.That(() => parent.ThrowNotInitializedProperty("Inventory"), Throws.InvalidOperationException.With.Message.EqualTo(message));
        Assert.That(() => parent.ThrowNotInitializedProperty(true, "Inventory"), Throws.InvalidOperationException.With.Message.EqualTo(message));
        Assert.That(() => parent.ThrowNotInitializedProperty(false, "Inventory"), Throws.Nothing);
        Assert.That(new Caller().Inventory.Message, Is.EqualTo("Property 'Inventory' of caller is not initialized yet."));
    }

    /// <summary>Creates a culture with own names of the days.</summary>
    private static CultureInfo CreateCulture(string name)
    {
        var result = new CultureInfo(name);
        result.DateTimeFormat.DayNames = ["Day A", "Day B", "Day C", "Day D", "Day E", "Day F", "Day G"];
        return result;
    }

    private class SampleDefinition;

    private class SingleSampleDefinition;

    private class InheritedSample : SampleDefinition;

    private class InheritedGate : ExitGate;

    private class Caller
    {
        public Exception Inventory => Error.NotInitializedProperty(this);

        /// <inheritdoc />
        public override string ToString() => "caller";
    }
}
