// doctest unit tests for the checks the reconnect makes before it logs in over the standby connection.
//
// Run: ctest --test-dir <build directory> --build-config Release -R "test_standby_check"

#include "doctest.h"

#include "Network/Reconnect/StandbyCheck.h"

namespace
{
StandbyFacts Good()
{
    StandbyFacts facts;
    facts.state = Network::ConnectionState::Open;
    facts.handle = 7;
    facts.kind = ConnectionKind::GameServer;
    facts.endpointMatchesCache = true;
    facts.generationCurrent = true;
    return facts;
}
} // namespace

TEST_CASE("An open game server standby for the cached endpoint and current Realm is usable [network]")
{
    CHECK(CheckStandby(Good()) == StandbyVerdict::Usable);
}

TEST_CASE("A standby that is connecting or closed is not taken over [network]")
{
    StandbyFacts facts = Good();
    facts.state = Network::ConnectionState::Connecting;
    CHECK(CheckStandby(facts) == StandbyVerdict::NotOpen);
    facts.state = Network::ConnectionState::Closed;
    CHECK(CheckStandby(facts) == StandbyVerdict::NotOpen);
}

TEST_CASE("A standby without a valid handle is not taken over [network]")
{
    StandbyFacts facts = Good();
    facts.handle = 0;
    CHECK(CheckStandby(facts) == StandbyVerdict::NoHandle);
    facts.handle = -1;
    CHECK(CheckStandby(facts) == StandbyVerdict::NoHandle);
}

TEST_CASE("A connect server standby would send the login unencrypted and is refused [network]")
{
    StandbyFacts facts = Good();
    facts.kind = ConnectionKind::ConnectServer;
    CHECK(CheckStandby(facts) == StandbyVerdict::WrongKind);
}

TEST_CASE("A standby for another endpoint than the cached game server is refused [network]")
{
    StandbyFacts facts = Good();
    facts.endpointMatchesCache = false;
    CHECK(CheckStandby(facts) == StandbyVerdict::WrongEndpoint);
}

TEST_CASE("A standby from an older Realm session is refused [network]")
{
    StandbyFacts facts = Good();
    facts.generationCurrent = false;
    CHECK(CheckStandby(facts) == StandbyVerdict::StaleGeneration);
}

TEST_CASE("The first failing check names the verdict [network]")
{
    StandbyFacts facts;
    CHECK(CheckStandby(facts) == StandbyVerdict::NotOpen);
    facts.state = Network::ConnectionState::Open;
    CHECK(CheckStandby(facts) == StandbyVerdict::NoHandle);
    facts.handle = 3;
    CHECK(CheckStandby(facts) == StandbyVerdict::WrongKind);
    facts.kind = ConnectionKind::GameServer;
    CHECK(CheckStandby(facts) == StandbyVerdict::WrongEndpoint);
    facts.endpointMatchesCache = true;
    CHECK(CheckStandby(facts) == StandbyVerdict::StaleGeneration);
    facts.generationCurrent = true;
    CHECK(CheckStandby(facts) == StandbyVerdict::Usable);
}

TEST_CASE("A missing standby and a refused one dial fresh, an older Realm session does not [network]")
{
    CHECK(DialFreshAfterStandby(false, StandbyVerdict::NotOpen));
    CHECK(DialFreshAfterStandby(true, StandbyVerdict::Usable));
    CHECK(DialFreshAfterStandby(true, StandbyVerdict::NotOpen));
    CHECK(DialFreshAfterStandby(true, StandbyVerdict::NoHandle));
    CHECK(DialFreshAfterStandby(true, StandbyVerdict::WrongKind));
    CHECK(DialFreshAfterStandby(true, StandbyVerdict::WrongEndpoint));
    CHECK_FALSE(DialFreshAfterStandby(true, StandbyVerdict::StaleGeneration));
}

TEST_CASE("The reconnect login goes out once, over an open connection with a live handle [network]")
{
    using Network::ConnectionState;
    CHECK(CanSendReconnectLogin(ConnectionState::Open, 5, false));
    CHECK(CanSendReconnectLogin(ConnectionState::Connecting, 5, false));
    CHECK_FALSE(CanSendReconnectLogin(ConnectionState::Open, 5, true));
    CHECK_FALSE(CanSendReconnectLogin(ConnectionState::Closed, 5, false));
    CHECK_FALSE(CanSendReconnectLogin(ConnectionState::Closed, 5, true));
    CHECK_FALSE(CanSendReconnectLogin(ConnectionState::Open, 0, false));
    CHECK_FALSE(CanSendReconnectLogin(ConnectionState::Open, -1, false));
}

TEST_CASE("A game server learned in an earlier Realm session ends the reconnect [network]")
{
    CHECK(IsStaleRealmSession(3, false));
    CHECK_FALSE(IsStaleRealmSession(3, true));
    // Generation 0: learned outside any Realm session, never stale whatever the cache says.
    CHECK_FALSE(IsStaleRealmSession(0, false));
    CHECK_FALSE(IsStaleRealmSession(0, true));
}
