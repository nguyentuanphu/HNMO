// <copyright file="PlugInTypeExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Reflection;

    /// <summary>
    /// Client-version suitability checks for plug-in types.
    /// </summary>
    public static class PlugInTypeExtensions
    {
        /// <summary>
        /// Evaluates whether <paramref name="plugInType"/> is suitable for <paramref name="clientVersion"/>
        /// using non-inherited <see cref="MinimumClientAttribute"/> and <see cref="MaximumClientAttribute"/>.
        /// Preserves legacy v1 parity (Q3): <c>CompareTo(max) &lt;= 1</c> evaluates <see langword="true"/> on language mismatch (<see cref="int.MinValue"/>).
        /// </summary>
        /// <param name="clientVersion">The client version.</param>
        /// <param name="plugInType">The plug-in class type.</param>
        /// <returns><see langword="true"/> if suitable; otherwise <see langword="false"/>.</returns>
        public static bool IsPlugInSuitable(this ClientVersion clientVersion, Type plugInType)
        {
            ArgumentNullException.ThrowIfNull(plugInType);

            var minAttr = plugInType.GetCustomAttribute<MinimumClientAttribute>(inherit: false);
            var maxAttr = plugInType.GetCustomAttribute<MaximumClientAttribute>(inherit: false);

            var minOk = minAttr is null || clientVersion.CompareTo(minAttr.Client) >= 0;
            var maxOk = maxAttr is null || clientVersion.CompareTo(maxAttr.Client) <= 1;
            return minOk && maxOk;
        }
    }
}
