// <copyright file="HostProfileResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

/// <summary>
/// The result of looking for a host profile.
/// </summary>
/// <param name="Status">The status.</param>
/// <param name="FilePath">The full path the profile was looked up at.</param>
/// <param name="Profile">The profile, when <see cref="HostProfileStatus.Valid"/>.</param>
/// <param name="Error">Why the profile can't be used, when <see cref="HostProfileStatus.Invalid"/>.</param>
public sealed record HostProfileResult(HostProfileStatus Status, string FilePath, HostProfile? Profile, string? Error);
