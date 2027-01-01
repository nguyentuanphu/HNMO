#include "UI/Dialogs/ConfirmDialogLineSplit.h"
#include "doctest.h"

TEST_CASE("SplitConfirmDialogLine splits # and ## delimiters into separate lines")
{
    const auto plain = mu::ui::dialog::SplitConfirmDialogLine("Simple text");
    REQUIRE(plain.size() == 1);
    CHECK(plain[0] == "Simple text");

    const auto empty = mu::ui::dialog::SplitConfirmDialogLine("");
    REQUIRE(empty.size() == 1);
    CHECK(empty[0].empty());

    const auto split = mu::ui::dialog::SplitConfirmDialogLine("First sentence.##Second sentence.#Third.");
    REQUIRE(split.size() == 3);
    CHECK(split[0] == "First sentence.");
    CHECK(split[1] == "Second sentence.");
    CHECK(split[2] == "Third.");
}
