// <copyright file="BotStartupProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>
/// Describes the state a freshly generated bot character is born into: its start level, its seeded
/// reset history and the upgrade level of its starter equipment. The <see cref="BotGenerator"/> asks
/// the chosen profile for these values instead of deciding itself, so adding a new kind of bot
/// population (e.g. a mid-level one between the veteran and the fresh extremes) means adding one
/// class - the generator does not change.
/// </summary>
internal abstract class BotStartupProfile
{
    private const byte FreshStarterItemLevel = 0;

    /// <summary>
    /// Gets the lowest level a character of this profile may be generated with.
    /// </summary>
    public abstract int MinLevel { get; }

    /// <summary>
    /// Gets the highest level a character of this profile may be generated with.
    /// </summary>
    public abstract int MaxLevel { get; }

    /// <summary>
    /// Gets the upgrade level of the starter gear a character of this profile is equipped with.
    /// </summary>
    public abstract byte StarterItemLevel { get; }

    /// <summary>
    /// Gets a value indicating whether a character of this profile is equipped with a starter
    /// armor set. Fresh characters start like a regular player's new character - weapon only,
    /// no armor - while veterans start with a basic set so they can survive the maps their
    /// start level puts them on.
    /// </summary>
    public abstract bool EquipStarterArmor { get; }

    /// <summary>
    /// Gets a value indicating whether newly created bots using this profile should receive
    /// gear and starting map placement scaled to their chosen level and reset count.
    /// </summary>
    public virtual bool UseScaledGearAndMap => false;

    /// <summary>
    /// Creates the startup profile corresponding to the <see cref="BotConfiguration.StartAsFreshCharacters"/>
    /// flag of the bot feature.
    /// </summary>
    /// <param name="startAsFreshCharacters">Whether newly generated bots should start as fresh characters.</param>
    /// <returns>The profile to generate the bot population with.</returns>
    public static BotStartupProfile For(bool startAsFreshCharacters)
        => startAsFreshCharacters ? new FreshStartupProfile() : new VeteranStartupProfile();

    /// <summary>
    /// Creates the startup profile corresponding to the <see cref="BotConfiguration.StartAsFreshCharacters"/>
    /// flag and optional level/reset range overrides on <paramref name="configuration"/>.
    /// When no custom range is configured, returns the exact default profile for <paramref name="startAsFreshCharacters"/>.
    /// </summary>
    /// <param name="startAsFreshCharacters">Whether newly generated bots should start as fresh characters.</param>
    /// <param name="configuration">Optional bot configuration holding level/reset range overrides.</param>
    /// <returns>The profile to generate the bot population with.</returns>
    public static BotStartupProfile For(bool startAsFreshCharacters, BotConfiguration? configuration)
    {
        var baseProfile = For(startAsFreshCharacters);
        return configuration is not null && configuration.HasCustomStartRange()
            ? new RangedStartupProfile(baseProfile, configuration)
            : baseProfile;
    }

    /// <summary>
    /// Resolves the effective <c>(MinLevel, MaxLevel)</c> bounds for this profile against the season's maximum level.
    /// </summary>
    /// <param name="maxSeasonLevel">The season's maximum character level.</param>
    /// <returns>The clamped level bounds.</returns>
    public virtual (int Min, int Max) ResolveLevelRange(int maxSeasonLevel)
    {
        var maxLevel = Math.Min(this.MaxLevel, Math.Max(1, maxSeasonLevel));
        var minLevel = Math.Clamp(this.MinLevel, 1, maxLevel);
        return (minLevel, maxLevel);
    }

    /// <summary>
    /// Rolls the character's start level.
    /// </summary>
    /// <param name="minLevel">The lowest generated level (inclusive).</param>
    /// <param name="maxLevel">The highest generated level (inclusive).</param>
    /// <returns>The character's start level.</returns>
    public abstract int GetStartLevel(int minLevel, int maxLevel);

    /// <summary>
    /// Determines the seeded reset history of the character (see <see cref="BotGenerator"/> for why
    /// existing populations are seeded with a believable reset history on reset servers).
    /// </summary>
    /// <param name="maxSeededResets">The highest number of resets a generated character may seed; 0 disables seeding.</param>
    /// <returns>The number of resets the character starts with.</returns>
    public abstract int GetSeededResets(int maxSeededResets);

    /// <summary>
    /// Generates bots as fresh level-1 characters: the way a regular player's newly created
    /// character looks. Level 1, no reset history and level-0 starter equipment; everything else
    /// (level-up points, skills, class evolution) follows from that state in <see cref="BotGenerator"/>.
    /// </summary>
    private sealed class FreshStartupProfile : BotStartupProfile
    {
        /// <inheritdoc />
        public override int MinLevel => 1;

        /// <inheritdoc />
        public override int MaxLevel => 1;

        /// <inheritdoc />
        public override byte StarterItemLevel => FreshStarterItemLevel;

        /// <inheritdoc />
        public override bool EquipStarterArmor => false;

        /// <inheritdoc />
        public override int GetStartLevel(int minLevel, int maxLevel)
        {
            // A fresh character is always level 1, regardless of the veteran-level bounds.
            return 1;
        }

        /// <inheritdoc />
        public override int GetSeededResets(int maxSeededResets)
        {
            // A fresh character has no history.
            return 0;
        }
    }

