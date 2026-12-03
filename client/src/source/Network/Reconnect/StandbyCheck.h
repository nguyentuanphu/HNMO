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

// After TakeStandby: whether the login scene dials a fresh game server connection. No standby (it never opened) and a
// refused one both dial, except one of an older Realm session: that reconnect ends and no socket is touched.
inline bool DialFreshAfterStandby(bool standbyPresent, StandbyVerdict verdict)
{
    return !standbyPresent || verdict != StandbyVerdict::StaleGeneration;
}

// Right before the reconnect's login goes out: over an open connection that has a live handle, once per attempt.
inline bool CanSendReconnectLogin(Network::ConnectionState state, std::int32_t handle, bool alreadySent)
{
    return !alreadySent && state != Network::ConnectionState::Closed && handle > 0;
}

// The game server the reconnect would come back to was learned in a Realm session that is over: the reconnect ends.
// Generation 0 means it was learned outside any Realm session (single-season play) and never goes stale.
inline bool IsStaleRealmSession(std::uint64_t learnedGeneration, bool learnedIsCurrent)
{
    return learnedGeneration != 0 && !learnedIsCurrent;
}
