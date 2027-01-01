// <copyright file="HnmoInspectBridge.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <cstddef>
#include <cstdint>

namespace mu::ui::hnmo
{
/**
 * Connects Desktop QoL windows (EquipmentInspectWindow and EventsTimetableWindow)
 * to the authenticated game socket (F5 33, F5 7D, F5 7E) across all four realms.
 */
namespace HnmoInspectBridge
{
/// Registers SetInspectFetcher, SetPrivacyUpdater, and SetTimetableFetcher once.
void Install();

/// Handles incoming server-to-client F5 7D (equipment inspect JSON response).
void HandleInspectPacket(const std::uint8_t* data, std::size_t size);

/// Handles incoming server-to-client F5 7E (equipment inspect privacy JSON response).
void HandlePrivacyPacket(const std::uint8_t* data, std::size_t size);
} // namespace HnmoInspectBridge
} // namespace mu::ui::hnmo
