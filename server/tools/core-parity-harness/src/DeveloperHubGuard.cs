// <copyright file="DeveloperHubGuard.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness;

/// <summary>
/// Exception thrown when replay mode is invoked without <c>HNMO_DEVELOPER_HUB=off</c>.
/// </summary>
public sealed class DeveloperHubGuardException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="DeveloperHubGuardException"/> class.</summary>
    public DeveloperHubGuardException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Safety check ensuring replay runs never contact the live developer hub.
/// Matches <c>HNMO.Interfaces.DeveloperHubAddress.EnvironmentVariableName</c>.
/// </summary>
public static class DeveloperHubGuard
{
    /// <summary>The environment variable controlling developer hub reporting.</summary>
    public const string EnvironmentVariableName = "HNMO_DEVELOPER_HUB";

    /// <summary>The required literal value (case-insensitive, trimmed) for replay runs.</summary>
    public const string RequiredValue = "off";

    /// <summary>
    /// Verifies that <c>HNMO_DEVELOPER_HUB</c> is explicitly set to <c>off</c>.
    /// Unset, empty, <c>none</c>, or any URL is rejected because unset resolves to the live hub
    /// and Windows drops empty environment variables.
    /// </summary>
    /// <param name="getEnvironmentVariable">Optional override for unit testing.</param>
    /// <exception cref="DeveloperHubGuardException">Thrown when the variable is not set to <c>off</c>.</exception>
    public static void EnsureOff(Func<string, string?>? getEnvironmentVariable = null)
    {
        var reader = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var raw = reader(EnvironmentVariableName);
        if (IsExplicitlyOff(raw))
        {
            return;
        }

        var observed = raw is null ? "<unset>" : string.IsNullOrWhiteSpace(raw) ? "<empty>" : raw.Trim();
        throw new DeveloperHubGuardException(
            $"Replay refused: {EnvironmentVariableName} must be set to '{RequiredValue}' (observed: '{observed}').");
    }

    /// <summary>Returns <see langword="true"/> only when <paramref name="value"/> is literally <c>off</c> (trimmed, case-insensitive).</summary>
    public static bool IsExplicitlyOff(string? value)
        => string.Equals(value?.Trim(), RequiredValue, StringComparison.OrdinalIgnoreCase);
}
