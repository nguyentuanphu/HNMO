// <copyright file="MuRummyEngine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S6Events;

using HNMO.Interfaces;

/// <summary>Core 24-card Mu Rummy deck, hand, meld scoring, and state model.</summary>
public sealed class MuRummySession
{
    /// <summary>Gets or sets a value indicating whether a game is active.</summary>
    public bool Active { get; set; }

    /// <summary>Gets or sets the monotonic revision incremented on every accepted meld or discard.</summary>
    public int Rev { get; set; }

    /// <summary>Gets or sets the current score.</summary>
    public int Score { get; set; }

    /// <summary>Gets the remaining cards in the deck.</summary>
    public List<MuRummyCard> Deck { get; } = [];

    /// <summary>Gets the 5-slot hand (null = empty slot).</summary>
    public MuRummyCard?[] Hand { get; } = new MuRummyCard?[5];

    /// <summary>Starts a fresh 24-card game shuffled via <paramref name="random"/>.</summary>
    /// <param name="random">The randomizer.</param>
    public void Start(IRandomizer random)
    {
        ArgumentNullException.ThrowIfNull(random);
        this.Deck.Clear();
        for (var color = 1; color <= 3; color++)
        {
            for (var number = 1; number <= 8; number++)
            {
                this.Deck.Add(new MuRummyCard(color, number));
            }
        }

        for (var i = this.Deck.Count - 1; i > 0; i--)
        {
            var j = random.NextInt(0, i + 1);
            (this.Deck[i], this.Deck[j]) = (this.Deck[j], this.Deck[i]);
        }

        Array.Clear(this.Hand);
        this.RefillHand();
        this.Score = 0;
        this.Active = true;
        this.Rev++;
    }

    /// <summary>Evaluates a 3-card meld from hand slots.</summary>
    public bool TryMatch(IReadOnlyList<int> slots, out int points, out string error)
    {
        points = 0;
        error = string.Empty;
        if (!this.Active)
        {
            error = "notActive";
            return false;
        }

        if (slots.Count != 3 || slots.Distinct().Count() != 3 || slots.Any(s => s < 0 || s >= 5 || this.Hand[s] is null))
        {
            error = "invalidSlots";
            return false;
        }

        var cards = slots.Select(s => this.Hand[s]!.Value).OrderBy(c => c.Number).ToArray();
        points = ScoreMeld(cards[0], cards[1], cards[2]);
        if (points <= 0)
        {
            error = "invalidMeld";
            return false;
        }

        foreach (var s in slots)
        {
            this.Hand[s] = null;
        }

        this.Score += points;
        this.RefillHand();
        this.Rev++;
        return true;
    }

    /// <summary>Discards 1 card from <paramref name="slot"/> for 0 points and draws a replacement.</summary>
    public bool TryThrow(int slot, out string error)
    {
        error = string.Empty;
        if (!this.Active)
        {
            error = "notActive";
            return false;
        }

        if (slot < 0 || slot >= 5 || this.Hand[slot] is null)
        {
            error = "invalidSlot";
            return false;
        }

        this.Hand[slot] = null;
        this.RefillHand();
        this.Rev++;
        return true;
    }

    /// <summary>Scores a sorted 3-card meld, returning 0 if invalid.</summary>
    public static int ScoreMeld(MuRummyCard a, MuRummyCard b, MuRummyCard c)
    {
        var ordered = new[] { a, b, c }.OrderBy(x => x.Number).ToArray();
        (a, b, c) = (ordered[0], ordered[1], ordered[2]);

        // 3-of-a-kind with 3 distinct colors: number * 10 + 10
        if (a.Number == b.Number && b.Number == c.Number
            && a.Color != b.Color && b.Color != c.Color && a.Color != c.Color)
        {
            return (a.Number * 10) + 10;
        }

        // Consecutive run
        if (b.Number == a.Number + 1 && c.Number == b.Number + 1)
        {
            // Same color: firstNumber * 10 + 30; mixed color: firstNumber * 10
            return a.Color == b.Color && b.Color == c.Color
                ? (a.Number * 10) + 30
                : a.Number * 10;
        }

        return 0;
    }

    private void RefillHand()
    {
        for (var i = 0; i < this.Hand.Length && this.Deck.Count > 0; i++)
        {
            if (this.Hand[i] is null)
            {
                this.Hand[i] = this.Deck[^1];
                this.Deck.RemoveAt(this.Deck.Count - 1);
            }
        }
    }
}

/// <summary>A single Mu Rummy card (color 1..3, number 1..8).</summary>
/// <param name="Color">Card color (1..3).</param>
/// <param name="Number">Card number (1..8).</param>
public readonly record struct MuRummyCard(int Color, int Number);
