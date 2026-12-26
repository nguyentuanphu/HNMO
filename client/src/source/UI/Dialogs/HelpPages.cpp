#include "stdafx.h"
#include "UI/Dialogs/HelpPages.h"

#include "I18N/All.h"
#include "Core/Utilities/StringUtils.h"
#include "UI/Hnmo/HnmoShortcutWindows.h"
#include "UI/Hnmo/HnmoWindowCommon.h"

namespace
{
// F1..F4, then the rest of the shipped key list.
const wchar_t* const* const kShippedKeyTexts[] = {
    &I18N::Game::F1HelpOnOff,
    &I18N::Game::F2ChatWindowOnOff,
    &I18N::Game::F3WhisperModeWindowOnOff,
    &I18N::Game::F4AdjustChatWindowSize,
    &I18N::Game::EnterChattingMode,
    &I18N::Game::CCharacterInfo,
    &I18N::Game::IVInventory,
    &I18N::Game::PPartyWindow,
    &I18N::Game::GGuildWindow,
    &I18N::Game::QUseHealingPotion,
    &I18N::Game::WUseManaPotion,
    &I18N::Game::EUseAntidote,
    &I18N::Game::ShiftCharacterLockupKey,
    &I18N::Game::CtrlNumSetHotKeysForSkills,
    &I18N::Game::NumUseSkillHotKeys,
    &I18N::Game::AltShowDroppedItems,
    &I18N::Game::AltItemsSelectItemsInPrimaryOrder,
    &I18N::Game::CtrlClickPvPModeAttackOtherPlayers,
    &I18N::Game::PrintScreenSaveScreenshots,
};
constexpr int kFunctionKeyTextsBeforeExtras = 4;
constexpr int kShippedKeyTextCount = static_cast<int>(std::size(kShippedKeyTexts));

const wchar_t* const* const kChattingTexts[] = {
    &I18N::Game::TabSwitchToTheIDWindow,
    &I18N::Game::RightClickOnMsgWhisperingID,
    &I18N::Game::UpDownViewChattingHistory,
    &I18N::Game::PageUPPageDNScrollMessage,
    &I18N::Game::MsgMessageToPartyMembers,
    &I18N::Game::MsgMessageToGuildMembers,
    &I18N::Game::MsgPostingToGuildMembers,
    &I18N::Game::MsgMakeMessageAppearLonger,
    &I18N::Game::TradePointingPlayerTrade,
    &I18N::Game::PartyPointingPlayerFormAParty,
    &I18N::Game::GuildPointingPlayerFormAGuild,
    &I18N::Game::WarGuildNameDeclareGuildWar,
    &I18N::Game::ItemNameItemInfo,
    &I18N::Game::WarpWorldWarpToAnotherWorld,
    &I18N::Game::FilterWord1Word2ViewChatsWithWord,
    &I18N::Game::MoveCursorDownAdjustChatWindow,
};

void AddHalfSpacer(std::vector<UI::Help::PageLine>& lines)
{
    UI::Help::PageLine line;
    line.halfSpacer = true;
    lines.push_back(std::move(line));
}

void AddText(std::vector<UI::Help::PageLine>& lines, const wchar_t* text, bool heading = false)
{
    UI::Help::PageLine line;
    line.text = text;
    line.heading = heading;
    lines.push_back(std::move(line));
}

void AddKeyFunctionLines(std::vector<UI::Help::PageLine>& lines)
{
    for (int i = 0; i < kFunctionKeyTextsBeforeExtras; ++i)
        AddText(lines, *kShippedKeyTexts[i]);

    // Engine-added camera/MU Helper hotkey entries, inserted between F4 and the shipped entries.
    const wchar_t* const extraHelpLines[] = {
        I18N::Game::F8ToggleMonsterHPBar, I18N::Game::F9Toggle3DCamera,   I18N::Game::F10LockUnlockCameraZoom,
        I18N::Game::F11ResetCameraView,   I18N::Game::HomeToggleMUHelper,
    };
    for (const wchar_t* line : extraHelpLines)
        AddText(lines, line);

    for (int i = kFunctionKeyTextsBeforeExtras; i < kShippedKeyTextCount; ++i)
        AddText(lines, *kShippedKeyTexts[i]);
}

std::wstring Localized(const char* en, const char* vi)
{
    return StringUtils::NarrowToWide(mu::ui::hnmo::Tx(en, vi).c_str());
}

// The windows this realm offers, each with its key.
void AddWindowKeyLines(std::vector<UI::Help::PageLine>& lines)
{
    AddText(lines, (L"U : " + Localized("Menu with all windows", "Menu có mọi cửa sổ")).c_str());
    for (const auto& shortcut : mu::ui::hnmo::kWindowShortcuts)
    {
        if (!mu::ui::hnmo::ShortcutOffered(shortcut))
            continue;
        const std::string line = std::string(shortcut.key) + " : " + mu::ui::hnmo::ShortcutName(shortcut);
        AddText(lines, StringUtils::NarrowToWide(line.c_str()).c_str());
    }
}
} // namespace

