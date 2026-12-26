// <copyright file="HostFeature.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

/// <summary>One function which the HNMO Hub can switch for a host.</summary>
/// <param name="Key">The key, see <see cref="HostFeatureKeys"/>.</param>
/// <param name="OfflineDefault">Whether a host without a linked account has it as long as the Hub says nothing else.</param>
public sealed record HostFeature(string Key, bool OfflineDefault);
