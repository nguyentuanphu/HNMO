// <copyright file="HnmoBuildStamp.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Integrity;

using System.Reflection;
using HNMO.Security.Core;

/// <summary>
/// The HNMO build stamp: a fixed, compiled-in ownership marker for this build.
/// It is made of the project identifier (see <c>PROJECT_ID.txt</c> in the source
/// repository), the build date and the literal <c>HNMO</c>. The stamp is baked into
/// the compiled assembly so it travels with the shipped binaries and can be used to
/// prove that a given folder is a build of this project.
/// </summary>
public static class HnmoBuildStamp
{
    /// <summary>
    /// The fixed project identifier for this build. Generated once and kept in
    /// <c>PROJECT_ID.txt</c> at the repository root.
    /// </summary>
    public const string ProjectId = BuildStampValidator.DefaultProjectId;

    /// <summary>
    /// The date (UTC, <c>yyyyMMdd</c>) this build stamp was minted.
    /// </summary>
    public const string BuildDate = BuildStampValidator.DefaultBuildDate;

    /// <summary>
    /// The full build stamp string compiled into the server. Shape:
    /// <c>HNMO-&lt;projectId&gt;-&lt;buildDate&gt;</c>.
    /// </summary>
    public const string Stamp = BuildStampValidator.DefaultStamp;

    /// <summary>
    /// Validates <paramref name="stamp"/> (or <see cref="Resolve()"/> when null) against <see cref="ProjectId"/>
    /// via the zero-reflection <see cref="BuildStampValidator"/>.
    /// </summary>
    /// <param name="stamp">Optional build stamp override.</param>
    /// <returns><c>true</c> if the build stamp is syntactically valid and matches <see cref="ProjectId"/>.</returns>
    public static bool IsValid(string? stamp = null)
        => BuildStampValidator.IsValid(stamp ?? Resolve(), ProjectId);

    /// <summary>
    /// Gets the build stamp, preferring the assembly metadata attribute when present
    /// (which lets tooling read it without referencing this type), and falling back to
    /// the compiled-in constant.
    /// </summary>
    /// <returns>The build stamp string.</returns>
    public static string Resolve()
    {
        var fromAttribute = typeof(HnmoBuildStamp).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "HNMO.BuildStamp")?.Value;
        return string.IsNullOrEmpty(fromAttribute) ? Stamp : fromAttribute;
    }
}
