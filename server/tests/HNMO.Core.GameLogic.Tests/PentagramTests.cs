// <copyright file="PentagramTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the pentagram slot and the stored text of its Errtels.
/// </summary>
[TestFixture]
internal class PentagramTests
{
    [TestCase(RealmKind.SeasonSix, false)]
    [TestCase(RealmKind.SeasonNine, true)]
    [TestCase(RealmKind.Arena, false)]
    [TestCase(RealmKind.Classic, false)]
    public void OnlySeasonNineHasPentagrams(RealmKind realm, bool expected)
    {
        Assert.That(PentagramSlotRules.Accepts(realm, 12, 200), Is.EqualTo(expected));
        Assert.That(PentagramSlotRules.Accepts(realm, 12, 214), Is.EqualTo(expected));
    }

    [TestCase(12, 199)]
    [TestCase(12, 215)]
    [TestCase(11, 200)]
    [TestCase(13, 200)]
    public void OtherItemsAreNoPentagrams(int group, int number)
    {
        Assert.That(PentagramSlotRules.Accepts(RealmKind.SeasonNine, group, number), Is.False);
    }

    [TestCase(-5, 1)]
    [TestCase(-1, 1)]
    [TestCase(0, 2)]
    [TestCase(1, 3)]
    [TestCase(3, 5)]
    [TestCase(9, 5)]
    public void GradeOpensSlots(int grade, int expected)
    {
        Assert.That(ErrtelSlotText.GetUsableSlotCount(grade), Is.EqualTo(expected));
    }

    [Test]
    public void ReadsEverySlot()
    {
        var slots = ErrtelSlotText.Parse("221=3=0:4,2:10||-7=0=|9=255=1:1");

        Assert.That(slots, Has.Count.EqualTo(5));
        AssertSlot(slots[0], 221, 3, new(0, 4), new(2, 10));
        Assert.That(slots[1], Is.Null);
        AssertSlot(slots[2], -7, 0);
        AssertSlot(slots[3], 9, 255, new ErrtelOption(1, 1));
        Assert.That(slots[4], Is.Null);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("||||")]
    [TestCase("1=2")]
    [TestCase("1=2=3:4=5")]
    [TestCase("x=2=3:4")]
    [TestCase("32768=2=3:4")]
    [TestCase("1=256=3:4")]
    [TestCase("1=-1=3:4")]
    [TestCase("|||||1=2=3:4")]
    public void UnreadableSlotsAreEmpty(string? text)
    {
        Assert.That(ErrtelSlotText.Parse(text), Is.EqualTo(new ErrtelSlot?[5]));
    }

    [Test]
    public void UnreadableOptionsAreLeftOutAndRepeatedOnesKept()
    {
        var slots = ErrtelSlotText.Parse("1=2=,3:4,,x:1,5,6:7:8,2:y,3:11,1:-1,1:256,3:255,3:4");

        AssertSlot(slots[0], 1, 2, new(3, 4), new(3, 10), new(3, 10), new(3, 4));
    }

    [Test]
    public void WritesAllFiveSlots()
    {
        var slot = new ErrtelSlot(221, 3, [new(0, 4), new(2, 12), new(1, -1)]);

        Assert.That(ErrtelSlotText.Format([null, slot]), Is.EqualTo("|221=3=0:4,2:10,1:0|||"));
        Assert.That(ErrtelSlotText.Format([new(5, 1, [])]), Is.EqualTo("5=1=||||"));
    }

    [Test]
    public void WritesNothingWhenEverySlotIsEmpty()
    {
        Assert.That(ErrtelSlotText.Format([]), Is.Null);
        Assert.That(ErrtelSlotText.Format([null, null, null, null, null]), Is.Null);
    }

    [Test]
    public void WhatIsWrittenCanBeReadInAnyCulture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        var custom = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
        custom.NumberFormat.NegativeSign = "~";
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = custom;
            var input = new Random(10);
            for (var round = 0; round < 5000; round++)
            {
                var slots = Enumerable.Range(0, 5).Select(_ => input.Next(3) == 0 ? null : RandomSlot(input)).ToArray();
                var read = ErrtelSlotText.Parse(ErrtelSlotText.Format(slots));
                for (var i = 0; i < slots.Length; i++)
                {
                    if (slots[i] is { } expected)
                    {
                        AssertSlot(read[i], expected.ItemNumber, expected.Element, [.. expected.Options]);
                    }
                    else
                    {
                        Assert.That(read[i], Is.Null);
                    }
                }
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Test]
    public void AnyTextCanBeRead()
    {
        const string Alphabet = "0123456789=|:,- x";
        var input = new Random(11);
        for (var round = 0; round < 20_000; round++)
        {
            var text = string.Concat(Enumerable.Range(0, input.Next(30)).Select(_ => Alphabet[input.Next(Alphabet.Length)]));
            var slots = ErrtelSlotText.Parse(text);

            Assert.That(slots, Has.Count.EqualTo(5), text);
            Assert.That(slots.OfType<ErrtelSlot>().SelectMany(slot => slot.Options).All(option => option.Level is >= 0 and <= 10), Is.True, text);
        }
    }

    private static ErrtelSlot RandomSlot(Random input)
    {
        var options = Enumerable.Range(0, input.Next(6)).Select(_ => new ErrtelOption(input.Next(256), input.Next(11)));
        return new ErrtelSlot((short)input.Next(short.MinValue, short.MaxValue + 1), (byte)input.Next(256), options.ToArray());
    }

    private static void AssertSlot(ErrtelSlot? slot, short number, byte element, params ErrtelOption[] options)
    {
        Assert.That(slot, Is.Not.Null);
        Assert.That((slot!.ItemNumber, slot.Element), Is.EqualTo((number, element)));
        Assert.That(slot.Options, Is.EqualTo(options));
    }
}
