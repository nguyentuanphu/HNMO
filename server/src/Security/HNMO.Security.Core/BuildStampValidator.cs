// <copyright file="BuildStampValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System.Globalization;
using System.Security.Cryptography;

/// <summary>
/// Pure, reflection-free validator for HNMO build stamps (<c>HNMO-&lt;uuid&gt;-&lt;yyyyMMdd&gt;</c>).
/// </summary>
public static class BuildStampValidator
{
    /// <summary>The default project UUID baked into official HNMO builds.</summary>
    public const string DefaultProjectId = "1abdb72e-f72e-457c-93d5-3141ad991109";

    /// <summary>The default minted build date (<c>yyyyMMdd</c>).</summary>
    public const string DefaultBuildDate = "20261114";

    /// <summary>The default full build stamp string.</summary>
    public const string DefaultStamp = "HNMO-" + DefaultProjectId + "-" + DefaultBuildDate;

    private const string Prefix = "HNMO-";
    private const int GuidLength = 36;
    private const int DateLength = 8;

    /// <summary>
    /// Validates the syntax of a build stamp and checks that its project UUID matches <paramref name="expectedProjectId"/>.
    /// </summary>
    /// <param name="buildStamp">The candidate build stamp string.</param>
    /// <param name="expectedProjectId">Expected UUID (defaults to <see cref="DefaultProjectId"/>).</param>
    /// <returns><see langword="true"/> when the stamp has valid syntax, a real <c>yyyyMMdd</c> date, and matches the project id.</returns>
    public static bool IsValid(string? buildStamp, string? expectedProjectId = null)
        => TryParse(buildStamp, out var projectId, out _)
           && ConstantTimeAsciiEquals(projectId, string.IsNullOrEmpty(expectedProjectId) ? DefaultProjectId : expectedProjectId);

    /// <summary>
    /// Parses a build stamp string without allocations or reflection.
    /// </summary>
    /// <param name="buildStamp">The build stamp string.</param>
    /// <param name="projectId">Outputs the extracted UUID string.</param>
    /// <param name="buildDate">Outputs the extracted UTC build date.</param>
    /// <returns><see langword="true"/> if the stamp obeys <c>HNMO-&lt;36-char-guid&gt;-&lt;yyyyMMdd&gt;</c>.</returns>
    public static bool TryParse(string? buildStamp, out string projectId, out DateOnly buildDate)
    {
        projectId = string.Empty;
        buildDate = default;

        if (string.IsNullOrWhiteSpace(buildStamp))
        {
            return false;
        }

        var trimmed = buildStamp.Trim();
        var expectedLength = Prefix.Length + GuidLength + 1 + DateLength;
        if (trimmed.Length != expectedLength
            || !trimmed.StartsWith(Prefix, StringComparison.Ordinal)
            || trimmed[Prefix.Length + GuidLength] != '-')
        {
            return false;
        }

        var guidSpan = trimmed.AsSpan(Prefix.Length, GuidLength);
        if (!Guid.TryParseExact(guidSpan, "D", out _))
        {
            return false;
        }

        var dateSpan = trimmed.AsSpan(Prefix.Length + GuidLength + 1, DateLength);
        if (!DateOnly.TryParseExact(dateSpan, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out buildDate))
        {
            return false;
        }

        projectId = guidSpan.ToString();
        return true;
    }

    private static bool ConstantTimeAsciiEquals(string left, string right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        var leftLower = left.ToLowerInvariant();
        var rightLower = right.ToLowerInvariant();
        var leftBytes = Encoding.UTF8.GetBytes(leftLower);
        var rightBytes = Encoding.UTF8.GetBytes(rightLower);
        return leftBytes.Length == rightBytes.Length && CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }
}
