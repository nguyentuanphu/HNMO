#include "doctest.h"
#include "GameLogic/Items/MixServerPreview.h"

using GameLogic::Items::MixServerPreview;

TEST_CASE("The server's mix values count for the same mix of the same items only")
{
    MixServerPreview preview;
    const std::vector<MixServerPreview::Item> items{{12 * 512 + 15, 0, 1}, {14 * 512 + 13, 0, 3}};
    CHECK_FALSE(preview.Find(items, 5));

    preview.Set(items, 5, {63, 550000});
    const auto found = preview.Find({items[1], items[0]}, 5);
    REQUIRE(found);
    CHECK(found->successRate == 63);
    CHECK(found->price == 550000);
    CHECK_FALSE(preview.Find(items, 6));
    CHECK_FALSE(preview.Find({items[0]}, 5));
    CHECK_FALSE(preview.Find({items[0], {14 * 512 + 13, 0, 4}}, 5));

    // 0: the server makes nothing of the items.
    preview.Set(items, 0, {0, 0});
    CHECK_FALSE(preview.Find(items, 0));
    CHECK_FALSE(preview.Find(items, 5));
}
