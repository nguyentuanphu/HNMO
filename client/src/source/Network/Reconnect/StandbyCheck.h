#pragma once

#include <cstdint>

#include "Network/ConnectionLifecycle.h"
#include "Network/Server/ConnectionKind.h"

// What the reconnect checks before the login scene takes over the connection that found the game server back
// (the standby), and before the login goes out over it. A standby that fails a check is dropped and the login
// scene dials a fresh game server connection instead, so credentials never leave over a connection that is
// closed, was opened in another way (kind decides the encryption), points elsewhere than the cached game
// server, or belongs to a Realm session that is no longer the current one.
struct StandbyFacts
{
    Network::ConnectionState state = Network::ConnectionState::Closed;
    std::int32_t handle = 0;
    ConnectionKind kind = ConnectionKind::ConnectServer;
    bool endpointMatchesCache = false;
    bool generationCurrent = false;
};

enum class StandbyVerdict : std::uint8_t
{
    Usable,
    NotOpen,
    NoHandle,
    WrongKind,
    WrongEndpoint,
    StaleGeneration,
};

inline StandbyVerdict CheckStandby(const StandbyFacts& facts)
{
    if (facts.state != Network::ConnectionState::Open)
    {
        return StandbyVerdict::NotOpen;
    }
    if (facts.handle <= 0)
    {
        return StandbyVerdict::NoHandle;
    }
    if (facts.kind != ConnectionKind::GameServer)
    {
        return StandbyVerdict::WrongKind;
    }
    if (!facts.endpointMatchesCache)
    {
        return StandbyVerdict::WrongEndpoint;
    }
    if (!facts.generationCurrent)
    {
        return StandbyVerdict::StaleGeneration;
    }
    return StandbyVerdict::Usable;
}
