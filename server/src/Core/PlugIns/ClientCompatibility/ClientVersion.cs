// <copyright file="ClientVersion.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;

    /// <summary>
    /// Identifies a client protocol version and language tuple.
    /// Preserves legacy v1 operator strictness for <c>&gt;=</c> and <c>&lt;=</c> per spec v1.1 Q3.
    /// </summary>
    /// <param name="Season">The major season byte.</param>
    /// <param name="Episode">The minor episode byte.</param>
    /// <param name="Language">The client language.</param>
    public readonly record struct ClientVersion(byte Season, byte Episode, ClientLanguage Language) : IComparable<ClientVersion>
    {
        /// <summary>
        /// Gets the packed unsigned 16-bit version number <c>(Season &lt;&lt; 8) + Episode</c>.
        /// </summary>
        public int CombinedVersion => (this.Season << 8) + this.Episode;

        /// <summary>
        /// Evaluates whether <paramref name="left"/> compares strictly greater than <paramref name="right"/>.
        /// </summary>
        /// <param name="left">The left operand.</param>
        /// <param name="right">The right operand.</param>
        /// <returns><see langword="true"/> if strictly greater; otherwise <see langword="false"/>.</returns>
        public static bool operator >(ClientVersion left, ClientVersion right) => Compare(left, right) > 0;

        /// <summary>
        /// Evaluates whether <paramref name="left"/> compares strictly less than <paramref name="right"/>.
        /// </summary>
        /// <param name="left">The left operand.</param>
        /// <param name="right">The right operand.</param>
        /// <returns><see langword="true"/> if strictly less; otherwise <see langword="false"/>.</returns>
        public static bool operator <(ClientVersion left, ClientVersion right) => Compare(left, right) < 0;

        /// <summary>
        /// Legacy v1 parity operator (Q3): evaluates <c>Compare(left, right) &gt; 0</c>, returning <see langword="false"/> on equality.
        /// </summary>
        /// <param name="left">The left operand.</param>
        /// <param name="right">The right operand.</param>
        /// <returns><see langword="true"/> if strictly greater; otherwise <see langword="false"/>.</returns>
        public static bool operator >=(ClientVersion left, ClientVersion right) => Compare(left, right) > 0;

        /// <summary>
        /// Legacy v1 parity operator (Q3): evaluates <c>Compare(left, right) &lt; 0</c>, returning <see langword="false"/> on equality.
        /// </summary>
        /// <param name="left">The left operand.</param>
        /// <param name="right">The right operand.</param>
        /// <returns><see langword="true"/> if strictly less; otherwise <see langword="false"/>.</returns>
        public static bool operator <=(ClientVersion left, ClientVersion right) => Compare(left, right) < 0;

        /// <summary>
        /// Compares two client versions according to spec v1.1 §5.5.
        /// Returns <see cref="int.MinValue"/> when <paramref name="right"/> has a non-invariant language that differs from <paramref name="left"/>.
        /// </summary>
        /// <param name="left">The left version.</param>
        /// <param name="right">The right version.</param>
        /// <returns>The weighted comparison difference, or <see cref="int.MinValue"/> on incompatible languages.</returns>
        public static int Compare(ClientVersion left, ClientVersion right)
        {
            if (right.Language != ClientLanguage.Invariant && left.Language != right.Language)
            {
                return int.MinValue;
            }

            var result = (left.CombinedVersion - right.CombinedVersion) * 10;
            if (left.Language != ClientLanguage.Invariant && right.Language == ClientLanguage.Invariant)
            {
                result += 1;
            }

            return result;
        }

        /// <inheritdoc />
        public int CompareTo(ClientVersion other) => Compare(this, other);

        /// <inheritdoc />
        public override string ToString()
        {
            return this.Season > 0
                ? $"Season {this.Season} Episode {this.Episode} {this.Language}"
                : $"{this.Season}.{this.Episode} {this.Language}";
        }
    }
}
