// <copyright file="ClientLanguage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    /// <summary>
    /// Supported client language identifiers matching protocol order.
    /// </summary>
    public enum ClientLanguage
    {
        /// <summary>Language-invariant match.</summary>
        Invariant = 0,

        /// <summary>English client.</summary>
        English = 1,

        /// <summary>Japanese client.</summary>
        Japanese = 2,

        /// <summary>Vietnamese client.</summary>
        Vietnamese = 3,

        /// <summary>Filipino client.</summary>
        Filipino = 4,

        /// <summary>Chinese client.</summary>
        Chinese = 5,

        /// <summary>Korean client.</summary>
        Korean = 6,

        /// <summary>Thai client.</summary>
        Thai = 7,
    }
}
