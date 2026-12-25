// <copyright file="LoginNameReferences.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.LoginNames;

using System.Text.RegularExpressions;

/// <summary>
/// The references of coins and goods which have a login name inside. They make sure that nothing is paid twice, and some
/// are put together again from the account's name later: so they change with it, everywhere at the same time.
/// </summary>
public static class LoginNameReferences
{
    // In the order of the code which writes them: Portal.cs, GiftCodes, Community, TopUpMilestones; Missions, LuckyNumber,
    // MultiVault, CombiningLeftovers, SeasonNineEvents, FindTheGm.
    private static readonly (string Pattern, LoginNameCase Case)[] Patterns =
    [
        ("welcome-{}", LoginNameCase.Lower),
        ("giftcode:[^:]*:a:{}(:goods)?", LoginNameCase.Lower),
        ("hnmo-community:(discord|zalo):{}", LoginNameCase.Lower),
        ("hnmo-community:event:.*:code:{}(:goods)?", LoginNameCase.Lower),
        ("topup-milestone:{}:.*", LoginNameCase.Lower),
        ("(online|calendar):{}:.*", LoginNameCase.AsIs),
        ("invite:{}:.*", LoginNameCase.AsIs),
        ("invite:.*:{}", LoginNameCase.AsIs),
        ("invited:{}", LoginNameCase.AsIs),
        ("lucky:[^:]*:[^:]*:{}", LoginNameCase.AsIs),
        ("(hnmo-extra-vault|leftover-ex):{}:.*", LoginNameCase.AsIs),
        ("s9-(acheron|arca|ccs|tsquare)-.*-{}", LoginNameCase.AsIs),
        ("findgm:[^:]*:[^:]*:{}", LoginNameCase.AsIs),
    ];

    /// <summary>Gets the patterns for one login name.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns>The patterns; the group <c>login</c> is the name.</returns>
    internal static (Regex Pattern, LoginNameCase Case)[] For(string loginName)
        => [.. Patterns.Select(p => (new Regex($"^{p.Pattern.Replace("{}", $"(?<login>{Regex.Escape(loginName)})", StringComparison.Ordinal)}$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase), p.Case))];
}
