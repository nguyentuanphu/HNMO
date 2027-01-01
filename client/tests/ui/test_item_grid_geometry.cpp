#include "doctest.h"
#include "UI/Inventory/ItemGridGeometry.h"

using UI::Items::AnchoredTopLeft;
using UI::Items::GridGeometry;
using UI::Items::PickupAnchor;

TEST_CASE("an item grid finds the cell under a point at the original pitch")
{
    const GridGeometry grid{100.f, 200.f, 20.f, 20.f, 8, 4};
    int column = -1;
    int row = -1;

    REQUIRE(grid.CellAt(100.f, 200.f, column, row));
    CHECK(column == 0);
    CHECK(row == 0);
    REQUIRE(grid.CellAt(119.f, 219.f, column, row));
    CHECK(column == 0);
    CHECK(row == 0);
    REQUIRE(grid.CellAt(120.f, 220.f, column, row));
    CHECK(column == 1);
    CHECK(row == 1);
    REQUIRE(grid.CellAt(259.f, 279.f, column, row));
    CHECK(column == 7);
    CHECK(row == 3);

    CHECK_FALSE(grid.CellAt(260.f, 210.f, column, row));
    CHECK_FALSE(grid.CellAt(99.f, 210.f, column, row));
    CHECK_FALSE(grid.CellAt(110.f, 280.f, column, row));
}

TEST_CASE("an item grid counts cells off its edges as the original did")
{
    const GridGeometry grid{100.f, 200.f, 20.f, 20.f, 8, 4};
    // For every offset the original's (d / 20) - (d < 0 ? 1 : 0), in integer arithmetic.
    for (int d = -45; d <= 200; ++d)
    {
        int column = 0;
        int row = 0;
        grid.CellOf(100.f + d, 200.f + d, column, row);
        const int expected = d / 20 - (d < 0 ? 1 : 0);
        CHECK(column == (d >= 0 && d < 160 ? d / 20 : expected));
        CHECK(row == (d >= 0 && d < 80 ? d / 20 : expected));
    }
}

TEST_CASE("an item grid follows the theme's pitch")
{
    const GridGeometry grid{10.f, 10.f, 24.f, 26.f, 8, 8};
    int column = -1;
    int row = -1;
    REQUIRE(grid.CellAt(10.f + 24.f * 3 + 23.f, 10.f + 26.f * 5, column, row));
    CHECK(column == 3);
    CHECK(row == 5);

    const auto box = grid.CellsRect(2, 1, 2, 3);
    CHECK(box.x == doctest::Approx(58.f));
    CHECK(box.y == doctest::Approx(36.f));
    CHECK(box.width == doctest::Approx(48.f));
    CHECK(box.height == doctest::Approx(78.f));

    const auto bounds = grid.Bounds();
    CHECK(bounds.width == doctest::Approx(192.f));
    CHECK(bounds.height == doctest::Approx(208.f));
}

TEST_CASE("an item grid without a laid-out pitch keeps the original's")
{
    const GridGeometry grid{0.f, 0.f, 0.f, -1.f, 8, 8};
    CHECK(grid.PitchX() == GridGeometry::DefaultPitch);
    CHECK(grid.PitchY() == GridGeometry::DefaultPitch);
}

TEST_CASE("a dragged item keeps its hold across grid pitches")
{
    // Held 37 x 13 px into a 2 x 2 item on a 20 pitch.
    const PickupAnchor anchor{37.f / 20.f, 13.f / 20.f};
    int left = 0;
    int top = 0;

    AnchoredTopLeft(500.f, 300.f, anchor, 20.f, 20.f, left, top);
    CHECK(left == 463);
    CHECK(top == 287);

    // The same point of the item on a 40 pitch: 74 x 26 in.
    AnchoredTopLeft(500.f, 300.f, anchor, 40.f, 40.f, left, top);
    CHECK(left == 426);
    CHECK(top == 274);

    // Every whole-pixel hold on a 20 pitch round-trips exactly.
    for (int offset = 0; offset < 80; ++offset)
    {
        const PickupAnchor hold{offset / 20.f, offset / 20.f};
        AnchoredTopLeft(1000.f, 1000.f, hold, 20.f, 20.f, left, top);
        CHECK(left == 1000 - offset);
        CHECK(top == 1000 - offset);
    }
}

