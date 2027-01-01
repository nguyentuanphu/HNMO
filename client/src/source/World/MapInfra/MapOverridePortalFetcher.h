// <copyright file="MapOverridePortalFetcher.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

namespace World::MapInfra
{
/// Installs the default libcurl fetcher for /portal/maps/{id}/override.json once.
void InstallMapOverridePortalFetcher();
} // namespace World::MapInfra
