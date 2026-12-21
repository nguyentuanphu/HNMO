// <copyright file="ClientAttributes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;

    /// <summary>
    /// Base attribute declaring a client version bound on a plug-in class.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    public abstract class ClientAttribute : Attribute
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ClientAttribute"/> class.
        /// </summary>
        /// <param name="season">The season byte.</param>
        /// <param name="episode">The episode byte.</param>
        /// <param name="language">The client language.</param>
        protected ClientAttribute(byte season, byte episode, ClientLanguage language)
        {
            this.Client = new ClientVersion(season, episode, language);
        }

        /// <summary>
        /// Gets the declared client version tuple.
        /// </summary>
        public ClientVersion Client { get; }

        /// <summary>
        /// Compares two client attributes inclusively (<c>&gt;= 0</c>).
        /// </summary>
        /// <param name="left">The left attribute.</param>
        /// <param name="right">The right attribute.</param>
        /// <returns><see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</returns>
        public static bool operator >=(ClientAttribute left, ClientAttribute right)
        {
            ArgumentNullException.ThrowIfNull(left);
            ArgumentNullException.ThrowIfNull(right);
            return ClientVersion.Compare(left.Client, right.Client) >= 0;
        }

        /// <summary>
        /// Compares two client attributes inclusively (<c>&lt;= 0</c>).
        /// </summary>
        /// <param name="left">The left attribute.</param>
        /// <param name="right">The right attribute.</param>
        /// <returns><see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</returns>
        public static bool operator <=(ClientAttribute left, ClientAttribute right)
        {
            ArgumentNullException.ThrowIfNull(left);
            ArgumentNullException.ThrowIfNull(right);
            return ClientVersion.Compare(left.Client, right.Client) <= 0;
        }
    }

    /// <summary>
    /// Declares the inclusive lower client-version bound for a plug-in class. Non-inherited.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    public sealed class MinimumClientAttribute : ClientAttribute
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="MinimumClientAttribute"/> class.
        /// </summary>
        /// <param name="season">The minimum season byte.</param>
        /// <param name="episode">The minimum episode byte.</param>
        /// <param name="language">The required client language (or <see cref="ClientLanguage.Invariant"/>).</param>
        public MinimumClientAttribute(byte season, byte episode, ClientLanguage language)
            : base(season, episode, language)
        {
        }
    }

    /// <summary>
    /// Declares the inclusive upper client-version bound for a plug-in class. Non-inherited.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    public sealed class MaximumClientAttribute : ClientAttribute
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="MaximumClientAttribute"/> class.
        /// </summary>
        /// <param name="season">The maximum season byte.</param>
        /// <param name="episode">The maximum episode byte.</param>
        /// <param name="language">The required client language (or <see cref="ClientLanguage.Invariant"/>).</param>
        public MaximumClientAttribute(byte season, byte episode, ClientLanguage language)
            : base(season, episode, language)
        {
        }
    }
}
