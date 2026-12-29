#pragma once

#include <algorithm>
#include <array>
#include <cstddef>
#include <iterator>

namespace SEASON3A
{
// The mixes of the Classic server. mix.bmd holds the ones of Season 6.3; a mix the server doesn't know is not offered.
inline constexpr std::array kClassicMixes = {1, 2, 3, 4, 5, 6, 7, 8, 11, 13, 14, 18, 33, 34, 35, 40, 41, 42, 43, 44, 45, 51, 52};

constexpr bool IsMixOffered(int mixId, bool classic)
{
    return !classic || std::find(kClassicMixes.begin(), kClassicMixes.end(), mixId) != kClassicMixes.end();
}

// The seed of a socket without a seed sphere (SOCKET_EMPTY); a place without a socket is above it.
inline constexpr int kEmptySocketSeed = 0xFE;

// The socket weapon takes only an item which carries a seed sphere.
template <typename Seeds>
constexpr bool HasMountedSphere(const Seeds& seeds, int socketCount)
{
    const auto count = std::min<std::size_t>(std::max(socketCount, 0), std::size(seeds));
    return std::any_of(std::begin(seeds), std::begin(seeds) + count, [](int seed) { return seed < kEmptySocketSeed; });
}
} // namespace SEASON3A
