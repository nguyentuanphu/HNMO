// Which mixes the game offers: the socket weapon needs a mounted seed sphere, and Classic has fewer mixes.
#include "doctest.h"

#include "GameLogic/Items/MixAvailability.h"

using namespace SEASON3A;

TEST_CASE("The socket weapon needs an item with a mounted seed sphere [mix]")
{
    constexpr unsigned char mounted[5] = {0xFE, 3, 0xFE, 0xFF, 0xFF};
    constexpr unsigned char empty[5] = {0xFE, 0xFE, 0xFE, 0xFF, 0xFF};
    CHECK(HasMountedSphere(mounted, 3));
    CHECK_FALSE(HasMountedSphere(mounted, 1));
    CHECK_FALSE(HasMountedSphere(empty, 3));
    CHECK_FALSE(HasMountedSphere(mounted, 0));
}

TEST_CASE("Classic offers only the mixes of its server [mix]")
{
    CHECK(IsMixOffered(3, true));
    CHECK(IsMixOffered(18, true)); // the Lord's Mix of the castle
    CHECK_FALSE(IsMixOffered(57, true));
    CHECK_FALSE(IsMixOffered(39, true));
    CHECK(IsMixOffered(57, false));
}
