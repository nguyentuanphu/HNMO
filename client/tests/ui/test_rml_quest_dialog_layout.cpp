#include "stdafx.h"

#include <doctest.h>
#include "RmlLayoutFixture.h"

#include <RmlUi/Core.h>

#include <map>
#include <regex>
#include <string>

namespace
{
// The class change dialogs of one language: "Text_12" and its answers "Answer_12_Slot_0", as they stand in the file.
std::map<std::string, std::string> DialogTexts(const std::string& locale)
{
    const std::string file = UI::Tests::ReadFile(std::string(MU_LOCALIZATION_DIR) + "/Dialog." + locale + ".resx");
    const std::regex entry(R"re(<data name="([^"]+)"[^>]*>\s*<value>([^<]*)</value>)re");
    std::map<std::string, std::string> texts;
    for (auto it = std::sregex_iterator(file.begin(), file.end(), entry); it != std::sregex_iterator(); ++it)
        texts[(*it)[1].str()] = (*it)[2].str();
    return texts;
}
} // namespace

// The window used to draw rows of 37 letters without wrapping, which ran over both edges of the frame.
TEST_CASE("the class change dialogs fit their window in every theme [ui][layout]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    constexpr int AnswersPerPage = 10;
    constexpr float BandTop = 60.f, BandBottom = 230.f, PixelTolerance = 1.f;
    for (const char* theme : {"classic", "legacy", "modern"})
    {
        auto* document = fixture.Load(theme, "npc_quest");
        auto* dialogue = document->GetElementById("nq_dialogue");
        auto* message = dialogue->QuerySelector(".nq-message-line");
        auto* answers = dialogue->QuerySelector(".nq-answers");
        REQUIRE(message != nullptr);
        REQUIRE(answers != nullptr);
        // The game's text at this size; the document's own binding is not there.
        dialogue->SetProperty("font-size", "11px");
        dialogue->SetProperty("font-family", "DejaVu Sans");
        for (const char* locale : {"en", "vi"})
        {
            const auto texts = DialogTexts(locale);
            int pages = 0;
            for (const auto& [name, text] : texts)
            {
                if (name.rfind("Text_", 0) != 0 || text.empty())
                    continue;
                ++pages;
                std::string rows;
                for (int slot = 0; slot < AnswersPerPage; ++slot)
                {
                    const auto answer = texts.find("Answer_" + name.substr(5) + "_Slot_" + std::to_string(slot));
                    if (answer != texts.end() && !answer->second.empty())
                        rows += "<div class=\"nq-answer-row\">" + std::to_string(slot + 1) + ") " + answer->second + "</div>";
                }
                message->SetInnerRML(text);
                answers->SetInnerRML(rows);
                for (const bool anchored : {false, true})
                {
                    CAPTURE(theme);
                    CAPTURE(locale);
                    CAPTURE(name);
                    CAPTURE(anchored);
                    dialogue->SetClass("answers-anchored", anchored);
                    fixture.Refresh();
                    CHECK(dialogue->GetScrollWidth() <= dialogue->GetClientWidth() + PixelTolerance);
                    const float top = message->GetAbsoluteTop() - document->GetElementById("content_root")->GetAbsoluteTop();
                    CHECK(top >= BandTop - PixelTolerance);
                    CHECK(top + message->GetOffsetHeight() <= BandBottom + PixelTolerance);
                    if (!anchored)
                        CHECK(top + message->GetOffsetHeight() + answers->GetOffsetHeight() <= BandBottom + PixelTolerance);
                }
            }
            CHECK(pages > 100);
        }
        document->Close();
        fixture.Refresh();
    }
}

// What the quest asks for stands beside the items' pictures: a long name goes on in a second line inside its row.
TEST_CASE("the long names of the class change quests' items stay inside their rows in every theme [ui][layout]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    constexpr float RowHeight = 32.f, PixelTolerance = 1.f;
    for (const char* theme : {"classic", "legacy", "modern"})
    {
        CAPTURE(theme);
        auto* document = fixture.Load(theme, "npc_quest");
        auto* conditions = document->GetElementById("conditions_anchor");
        REQUIRE(conditions != nullptr);
        conditions->SetClass("hidden", false);
        conditions->SetProperty("font-size", "11px");
        conditions->SetProperty("font-family", "DejaVu Sans");
        std::string rows;
        for (const char* text : {"Lông Vũ Phượng Hoàng Bóng Tối x 1", "Kiếm gãy x 1", "Tiên Nữ Bóng Tối (Lính Tập Sự) x 0/1"})
            rows += std::string("<div class=\"nq-condition-row\"><div class=\"nq-condition-text\">") + text + "</div></div>";
        conditions->SetInnerRML(rows);
        fixture.Refresh();
        CHECK(conditions->GetScrollWidth() <= conditions->GetClientWidth() + PixelTolerance);
        for (int i = 0; i < conditions->GetNumChildren(); ++i)
        {
            CAPTURE(i);
            auto* row = conditions->GetChild(i);
            CHECK(row->GetOffsetHeight() == doctest::Approx(RowHeight).epsilon(0.02));
            CHECK(row->GetChild(0)->GetOffsetHeight() <= RowHeight + PixelTolerance);
        }
        CHECK(conditions->GetChild(0)->GetChild(0)->GetOffsetHeight() > conditions->GetChild(1)->GetChild(0)->GetOffsetHeight());
        document->Close();
        fixture.Refresh();
    }
}