std::vector<UI::Help::PageLine> UI::Help::BuildPage(int page)
{
    std::vector<PageLine> lines;
    AddHalfSpacer(lines);

    if (page == KeyFunctionPage)
    {
        AddText(lines, I18N::Game::KeyFunction, true);
        AddHalfSpacer(lines);
        AddKeyFunctionLines(lines);
        AddText(lines, (L"F1 : " + Localized("Press again for the keys of all windows",
                                             "Bấm lần nữa để xem phím của mọi cửa sổ")).c_str());
    }
    else if (page == WindowKeyPage)
    {
        AddText(lines, PageTitle(page).c_str(), true);
        AddHalfSpacer(lines);
        AddWindowKeyLines(lines);
    }
    else
    {
        AddText(lines, I18N::Game::ChattingInstructions, true);
        AddHalfSpacer(lines);
        for (const wchar_t* const* text : kChattingTexts)
            AddText(lines, *text);
    }

    AddHalfSpacer(lines);
    return lines;
}

std::wstring UI::Help::PageTitle(int page)
{
    if (page == WindowKeyPage)
        return Localized("Window keys", "Phím mở cửa sổ");
    return page == KeyFunctionPage ? I18N::Game::KeyFunction : I18N::Game::ChattingInstructions;
}

UI::Help::ColumnHeadings UI::Help::PageColumnHeadings(int page)
{
    return {page == ChattingPage ? I18N::Game::HelpCommandColumn : I18N::Game::HelpKeyColumn,
            I18N::Game::HelpFunctionColumn};
}

namespace
{
std::wstring Trimmed(const std::wstring& text)
{
    constexpr const wchar_t* Blanks = L" 	";
    const size_t first = text.find_first_not_of(Blanks);
    if (first == std::wstring::npos)
        return {};
    return text.substr(first, text.find_last_not_of(Blanks) - first + 1);
}
} // namespace

UI::Help::KeyLine UI::Help::SplitKeyLine(const std::wstring& text)
{
    // The lines name their key before ":" ("F1 : Help On/Off"), " - " ("F8 - Toggle Monster HP Bar") or "->"
    // ("Move cursor down-> Adjust chat window"); the first of them splits.
    size_t split = std::wstring::npos;
    size_t length = 0;
    for (const wchar_t* separator : {L":", L" - ", L"->"})
    {
        const size_t at = text.find(separator);
        if (at < split)
        {
            split = at;
            length = std::char_traits<wchar_t>::length(separator);
        }
    }
    if (split == std::wstring::npos)
        return {{}, Trimmed(text)};
    std::wstring key = Trimmed(text.substr(0, split));
    if (key.empty())
        return {{}, Trimmed(text)};
    return {std::move(key), Trimmed(text.substr(split + length))};
}