    /// <summary>
    /// Generates bots as believable veterans, the way the population has always been generated:
    /// a random start level skewed towards the low/mid range and, on reset servers, a random
    /// reset history so visitors meet a realistic mix of characters.
    /// </summary>
    private sealed class VeteranStartupProfile : BotStartupProfile
    {
        /// <summary>The lowest generated level.</summary>
        private const int VeteranMinLevel = 10;

        /// <summary>
        /// The highest generated level. High enough that the upper maps (Tarkan, Aida, Kanturu, ...) get a
        /// resident bot population and that some bots start beyond the class evolution level
        /// (<see cref="BotProgression.ClassEvolutionLevel"/>) - those are created as their second-generation
        /// class right away, like a player who did the class quest long ago.
        /// </summary>
        private const int VeteranMaxLevel = 250;

        /// <summary>
        /// Skew of the level distribution: values above 1 make low and mid levels more common than high
        /// ones, like a real server's population pyramid (an even spread would feel top-heavy).
        /// </summary>
        private const double LevelSkew = 1.6;

        /// <summary>Upgrade level (+6) of the starter gear, giving fresh bots a survival buffer until they can warp.</summary>
        private const byte VeteranStarterItemLevel = 6;

        /// <inheritdoc />
        public override int MinLevel => VeteranMinLevel;

        /// <inheritdoc />
        public override int MaxLevel => VeteranMaxLevel;

        /// <inheritdoc />
        public override byte StarterItemLevel => VeteranStarterItemLevel;

        /// <inheritdoc />
        public override bool EquipStarterArmor => true;

        /// <inheritdoc />
        public override int GetStartLevel(int minLevel, int maxLevel)
        {
            return minLevel + (int)((maxLevel - minLevel) * Math.Pow(Rand.NextInt(0, 1001) / 1000.0, LevelSkew));
        }

        /// <inheritdoc />
        public override int GetSeededResets(int maxSeededResets)
        {
            return maxSeededResets > 0 ? Rand.NextInt(0, maxSeededResets + 1) : 0;
        }
    }

    /// <summary>
    /// Picks a seeded reset count honoring whether resets are enabled and whether a positive limit is set.
    /// </summary>
    /// <param name="maxSeasonResets">The season's positive reset limit, or <c>null</c> when unlimited.</param>
    /// <param name="resetsEnabled">Whether the reset feature is enabled on this season.</param>
    /// <returns>The seeded reset count.</returns>
    public virtual int GetSeededResets(int? maxSeasonResets, bool resetsEnabled)
        => resetsEnabled && maxSeasonResets is { } limit && limit > 0 ? this.GetSeededResets(limit) : 0;

    /// <summary>
    /// Decorates a base startup profile with explicit level and/or reset ranges from <see cref="BotConfiguration"/>.
    /// Fields left <c>null</c> fall back to the wrapped profile's behavior.
    /// </summary>
    private sealed class RangedStartupProfile : BotStartupProfile
    {
        private readonly BotStartupProfile _inner;
        private readonly BotConfiguration _configuration;

        public RangedStartupProfile(BotStartupProfile inner, BotConfiguration configuration)
        {
            this._inner = inner;
            this._configuration = configuration;
        }

        /// <inheritdoc />
        public override int MinLevel => this._configuration.MinLevel ?? this._inner.MinLevel;

        /// <inheritdoc />
        public override int MaxLevel => this._configuration.MaxLevel ?? this._inner.MaxLevel;

        /// <inheritdoc />
        public override byte StarterItemLevel => this._inner.StarterItemLevel;

        /// <inheritdoc />
        public override bool EquipStarterArmor => this._inner.EquipStarterArmor;

        /// <inheritdoc />
        public override bool UseScaledGearAndMap => true;

        /// <inheritdoc />
        public override (int Min, int Max) ResolveLevelRange(int maxSeasonLevel)
            => this._configuration.GetEffectiveLevelRange(maxSeasonLevel, this._inner.MinLevel, this._inner.MaxLevel)
               ?? this._inner.ResolveLevelRange(maxSeasonLevel);

        /// <inheritdoc />
        public override int GetStartLevel(int minLevel, int maxLevel)
        {
            if (this._configuration.MinLevel is null && this._configuration.MaxLevel is null)
            {
                return this._inner.GetStartLevel(minLevel, maxLevel);
            }

            if (minLevel >= maxLevel)
            {
                return Math.Max(1, minLevel);
            }

            return Rand.NextInt(minLevel, maxLevel + 1);
        }

        /// <inheritdoc />
        public override int GetSeededResets(int maxSeededResets)
            => this.GetSeededResets(maxSeededResets > 0 ? maxSeededResets : null, resetsEnabled: maxSeededResets > 0);

        /// <inheritdoc />
        public override int GetSeededResets(int? maxSeasonResets, bool resetsEnabled)
        {
            if (this._configuration.GetEffectiveResetRange(maxSeasonResets, resetsEnabled) is not { } range)
            {
                return base.GetSeededResets(maxSeasonResets, resetsEnabled);
            }

            return range.Min >= range.Max ? range.Min : Rand.NextInt(range.Min, range.Max + 1);
        }
    }
}