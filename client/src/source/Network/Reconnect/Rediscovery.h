#pragma once

#include <cstdint>

// Bounded rediscovery for the in-game reconnect (VPS move / public IP change).
//
// The reconnect dials the game server it last played on, by the address the connect server gave for it. When that
// address stops answering, the server may have moved: after RediscoveryDialsBefore failed dials in a row the
// reconnect asks the connect server again (by the original host name from config.ini or the launcher, so the OS
// resolves it again) for the same server ID, and dials what it answers. That happens at most MaxRediscoveries times
// per reconnect; once the last one is spent and the dials still fail, the reconnect ends on the login screen instead
// of probing for ever.
inline constexpr int RediscoveryDialsBefore = 2;
inline constexpr int MaxRediscoveries = 3;
inline constexpr double RediscoveryTimeoutMs = 10000.0; // one connect server round trip

enum class AfterFailedDial : std::uint8_t
{
    DialAgain,  // wait out the interval, dial the cached game server again
    Rediscover, // ask the connect server where the server is now
    GiveUp,     // every rediscovery is spent: end the reconnect on the login screen
};

// Counts one reconnect's failed game server dials and rediscoveries.
class RediscoveryBudget
{
public:
    AfterFailedDial OnFailedDial()
    {
        ++m_failedDials;
        if (m_failedDials < RediscoveryDialsBefore)
        {
            return AfterFailedDial::DialAgain;
        }
        if (m_rediscoveries >= MaxRediscoveries)
        {
            return AfterFailedDial::GiveUp;
        }
        m_failedDials = 0;
        ++m_rediscoveries;
        return AfterFailedDial::Rediscover;
    }

    // The game server answered (a greeting): the dials so far are forgiven, the rediscoveries spent stay spent.
    void OnServerAnswered() { m_failedDials = 0; }

    void Reset()
    {
        m_failedDials = 0;
        m_rediscoveries = 0;
    }

    int FailedDials() const { return m_failedDials; }
    int Rediscoveries() const { return m_rediscoveries; }

private:
    int m_failedDials = 0;
    int m_rediscoveries = 0;
};

// What came back from the connect server, checked before the cached game server is replaced.
struct RediscoveryFacts
{
    bool decoded = false;           // a well-formed ConnectionInfo arrived
    bool reconnectActive = false;   // the reconnect is still running (no Cancel, no abort meanwhile)
    bool generationCurrent = false; // the Realm session it was asked in is still the current one
    bool sameEndpoint = false;      // the answer is the address already cached
};

enum class RediscoveryVerdict : std::uint8_t
{
    Apply,           // cache the new address (same server ID, same Realm generation) and dial it
    Unchanged,       // the server has not moved: dial it again
    Malformed,       // nothing usable: counts as a spent rediscovery
    Inactive,        // the reconnect ended meanwhile: drop the answer, touch nothing
    StaleGeneration, // the Realm switched meanwhile: the reconnect ends (same as IsStaleRealmSession)
};

inline RediscoveryVerdict CheckRediscovery(const RediscoveryFacts& facts)
{
    if (!facts.reconnectActive)
    {
        return RediscoveryVerdict::Inactive;
    }
    if (!facts.generationCurrent)
    {
        return RediscoveryVerdict::StaleGeneration;
    }
    if (!facts.decoded)
    {
        return RediscoveryVerdict::Malformed;
    }
    if (facts.sameEndpoint)
    {
        return RediscoveryVerdict::Unchanged;
    }
    return RediscoveryVerdict::Apply;
}

// Whether a rediscovery can ask anything: the server was picked from a connect server's list (its ID is known) and
// there is a connect server to ask. A game server configured directly (ServerRole=game) has no list to ask; its
// dials are still bounded by the budget.
inline bool CanRediscover(int serverId, bool haveConnectHost, std::uint16_t connectPort, bool connectIsGameServer)
{
    return serverId >= 0 && haveConnectHost && connectPort != 0 && !connectIsGameServer;
}