TEST_CASE("an item model is fitted inside its box: smaller when bigger, then moved inside")
{
    // 26 x 38 on the screen, pivot at its top centre, in a 26 x 26 cell at (100, 200): 26 / 38 smaller,
    // and it already lies inside once scaled.
    const auto tall = UI::Items::FitBoundsInBox(100.f, 200.f, 126.f, 238.f, 113.f, 200.f, 100.f, 200.f, 26.f, 26.f);
    CHECK(tall.scale == doctest::Approx(26.f / 38.f));
    CHECK(tall.dx == doctest::Approx(0.f));
    CHECK(tall.dy == doctest::Approx(0.f));
    // Fits but hangs 4 px below its cell: not scaled, moved up 4 px.
    const auto low = UI::Items::FitBoundsInBox(102.f, 206.f, 122.f, 230.f, 112.f, 218.f, 100.f, 200.f, 26.f, 26.f);
    CHECK(low.scale == doctest::Approx(1.f));
    CHECK(low.dx == doctest::Approx(0.f));
    CHECK(low.dy == doctest::Approx(-4.f));
    // Inside already: as drawn. Nothing measured: as drawn.
    const auto inside = UI::Items::FitBoundsInBox(104.f, 204.f, 120.f, 220.f, 112.f, 212.f, 100.f, 200.f, 26.f, 26.f);
    CHECK(inside.scale == doctest::Approx(1.f));
    CHECK(inside.dx == doctest::Approx(0.f));
    CHECK(inside.dy == doctest::Approx(0.f));
    CHECK(UI::Items::FitBoundsInBox(0.f, 0.f, 0.f, 0.f, 0.f, 0.f, 100.f, 200.f, 26.f, 26.f).scale == doctest::Approx(1.f));
}

TEST_CASE("an item shown alone stands in the middle of its box")
{
    // A small item drawn low and right in a large box: moved to the middle, not scaled.
    const auto small = UI::Items::CentreBoundsInBox(150.f, 270.f, 170.f, 290.f, 160.f, 285.f, 100.f, 200.f, 100.f, 60.f);
    CHECK(small.scale == doctest::Approx(1.f));
    CHECK(small.dx == doctest::Approx(-10.f));
    CHECK(small.dy == doctest::Approx(-50.f));
    // Taller than the box: scaled about its pivot to the box's height, then in the middle.
    const auto tall = UI::Items::CentreBoundsInBox(140.f, 200.f, 160.f, 320.f, 150.f, 320.f, 100.f, 200.f, 100.f, 60.f);
    CHECK(tall.scale == doctest::Approx(0.5f));
    CHECK(tall.dx == doctest::Approx(0.f));
    CHECK(tall.dy == doctest::Approx(-60.f));
    // Nothing measured: as drawn.
    const auto none = UI::Items::CentreBoundsInBox(0.f, 0.f, 0.f, 0.f, 0.f, 0.f, 100.f, 200.f, 100.f, 60.f);
    CHECK(none.dx == doctest::Approx(0.f));
    CHECK(none.dy == doctest::Approx(0.f));
}

TEST_CASE("half-cell center offset picks the cell covering the majority of a dragged item")
{
    const UI::Items::GridGeometry grid(100.f, 200.f, 20.f, 20.f, 8, 8);
    int col = -1;
    int row = -1;

    // Top-left 1 px left of column 1 (95% inside column 1): half-cell center lands in column 1, not 0.
    CHECK(grid.CellAt(119.f + grid.PitchX() * 0.5f, 219.f + grid.PitchY() * 0.5f, col, row));
    CHECK(col == 1);
    CHECK(row == 1);

    // Top-left 11 px left of column 1 (55% inside column 0): half-cell center stays in column 0.
    CHECK(grid.CellAt(109.f + grid.PitchX() * 0.5f, 209.f + grid.PitchY() * 0.5f, col, row));
    CHECK(col == 0);
    CHECK(row == 0);
}
