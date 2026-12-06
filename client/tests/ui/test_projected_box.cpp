// Tests of an element's box where it is drawn: a scaled HUD (the S9 theme's) puts its cells elsewhere than RmlUi's
// layout box, and the skill tooltips open at the drawn box.

#include "doctest.h"

#include "UI/RmlBridge/ProjectedBox.h"

using UI::RmlBridge::ProjectedBox::Box;
using UI::RmlBridge::ProjectedBox::ElementBoxOnWindow;
using UI::RmlBridge::ProjectedBox::Point;

namespace
{
// Element::Project() of a document scaled by `scale` about `origin`: window point -> layout point.
auto ScaledAbout(float scale, Point origin)
{
    return [scale, origin](Point& point) {
        point = {origin.x + (point.x - origin.x) / scale, origin.y + (point.y - origin.y) / scale};
        return true;
    };
}
} // namespace

TEST_CASE("an element with no transform keeps its layout box [ui][tooltip]")
{
    const Box drawn = ElementBoxOnWindow({270.f, 621.f, 32.f, 38.f}, [](Point&) { return true; });
    CHECK(drawn.left == doctest::Approx(270.f));
    CHECK(drawn.top == doctest::Approx(621.f));
    CHECK(drawn.width == doctest::Approx(32.f));
    CHECK(drawn.height == doctest::Approx(38.f));
}

TEST_CASE("a cell of a HUD scaled about its top left is found where it is drawn [ui][tooltip]")
{
    // i174/i176, Season 9 at 1024 x 768: the HUD is drawn at about 0.645 of its layout, so the first list cell laid
    // out at x 553 is drawn at x 357, where the tooltip has to open (it opened near x 560).
    const Box drawn = ElementBoxOnWindow({553.f, 922.f, 56.f, 70.f}, ScaledAbout(0.645f, {0.f, 0.f}));
    CHECK(drawn.left == doctest::Approx(356.7f).epsilon(0.001));
    CHECK(drawn.top == doctest::Approx(594.7f).epsilon(0.001));
    CHECK(drawn.width == doctest::Approx(36.1f).epsilon(0.001));
    CHECK(drawn.height == doctest::Approx(45.15f).epsilon(0.001));
}

TEST_CASE("a scale about another point and a translation are inverted too [ui][tooltip]")
{
    const Box drawn = ElementBoxOnWindow({400.f, 300.f, 100.f, 50.f}, ScaledAbout(2.f, {512.f, 384.f}));
    CHECK(drawn.left == doctest::Approx(288.f));
    CHECK(drawn.top == doctest::Approx(216.f));
    CHECK(drawn.width == doctest::Approx(200.f));
    CHECK(drawn.height == doctest::Approx(100.f));

    const Box moved = ElementBoxOnWindow({10.f, 20.f, 30.f, 40.f}, [](Point& p) {
        p = {p.x - 25.f, p.y + 5.f};
        return true;
    });
    CHECK(moved.left == doctest::Approx(35.f));
    CHECK(moved.top == doctest::Approx(15.f));
}

TEST_CASE("a projection that fails or can't be inverted keeps the layout box [ui][tooltip]")
{
    const Box layout{100.f, 200.f, 30.f, 40.f};
    const Box failed = ElementBoxOnWindow(layout, [](Point&) { return false; });
    CHECK(failed.left == doctest::Approx(100.f));
    CHECK(failed.top == doctest::Approx(200.f));

    // Every window point lands on one layout point: a scale of 0.
    const Box flat = ElementBoxOnWindow(layout, [](Point& p) {
        p = {5.f, 5.f};
        return true;
    });
    CHECK(flat.left == doctest::Approx(100.f));
    CHECK(flat.width == doctest::Approx(30.f));
}
