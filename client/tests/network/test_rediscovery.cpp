// doctest unit tests for the reconnect's bounded rediscovery of a game server that moved (new IP).
//
// Run: ctest --test-dir <build directory> --build-config Release -R "test_rediscovery"

#include "doctest.h"

#include "Network/Reconnect/Rediscovery.h"

TEST_CASE("Two failed dials of the cached game server lead to one rediscovery [network]")
{
    RediscoveryBudget budget;
    CHECK(budget.OnFailedDial() == AfterFailedDial::DialAgain);
    CHECK(budget.OnFailedDial() == AfterFailedDial::Rediscover);
    CHECK(budget.Rediscoveries() == 1);
    CHECK(budget.FailedDials() == 0);
}

TEST_CASE("Rediscovery is capped at three, then the reconnect gives up instead of probing for ever [network]")
{
    RediscoveryBudget budget;
    int rediscoveries = 0;
    int dials = 0;
    AfterFailedDial last = AfterFailedDial::DialAgain;
    for (int i = 0; i < 100 && last != AfterFailedDial::GiveUp; ++i)
    {
        last = budget.OnFailedDial();
        ++dials;
        if (last == AfterFailedDial::Rediscover)
        {
            ++rediscoveries;
        }
    }
    CHECK(last == AfterFailedDial::GiveUp);
    CHECK(rediscoveries == MaxRediscoveries);
    // 2 dials before each of the 3 rediscoveries, then 2 more failed dials of the last answer.
    CHECK(dials == RediscoveryDialsBefore * (MaxRediscoveries + 1));
    // Once given up it stays given up.
    CHECK(budget.OnFailedDial() == AfterFailedDial::GiveUp);
}

TEST_CASE("A game server that answers forgives the failed dials but not the rediscoveries spent [network]")
{
    RediscoveryBudget budget;
    CHECK(budget.OnFailedDial() == AfterFailedDial::DialAgain);
    budget.OnServerAnswered();
    CHECK(budget.OnFailedDial() == AfterFailedDial::DialAgain); // count starts again
    CHECK(budget.OnFailedDial() == AfterFailedDial::Rediscover);
    budget.OnServerAnswered();
    CHECK(budget.Rediscoveries() == 1);

    budget.Reset();
    CHECK(budget.Rediscoveries() == 0);
    CHECK(budget.FailedDials() == 0);
}

TEST_CASE("A new address from the connect server is applied only in the same Realm session of a running reconnect [network]")
{
    RediscoveryFacts facts;
    facts.decoded = true;
    facts.reconnectActive = true;
    facts.generationCurrent = true;
    facts.sameEndpoint = false;
    CHECK(CheckRediscovery(facts) == RediscoveryVerdict::Apply);

    facts.sameEndpoint = true;
    CHECK(CheckRediscovery(facts) == RediscoveryVerdict::Unchanged);

    facts.sameEndpoint = false;
    facts.generationCurrent = false;
    CHECK(CheckRediscovery(facts) == RediscoveryVerdict::StaleGeneration);

    facts.reconnectActive = false; // Cancel or abort first: nothing is touched, whatever else holds
    CHECK(CheckRediscovery(facts) == RediscoveryVerdict::Inactive);

    facts.reconnectActive = true;
    facts.generationCurrent = true;
    facts.decoded = false;
    CHECK(CheckRediscovery(facts) == RediscoveryVerdict::Malformed);
}

TEST_CASE("Rediscovery asks only when the server ID and a connect server are known [network]")
{
    CHECK(CanRediscover(0, true, 44406, false));
    CHECK_FALSE(CanRediscover(-1, true, 44406, false)); // not picked from a list
    CHECK_FALSE(CanRediscover(0, false, 44406, false)); // no connect host
    CHECK_FALSE(CanRediscover(0, true, 0, false));
    CHECK_FALSE(CanRediscover(0, true, 45901, true));   // config points straight at a game server
}
