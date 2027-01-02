// Desktop style guard:
// Every player-visible window, frame, button, bar, or control in the installed desktop game
// (themes/legacy, themes/classic, themes/s9) must use game artwork (Data/Interface or Data_S9),
// never custom flat Slate boxes or procedural CSS gradients.
// Point 6 S9-only docked interfaces must stay unreachable in Season 6.3 and Classic realms,
// and Season 9 non-28 documents must not fall back to un-themed modern chrome.

#include "stdafx.h"
#include <doctest.h>

#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "RmlLayoutFixture.h"
#include "UI/RmlBridge/ThemeInheritance.h"

#include <algorithm>
#include <array>
#include <cctype>
#include <filesystem>
#include <regex>
#include <set>
#include <sstream>
#include <string>
#include <string_view>
#include <vector>

namespace
{
namespace Bridge = UI::RmlBridge;
using GameLogic::SeasonNine::ClientState;
using GameLogic::SeasonNine::RealmKey;
using GameLogic::SeasonNine::RealmSessionCache;

const std::set<std::string>& Point6S9OnlyDocuments()
{
    static const std::set<std::string> kDocs = {
        "muun_window.rcss",
        "pentagram_window.rcss",
        "gremory_case.rcss",
        "event_inventory.rcss",
        "matching_window.rcss",
        "store_search.rcss",
    };
    return kDocs;
}

std::string Trim(std::string_view sv)
{
    size_t start = 0;
    while (start < sv.size() && std::isspace(static_cast<unsigned char>(sv[start])))
        ++start;
    size_t end = sv.size();
    while (end > start && std::isspace(static_cast<unsigned char>(sv[end - 1])))
        --end;
    return std::string(sv.substr(start, end - start));
}

std::string CollapseWhitespace(std::string_view sv)
{
    std::string out;
    out.reserve(sv.size());
    bool inSpace = false;
    for (unsigned char ch : sv)
    {
        if (std::isspace(ch))
        {
            if (!inSpace && !out.empty())
                out.push_back(' ');
            inSpace = true;
        }
        else
        {
            out.push_back(static_cast<char>(ch));
            inSpace = false;
        }
    }
    if (!out.empty() && out.back() == ' ')
        out.pop_back();
    return out;
}

std::string StripComments(const std::string& text)
{
    std::string out;
    out.reserve(text.size());
    size_t i = 0;
    while (i < text.size())
    {
        if (i + 1 < text.size() && text[i] == '/' && text[i + 1] == '*')
        {
            const size_t close = text.find("*/", i + 2);
            if (close == std::string::npos)
                break;
            i = close + 2;
        }
        else
        {
            out.push_back(text[i]);
            ++i;
        }
    }
    return out;
}

bool IsZeroLengthList(std::string_view val)
{
    static const std::regex rx(R"(^\s*(?:0+(?:\.0+)?(?:px|dp|rem|em|%)?(?:\s+|$))+$)", std::regex::icase);
    return std::regex_match(val.begin(), val.end(), rx);
}

bool IsZeroOrTransparentBorder(std::string_view val)
{
    static const std::regex rxZero(
        R"(^\s*(?:none|0+(?:\.0+)?(?:px|dp)?(?:\s|$).*|.*\s+transparent\s*)$)", std::regex::icase);
    return std::regex_match(val.begin(), val.end(), rxZero);
}

bool IsTransparentBg(std::string_view val)
{
    const std::string lower = UI::Tests::Lower(Trim(val));
    if (lower == "transparent" || lower == "none" || lower == "inherit")
        return true;
    static const std::regex rxZeroAlpha(R"(^rgba\([^)]*,\s*0(?:\.0+)?\s*\)$)", std::regex::icase);
    return std::regex_match(lower, rxZeroAlpha);
}

bool ContainsBannedSlateHex(const std::string& lowerText, std::string& matchedHex)
{
    static constexpr std::array kBanned = {
        "#161b26", "#334155", "#0f172a", "#0b0d12", "#261f16", "#3a2e16", "#1e2430", "#1a140a",
    };
    for (const char* hex : kBanned)
    {
        if (lowerText.find(hex) != std::string::npos)
        {
            matchedHex = hex;
            return true;
        }
    }
    return false;
}

struct AllowEntry
{
    const char* file;
    const char* selectorPrefix;
    const char* reason;
};

// Short documented exceptions (per owner rule: dimming overlays, plain text/tooltip/list backdrops,
// native game HP/EXP/durability/status bars, accessibility focus, and Classic 0.97 DrawBarForm RGB lines).
bool IsAllowlistedRule(const std::string& theme, const std::string& file, const std::string& selector)
{
    // Shared legacy + classic exceptions (plain text backdrops, dim overlays, focus outline, game status/cooldown tints).
    static constexpr std::array kSharedLegacyClassic = {
        // Dimming overlays
        AllowEntry{"base.rcss", "#backdrop", "modal dimming backdrop"},
        AllowEntry{"char_make.rcss", "#backdrop", "screen dimming overlay"},
        AllowEntry{"igs_common.rcss", ".igs-dim", "In-Game Shop dimming overlay"},
        AllowEntry{"mini_map.rcss", ".dim", "map dimming overlay"},
        AllowEntry{"reconnect_dialog.rcss", "#dim", "reconnect dimming overlay"},
        // Plain text, tooltip, notice, debug, and list readability backdrops
        AllowEntry{"base.rcss", ".text-field", "shared plain text input backdrop"},
        AllowEntry{"battle_soccer_score.rcss", ".team-text", "plain score text backdrop"},
        AllowEntry{"char_make.rcss", ".stat-bg", "plain stat text plate"},
        AllowEntry{"char_make.rcss", ".desc-bg", "plain class description plate"},
        AllowEntry{"char_sel_main.rcss", ".info-bar", "plain character summary bar"},
        AllowEntry{"char_sel_main.rcss", ".line", "native divider line"},
        AllowEntry{"character_info.rcss", ".summary-fill", "plain character info text plate"},
        AllowEntry{"chat_command.rcss", ".cc-value-box", "plain macro text field"},
        AllowEntry{"chat_input.rcss", ".cib-whisper-field", "whisper input text tint"},
        AllowEntry{"chat_input.rcss", ".cib-chat-field", "chat input text tint"},
        AllowEntry{"chat_input.rcss", "#whisper_block", "whisper block highlight"},
        AllowEntry{"chat_log.rcss", "#chat_backdrop", "chat log text backdrop"},
        AllowEntry{"chat_log.rcss", ".chat-line--", "chat log semantic channel tint"},
        AllowEntry{"chat_log.rcss", "#panel.framed .chat-line--chat", "framed chat log line backdrop"},
        AllowEntry{"chat_room.rcss", ".scroll-pane", "chat room message scroll backdrop"},
        AllowEntry{"chat_room.rcss", ".say.t", "chat room sender color pill"},
        AllowEntry{"chat_room.rcss", ".pal", "chat room participant row hover/selection"},
        AllowEntry{"credit_win.rcss", "#panel", "full-screen black credits stage"},
        AllowEntry{"crywolf.rcss", ".notice", "crywolf notice text backdrop"},
        AllowEntry{"cursed_temple_enter.rcss", ".band-hero", "text band highlight matching native RenderColor"},
        AllowEntry{"cursed_temple_result.rcss", ".hero-row", "hero row highlight matching native RenderColor"},
        AllowEntry{"diagnostics.rcss", ".section > .section-back", "developer diagnostics overlay backdrop"},
        AllowEntry{"diagnostics.rcss", "#graph progress", "developer diagnostics frame-time meter"},
        AllowEntry{"docked_panel_frame.rcss", ".gbox-title-fill", "native docked sub-box title backdrop"},
        AllowEntry{"docked_panel_frame.rcss", ".gbox-content-fill", "native docked sub-box content backdrop"},
        AllowEntry{"duel_watch_spectators.rcss", ".box", "fallback tint under Win_Back bitmap"},
        AllowEntry{"friend_shell.rcss", ".check", "Season 2 native RGB checkbox"},
        AllowEntry{"friend_shell.rcss", ".headers", "Season 2 native RGB table header"},
        AllowEntry{"friend_shell.rcss", ".scroll-pane", "friend/mail scroll text backdrop"},
        AllowEntry{"friend_shell.rcss", ".row", "friend/mail row hover/selection"},
        AllowEntry{"gate_switch.rcss", ".gs-warning", "warning banner text backdrop"},
        AllowEntry{"gateman.rcss", "#checkbox", "native checkbox box"},
        AllowEntry{"gateman.rcss", "#fee_back", "tax fee readout text backdrop"},
        AllowEntry{"gens_ranking.rcss", ".fill", "Gens description text plate"},
        AllowEntry{"gold_bowman.rcss", "#serial_field", "serial text input plate"},
        AllowEntry{"guard_window.rcss", ".gd-", "siege guard list text/row backdrops"},
        AllowEntry{"guild_info.rcss", ".gi-", "guild table row selection"},
        AllowEntry{"guild_info.rcss", ".notice-fill", "guild notice text backdrop"},
        AllowEntry{"guild_info.rcss", ".members-", "guild member list text backdrop"},
        AllowEntry{"guild_info.rcss", ".union-", "guild union list text backdrop"},
        AllowEntry{"guild_make.rcss", "#name_field", "guild name text input tint"},
        AllowEntry{"guild_make.rcss", ".gm-cross", "guild emblem default color cell"},
        AllowEntry{"help_window.rcss", "#help_panel", "F1 help native black translucent box"},
        AllowEntry{"hud_status.rcss", ".countdown-text", "HUD timer text backdrop"},
        AllowEntry{"in_game_shop.rcss", ".igs-row.selected .igs-row-back", "shop list selection tint"},
        AllowEntry{"item_endurance.rcss", ".pet-fill", "pet frame text backdrop"},
        AllowEntry{"item_endurance.rcss", "#arrows", "elf arrow counter text backdrop"},
        AllowEntry{"item_endurance.rcss", ".durability-tip", "durability hover text backdrop"},
        AllowEntry{"item_help.rcss", "#tip_box", "native RenderTipTextList black tooltip box"},
        AllowEntry{"item_help.rcss", ".tip-line--hl-", "native item tooltip line highlights"},
        AllowEntry{"letter_read.rcss", "#header", "letter header text bar"},
        AllowEntry{"letter_read.rcss", "#body_pane", "letter body text backdrop"},
        AllowEntry{"friend_shell.rcss", ".window-shell-sprite-back", "friend shell backdrop plate"},
        AllowEntry{"friend_shell.rcss", "#tabs .", "friend shell tab button plate"},
        AllowEntry{"friend_shell.rcss", "#reject", "friend shell reject button plate"},
        AllowEntry{"friend_shell.rcss", ".btn", "friend shell action button plate"},
        AllowEntry{"my_quest_info.rcss", ".s6-", "Season 6.3 quest window list and contents plates"},
        AllowEntry{"letter_read.rcss", "#photo_slot", "character portrait backdrop"},
        AllowEntry{"letter_write.rcss", "#photo_slot", "character portrait backdrop"},
        AllowEntry{"login_scene.rcss", ".line-text", "login info text backdrop"},
        AllowEntry{"map_name.rcss", "#name_shine", "animated additive sweep over map banner bitmap"},
        AllowEntry{"master_level.rcss", ".text", "master level skill readout plate"},
        AllowEntry{"master_level_band.rcss", "#band", "master level stage strip"},
        AllowEntry{"match_status.rcss", "#result_back", "match status result text backdrop"},
        AllowEntry{"message_box_view.rcss", "#list_box", "jewel list text backdrop"},
        AllowEntry{"message_box_view.rcss", ".list-row.selected .list-row-back", "jewel list row highlight"},
        AllowEntry{"mini_map.rcss", ".hint", "mini-map hover text backdrop"},
        AllowEntry{"mix_inventory.rcss", ".mix-text", "chaos mix description text backdrop"},
        AllowEntry{"mix_inventory.rcss", ".socket-list-box", "socket option list text backdrop"},
        AllowEntry{"mix_inventory.rcss", ".socket-row.selected .socket-row-back", "socket option row highlight"},
        AllowEntry{"move_command.rcss", "#panel", "warp list translucent black backdrop"},
        AllowEntry{"move_command.rcss", ".mc-row.can-move:hover", "warp row hover highlight"},
        AllowEntry{"move_command.rcss", "#close_bar", "warp list native close strip"},
        AllowEntry{"mu_helper_common.rcss", ".mh-pane .p-fill-", "MU Helper pane text backdrop"},
        AllowEntry{"mu_helper_common.rcss", ".mh-box .b-fill", "MU Helper group text backdrop"},
        AllowEntry{"mu_helper_common.rcss", ".mh-extra-row.selected", "MU Helper extra list row selection"},
        AllowEntry{"notices.rcss", ".notice-text", "screen center notice text plate"},
        AllowEntry{"npc_dialogue.rcss", ".nd-answer-row:hover", "NPC dialogue choice hover highlight"},
        AllowEntry{"pet_info.rcss", ".pet-no-pet-msg", "empty pet status text backdrop"},
        AllowEntry{"quest_progress.rcss", ".qp-answer-row:hover", "quest answer hover highlight"},
        AllowEntry{"server_msg.rcss", "#centre", "server message text backdrop"},
        AllowEntry{"system_log.rcss", ".syslog-back", "system log text backdrop"},
        AllowEntry{"tooltip.rcss", "#tooltip_panel", "shared native RenderTipTextList black tooltip box"},
        AllowEntry{"tooltip.rcss", ".tt-line.tt-hl-", "shared tooltip line highlights"},
        AllowEntry{"trade.rcss", ".item-warning-badge", "trade item warning indicator"},
        // Game life, durability, cooldown, and castle siege status bars / tints
        AllowEntry{"castle_window.rcss", ".cw-table .t-fill", "castle table text plate"},
        AllowEntry{"castle_window.rcss", ".tax-rate-back", "tax readout plate"},
        AllowEntry{"castle_window.rcss", ".bar-", "castle gate/statue native HP & defense bars"},
        AllowEntry{"hud_status.rcss", ".countdown-text", "cooldown timer text plate"},
        AllowEntry{"hud_status.rcss", ".macro-shadow", "native pet bar shadow"},
        AllowEntry{"hud_status.rcss", ".macro-bar", "native pet HP bar"},
        AllowEntry{"hud_status.rcss", ".macro-track", "native pet HP track"},
        AllowEntry{"hud_status.rcss", ".macro-fill", "native pet HP fill"},
        AllowEntry{"item_endurance.rcss", ".icon-tint--", "worn item durability tint band"},
        AllowEntry{"item_grid.rcss", ".item-cell.", "inventory cell state & drop tint"},
        AllowEntry{"main_frame.rcss", ".cooldown-wipe", "skill cooldown wipe overlay"},
        AllowEntry{"my_inventory.rcss", ".equip-slot.", "equipped slot usability & durability tint"},
        AllowEntry{"party_list.rcss", ".card-fill", "party mini card backdrop"},
        AllowEntry{"party_list.rcss", ".card.", "party mini card defense/selection/absent tint"},
        AllowEntry{"siege_warfare.rcss", ".dot", "siege minimap guild dot"},
        AllowEntry{"siege_warfare.rcss", "#hero", "siege minimap player marker"},
        // Accessibility keyboard focus ring
        AllowEntry{"option_window.rcss", ".option-tuning-hit:focus", "keyboard focus ring"},
        // An open list lies over the rows below it: without a ground of its own both texts mix.
        AllowEntry{"option_window.rcss", ".option-dropdown-list", "opaque ground of an open list"},
    };

    // Classic 0.97 / Season 1 UI natively rendered frames, bevel lines, scroll tracks, and life bars via DrawColor().
    static constexpr std::array kClassicDrawColorOnly = {
        AllowEntry{"castle_window.rcss", ".cw-tab", "Classic 0.97 tab bottom bevel"},
        AllowEntry{"catapult.rcss", ".cp-area", "Classic 0.97 catapult sector border"},
        AllowEntry{"char_info_balloon.rcss", ".balloon-", "Classic overhead character info balloon"},
        AllowEntry{"char_make.rcss", ".arrow.blocked", "Classic blocked class arrow dim"},
        AllowEntry{"character_info.rcss", ".levelup-point-text", "Classic character stat point plate"},
        AllowEntry{"character_info.rcss", ".exp-text", "Classic EXP readout plate"},
        AllowEntry{"character_info.rcss", ".point-", "Classic point probability/text plate"},
        AllowEntry{"character_info.rcss", ".attr-lines span", "Classic stat description text plates"},
        AllowEntry{"chat_room.rcss", ".window-shell-", "Classic 0.97 DrawBarForm frame & bevel lines"},
        AllowEntry{"chat_room.rcss", "#window_shell_footer", "Classic 0.97 footer bar"},
        AllowEntry{"chat_room.rcss", "#pal_pane, #invite_pane", "Classic 0.97 bevel border line"},
        AllowEntry{"chat_room.rcss", "#footer", "Classic 0.97 input footer bevel"},
        AllowEntry{"chat_room.rcss", ".scroll-pane scrollbarvertical slidertrack", "Classic scrollbar track border"},
        AllowEntry{"docked_panel_frame.rcss", ".scroll-pane scrollbarvertical slidertrack", "Classic scrollbar track border"},
        AllowEntry{"duel_window.rcss", "#back", "Classic duel box frame"},
        AllowEntry{"friend_shell.rcss", ".window-shell-", "Classic 0.97 DrawBarForm frame & bevel lines"},
        AllowEntry{"friend_shell.rcss", ".scroll-pane scrollbarvertical slidertrack", "Classic scrollbar track border"},
        AllowEntry{"generic_confirm_dialog.rcss", ".scroll-pane scrollbarvertical slidertrack", "Classic scrollbar track border"},
        AllowEntry{"generic_menu_dialog.rcss", ".gmd-button-row scrollbarvertical", "Classic menu scrollbar"},
        AllowEntry{"gens_ranking.rcss", "#rank_back", "Classic Gens rank border"},
        AllowEntry{"gens_ranking.rcss", ".fill-desc", "Classic Gens description border"},
        AllowEntry{"guard_window.rcss", ".gd-tab", "Classic guard tab underline"},
        AllowEntry{"guild_info.rcss", ".scroll-pane scrollbarvertical slidertrack", "Classic scrollbar track border"},
        AllowEntry{"inventory_extension.rcss", ".ext-locked-page", "Classic locked extension overlay"},
        AllowEntry{"item_endurance.rcss", ".pet-frame", "Classic 0.97 native pet HP frame"},
        AllowEntry{"item_endurance.rcss", ".pet-bar", "Classic 0.97 native pet HP bar"},
        AllowEntry{"item_endurance.rcss", ".pet-name", "Classic 0.97 native pet name plate"},
        AllowEntry{"letter_read.rcss", ".window-shell-", "Classic 0.97 DrawBarForm frame & bevel lines"},
        AllowEntry{"letter_read.rcss", "#window_shell_footer", "Classic 0.97 footer bar"},
        AllowEntry{"letter_read.rcss", ".text-field", "Classic read field box"},
        AllowEntry{"letter_read.rcss", "#footer", "Classic 0.97 footer bevel"},
        AllowEntry{"letter_read.rcss", ".scroll-pane scrollbarvertical slidertrack", "Classic scrollbar track border"},
        AllowEntry{"letter_write.rcss", ".window-shell-", "Classic 0.97 DrawBarForm frame & bevel lines"},
        AllowEntry{"letter_write.rcss", "#window_shell_footer", "Classic 0.97 footer bar"},
        AllowEntry{"letter_write.rcss", ".text-field", "Classic compose text field"},
        AllowEntry{"letter_write.rcss", "#rows", "Classic 0.97 ruled compose lines"},
        AllowEntry{"letter_write.rcss", "#footer", "Classic 0.97 footer bevel"},
        AllowEntry{"login.rcss", "#classic_box .checkbox-box", "Classic 0.97 RGB remember-password checkbox"},
        AllowEntry{"main_frame.rcss", "#exp_fill", "Classic 0.97 native EXP bar fill"},
        AllowEntry{"master_level.rcss", "#back_left", "Classic master skill tree frame"},
        AllowEntry{"master_level.rcss", "#back_right", "Classic master skill tree frame"},
        AllowEntry{"match_status.rcss", "#countdown", "Classic match countdown plate"},
        AllowEntry{"message_box_view.rcss", ".scroll-pane scrollbarvertical slidertrack", "Classic scrollbar track border"},
        AllowEntry{"move_command.rcss", "#list scrollbarvertical slidertrack", "Classic scrollbar track border"},
        AllowEntry{"my_quest_info.rcss", ".tab-btn.active", "Classic quest active tab bevel"},
        AllowEntry{"my_quest_info.rcss", ".classic-", "Classic quest window list and contents plates"},
        AllowEntry{"msg_win.rcss", "#input_frame", "Classic input prompt backdrop"},
        AllowEntry{"mu_helper_common.rcss", ".mh-pane", "Classic DrawBarForm RGB border lines"},
        AllowEntry{"mu_helper_common.rcss", ".mh-box", "Classic DrawBarForm RGB border lines"},
        AllowEntry{"mu_helper_common.rcss", ".mh-check", "Classic 0.97 RGB checkbox with win_check.tga"},
        AllowEntry{"mu_helper_common.rcss", ".mh-number-plate, .mh-string-plate", "Classic input frame border"},
        AllowEntry{"mu_helper_common.rcss", ".mh-slot", "Classic skill slot frame"},
        AllowEntry{"mu_helper_config.rcss", "#mhc_body", "Classic DrawBarForm RGB border over Classic/Message_box1"},
        AllowEntry{"mu_helper_config.rcss", "#extra_list", "Classic DrawBarForm RGB border over Classic/Message_box1"},
        AllowEntry{"mu_helper_config.rcss", ".hnmo-row .checkbox-box", "Classic 0.97 RGB checkbox with win_check.tga"},
        AllowEntry{"mu_helper_skill_picker.rcss", ".mhsp-entry", "Classic skill picker cell"},
        AllowEntry{"my_inventory.rcss", ".bg-bottom", "Classic inventory bottom plate"},
        AllowEntry{"npc_shop.rcss", ".repair-money-label", "Classic repair zen plate"},
        AllowEntry{"option_window.rcss", ".option-checkbox-row .checkbox-box", "Classic 0.97 RGB checkbox with win_check.tga"},
        AllowEntry{"option_window.rcss", ".option-dropdown-list scrollbarvertical slidertrack", "Classic scrollbar track border"},
        AllowEntry{"option_window.rcss", ".scroll-pane scrollbarvertical slidertrack", "Classic scrollbar track border"},
        AllowEntry{"party_info.rcss", ".party-name.leader", "Classic leader highlight"},
        AllowEntry{"party_info.rcss", ".party-hp-bar", "Classic party HP track"},
        AllowEntry{"party_info.rcss", ".party-hp-fill", "Classic party HP fill"},
        AllowEntry{"party_list.rcss", ".card-back", "Classic mini card background"},
        AllowEntry{"party_list.rcss", ".card-health", "Classic mini card HP bar"},
        AllowEntry{"pet_info.rcss", ".frame-bottom", "Classic pet frame bottom border"},
        AllowEntry{"pet_info.rcss", ".pet-stat-text.", "Classic pet stat readout plate"},
        AllowEntry{"pet_info.rcss", ".hp-bar", "Classic pet HP bar & track"},
        AllowEntry{"quick_command.rcss", "#back", "Classic quick command box"},
        AllowEntry{"server_select.rcss", ".server-gauge-segment", "Classic 0.97 server load bar segment"},
        AllowEntry{"storage.rcss", ".bg-left", "Classic storage panel plate"},
        AllowEntry{"sys_menu.rcss", "#backdrop", "Classic system menu dimming overlay"},
        AllowEntry{"trade.rcss", ".bg-left, .bg-right", "Classic trade slot backdrop"},
        AllowEntry{"window_menu.rcss", "#back", "Classic window menu box"},
        AllowEntry{"window_menu.rcss", ".s9-back", "Classic S9 sub-menu box"},
        AllowEntry{"window_menu.rcss", ".hnmo-back", "Classic HNMO sub-menu box"},
    };

    // Season 9 allowlist: strictly limited to text/tooltip/overlay/tint rules not backed by GFx art.
    static constexpr std::array kSeasonNineOnly = {
        AllowEntry{"char_make.rcss", "#backdrop", "screen dimming overlay"},
        AllowEntry{"char_make.rcss", ".stat-bg", "plain stat text plate"},
        AllowEntry{"char_make.rcss", ".desc-bg", "plain class description plate"},
        AllowEntry{"char_sel_main.rcss", ".info-bar", "plain character summary bar"},
        AllowEntry{"char_sel_main.rcss", ".line", "native divider line"},
        AllowEntry{"item_help.rcss", ".tip-line--hl-", "native item tooltip line highlights"},
        AllowEntry{"item_help.rcss", "#tip_box", "dark ground under the tooltip picture, so that text stays readable over a bright map"},
        AllowEntry{"s9_windows.rcss", "#tooltip_panel.s9w-tooltip", "dark ground under the tooltip picture, so that text stays readable over a bright map"},
        AllowEntry{"notices.rcss", ".notice-text", "screen center notice text plate"},
        AllowEntry{"s9_frames.rcss", ".s9-frame .item-cell.tint-normal", "inventory slot occupied tint"},
        AllowEntry{"s9_frames.rcss", ".s9-frame #skill_slots .selected", "selected skill slot tint"},
        AllowEntry{"s9_frames.rcss", ".s9-frame .skill-cell:hover", "skill grid hover highlight"},
        AllowEntry{"s9_frames.rcss", ".s9-frame .skill-cell.selected", "selected skill highlight ring"},
        AllowEntry{"s9_frames.rcss", ".s9-frame #skill_grid .skill-cell:nth-child(n+21)", "inactive skill row dim"},
        AllowEntry{"s9_frames.rcss", "#panel.s9-frame[data-model=\"generic_confirm_dialog\"]", "modal dimming backdrop"},
        AllowEntry{"trade.rcss", "#panel.s9-frame #your_confirm.checked", "partner trade accepted green highlight"},
        AllowEntry{"trade.rcss", "#panel.s9-frame #my_confirm.waiting", "trade warning red cooldown highlight"},
        AllowEntry{"trade.rcss", "#panel.s9-frame .item-warning-badge", "modified trade item warning pill"},
        AllowEntry{"mix_inventory.rcss", "#panel.s9-frame .socket-row.selected .socket-row-back", "selected socket slot highlight"},
        AllowEntry{"s9_windows.rcss", ".s9w-option_window .option-dropdown-list", "opaque ground of an open list"},
        AllowEntry{"friend_shell.rcss", "#panel", "friend shell panel frame"},
        AllowEntry{"friend_shell.rcss", ".check", "friend shell checkbox box"},
        AllowEntry{"friend_shell.rcss", ".headers", "friend shell column header bar"},
        AllowEntry{"friend_shell.rcss", ".scroll-pane", "friend shell scroll list backdrop"},
        AllowEntry{"friend_shell.rcss", ".row", "friend shell row hover and selection tint"},
    };

    const auto matches = [&](const AllowEntry& e) {
        return file == e.file && selector.rfind(e.selectorPrefix, 0) == 0;
    };
    if (theme == "s9")
        return std::any_of(kSeasonNineOnly.begin(), kSeasonNineOnly.end(), matches);
    if (std::any_of(kSharedLegacyClassic.begin(), kSharedLegacyClassic.end(), matches))
        return true;
    if (theme == "classic")
        return std::any_of(kClassicDrawColorOnly.begin(), kClassicDrawColorOnly.end(), matches);
    return false;
}

std::vector<std::string> CheckThemeRcssRules(const std::filesystem::path& rmlRoot, const std::string& theme)
{
    std::vector<std::string> violations;
    const std::filesystem::path dir = rmlRoot / "themes" / theme;
    std::vector<std::filesystem::path> files;
    for (const auto& entry : std::filesystem::directory_iterator(dir))
    {
        if (entry.is_regular_file() && entry.path().extension() == ".rcss")
            files.push_back(entry.path());
    }
    std::sort(files.begin(), files.end());

    const std::regex ruleRx(R"(([^{}@]+)\{([^{}]*)\})");
    for (const auto& path : files)
    {
        const std::string filename = path.filename().string();
        if (theme != "s9" && Point6S9OnlyDocuments().contains(filename))
            continue;

        const std::string raw = UI::Tests::ReadFile(path);
        const std::string lowerRaw = UI::Tests::Lower(raw);
        std::string bannedHex;
        if (ContainsBannedSlateHex(lowerRaw, bannedHex))
        {
            violations.push_back(theme + "/" + filename + ": contains banned flat Slate/dark hex " + bannedHex);
        }

        const std::string clean = StripComments(raw);
        for (auto it = std::sregex_iterator(clean.begin(), clean.end(), ruleRx); it != std::sregex_iterator(); ++it)
        {
            const std::string selector = CollapseWhitespace((*it)[1].str());
            const std::string body = (*it)[2].str();
            if (selector.empty())
                continue;

            std::vector<std::string> flatProps;
            std::istringstream decls(body);
            for (std::string decl; std::getline(decls, decl, ';');)
            {
                const size_t colon = decl.find(':');
                if (colon == std::string::npos)
                    continue;
                const std::string prop = UI::Tests::Lower(Trim(std::string_view(decl).substr(0, colon)));
                const std::string val = Trim(std::string_view(decl).substr(colon + 1));
                const std::string lowerVal = UI::Tests::Lower(val);

                if (prop == "decorator" &&
                    (lowerVal.find("linear-gradient(") != std::string::npos ||
                     lowerVal.find("radial-gradient(") != std::string::npos))
                {
                    flatProps.push_back("decorator=gradient");
                }
                else if (prop == "background-color" && !IsTransparentBg(val))
                {
                    flatProps.push_back("background-color=" + val);
                }
                else if ((prop == "border" || prop == "border-top" || prop == "border-bottom" ||
                          prop == "border-left" || prop == "border-right") &&
                         !IsZeroOrTransparentBorder(val))
                {
                    flatProps.push_back(prop + "=" + val);
                }
                else if ((prop == "border-width" || prop == "border-top-width" || prop == "border-bottom-width" ||
                          prop == "border-left-width" || prop == "border-right-width") &&
                         !IsZeroLengthList(val))
                {
                    flatProps.push_back(prop + "=" + val);
                }
                else if (prop == "border-radius" && !IsZeroLengthList(val))
                {
                    flatProps.push_back("border-radius=" + val);
                }
            }

            if (!flatProps.empty() && !IsAllowlistedRule(theme, filename, selector))
            {
                std::string summary;
                for (size_t i = 0; i < flatProps.size(); ++i)
                    summary += (i ? ", " : "") + flatProps[i];
                violations.push_back(theme + "/" + filename + " [" + selector + "] => " + summary);
            }
        }
    }
    return violations;
}
} // namespace

TEST_CASE("desktop legacy, classic and s9 themes have no un-allowlisted flat boxes, borders or gradients [ui][styling][guard]")
{
    const std::filesystem::path root = MU_RMLUI_DIR;
    for (const std::string& theme : {"legacy", "classic", "s9"})
    {
        CAPTURE(theme);
        const std::vector<std::string> violations = CheckThemeRcssRules(root, theme);
        std::string joinedViolations;
        for (const std::string& v : violations)
            joinedViolations += "\n  " + v;
        CAPTURE(joinedViolations);
        CHECK(violations.empty());
    }
}

TEST_CASE("desktop theme sprites resolve in game data and s9 non-28 docs use real game artwork [ui][styling][data][guard]")
{
    const std::filesystem::path root = MU_RMLUI_DIR;
    const std::filesystem::path dataInterface = std::filesystem::path(MU_DATA_DIR) / "Interface";
    const std::regex srcRx(R"rcss(src:\s*"?([^"\s;)]+\.(?:tga|jpg|png))"?)rcss", std::regex::icase);

    for (const std::string& theme : {"legacy", "classic", "s9"})
    {
        const std::filesystem::path themeDir = root / "themes" / theme;
        for (const auto& entry : std::filesystem::directory_iterator(themeDir))
        {
            if (!entry.is_regular_file() || entry.path().extension() != ".rcss")
                continue;
            const std::string raw = UI::Tests::ReadFile(entry.path());
            for (auto it = std::sregex_iterator(raw.begin(), raw.end(), srcRx); it != std::sregex_iterator(); ++it)
            {
                const std::string spec = (*it)[1].str();
                if (spec.rfind("../../../", 0) != 0)
                    continue;
                std::string rel = spec.substr(9);
                const std::string ext = UI::Tests::Lower(std::filesystem::path(rel).extension().string());
                if (ext == ".tga")
                    rel = rel.substr(0, rel.size() - 4) + ".OZT";
                else if (ext == ".jpg")
                    rel = rel.substr(0, rel.size() - 4) + ".OZJ";

                const std::filesystem::path expected = dataInterface / rel;
                CAPTURE(entry.path().filename().string());
                CAPTURE(expected.generic_string());
                CHECK(std::filesystem::exists(expected));
                if (theme == "s9")
                {
                    const std::string s9Key = UI::Tests::Lower("interface/" + std::filesystem::path(rel).generic_string());
                    CAPTURE(s9Key);
                    CHECK(UI::Tests::SeasonNineFiles().count(s9Key) == 1);
                }
            }
        }
    }

    // Verify S9 Point 7: non-28 theme overrides exist cleanly and never fall back to Base=modern flat boxes.
    const Bridge::ThemeInheritance season(root / "themes/s9");
    REQUIRE(season.IsValid());
    CHECK(season.Section("Looks").size() == 28);

    const auto checkS9File = [&](const std::string& rel, const std::vector<std::string>& requiredTokens) {
        const std::filesystem::path file = root / "themes/s9" / rel;
        CAPTURE(rel);
        REQUIRE(std::filesystem::exists(file));
        const std::string text = UI::Tests::ReadFile(file);
        for (const std::string& tok : requiredTokens)
        {
            CAPTURE(tok);
            CHECK(text.find(tok) != std::string::npos);
        }
    };
    checkS9File("remember_password_prompt.rml", {"remember_password_prompt.rcss", "data-model=\"remember_password_prompt\""});
    checkS9File("remember_password_prompt.rcss", {"s9tex://popupfield01.png", "s9tex://popup_line_m.png", "s9tex://btn_m01.png"});
    checkS9File("item_help.rcss", {"s9tex://tooltip_bg01.png", "s9tex://tooltip_bg09.png"});
    checkS9File("master_level_band.rcss", {"../../../newui_msgbox_back.jpg"});
    checkS9File("notices.rcss", {".notice-text", "rgba(0, 0, 0, 128)"});
    checkS9File("title_scene.rcss", {"../../../lo_lo.jpg"});
}

TEST_CASE("Point 6 S9-only docked interfaces remain unreachable in Season 6.3 and Classic realms [ui][season][guard]")
{
    const RealmKey prevRealm = RealmSessionCache::Instance().ActiveRealm();
    const uint16_t prevPort = RealmSessionCache::Instance().ActiveConnectPort();

    RealmSessionCache::Instance().SwitchRealm(RealmKey::SeasonSix, 44406);
    CHECK_FALSE(ClientState().IsSeasonNineRealm());
    CHECK_FALSE(ClientState().IsClassicRealm());

    RealmSessionCache::Instance().SwitchRealm(RealmKey::Classic, 44426);
    CHECK_FALSE(ClientState().IsSeasonNineRealm());

    RealmSessionCache::Instance().SwitchRealm(RealmKey::SeasonNine, 44408);
    // ResetRealm restores m_isSeasonNineRealm until server handshake; restore prior state.
    RealmSessionCache::Instance().SwitchRealm(prevRealm, prevPort);

    const std::filesystem::path srcDir = MU_CLIENT_SOURCE_DIR;
    const std::string winSys = UI::Tests::ReadFile(srcDir / "UI/Core/WindowSystem.cpp");
    const std::string winMenu = UI::Tests::ReadFile(srcDir / "UI/Dialogs/WindowMenu.cpp");
    const std::string shortcuts = UI::Tests::ReadFile(srcDir / "UI/Hnmo/HnmoShortcutWindows.cpp");

    for (const char* iface : {
             "INTERFACE_MUUN",
             "INTERFACE_PENTAGRAM",
             "INTERFACE_GREMORY_CASE",
             "INTERFACE_EVENT_INVENTORY",
             "INTERFACE_MATCHING",
             "INTERFACE_STORE_SEARCH",
         })
    {
        CAPTURE(iface);
        CHECK(winSys.find(iface) != std::string::npos);
    }
    CHECK(winSys.find("if (!GameLogic::SeasonNine::ClientState().IsSeasonNineRealm())") != std::string::npos);
    CHECK(winMenu.find("IsSeasonNineRealm()") != std::string::npos);
    CHECK(shortcuts.find("OnSeasonNine") != std::string::npos);
}

TEST_CASE("Desktop Legacy, Classic, and S9 artwork regression fixes remain intact [ui][styling][guard]")
{
    const std::filesystem::path root = MU_RMLUI_DIR;

    // 1. Pre-game remember-password & credit overlap fix + game artwork
    const std::string legacyLogin = UI::Tests::ReadFile(root / "themes/legacy/login.rcss");
    CHECK(legacyLogin.find(".login-below") != std::string::npos);
    CHECK(legacyLogin.find("top: 252rem;") != std::string::npos);
    CHECK(legacyLogin.find(".developer-credit") != std::string::npos);
    const std::string legacyPrompt = UI::Tests::ReadFile(root / "themes/legacy/remember_password_prompt.rcss");
    CHECK(legacyPrompt.find("../../../newui_item_table01(L).tga") != std::string::npos);
    CHECK(legacyPrompt.find("../../../newui_msgbox_back.jpg") != std::string::npos);
    CHECK(legacyPrompt.find("../../../newui_separate_Line.jpg") != std::string::npos);

    // 2. Server-select PvP notice block flow + gauge sprite across themes
    for (const char* theme : {"legacy", "classic", "s9", "modern"})
    {
        const std::string ssel = UI::Tests::ReadFile(root / "themes" / theme / "server_select.rcss");
        CAPTURE(theme);
        CHECK(ssel.find("#pvp_notice") != std::string::npos);
        CHECK(ssel.find(".pvp-line") != std::string::npos);
        CHECK(ssel.find("display: block;") != std::string::npos);
        if (std::string_view(theme) == "legacy" || std::string_view(theme) == "s9")
            CHECK(ssel.find("../../../server_b2_loding.jpg") != std::string::npos);
    }

    // 3. In-game Shop buy radio & send-gift transparent inputs
    CHECK(UI::Tests::ReadFile(root / "themes/legacy/igs_buy_select.rcss").find("../../../InGameShop/ingame_pack_check.tga") !=
          std::string::npos);
    CHECK(UI::Tests::ReadFile(root / "themes/legacy/igs_send_gift.rcss").find("background-color: transparent;") !=
          std::string::npos);
    CHECK(UI::Tests::ReadFile(root / "igs_send_gift.rml").find("igs-recipient-fit") != std::string::npos);

    // 4. Legacy & Classic Option Window, MU Helper Config, Checkboxes, Alert Dots, Confirm/Menu Chrome
    CHECK(UI::Tests::ReadFile(root / "themes/legacy/mu_helper_common.rcss").find("../../../op2_ch.tga") !=
          std::string::npos);
    CHECK(UI::Tests::ReadFile(root / "themes/legacy/hnmo_window.rcss").find("../../../op2_ch.tga") != std::string::npos);

    const std::string legacyMainFrame = UI::Tests::ReadFile(root / "themes/legacy/main_frame.rcss");
    CHECK(legacyMainFrame.find("../../../win_letter.jpg") != std::string::npos);
    CHECK(legacyMainFrame.find("#ffd700") == std::string::npos);

    const std::string legacyOpt = UI::Tests::ReadFile(root / "themes/legacy/option_window.rcss");
    CHECK(legacyOpt.find("../../../newui_guildmakeeditbox.tga") != std::string::npos);
    CHECK(legacyOpt.find("../../../Master_arrow(R).tga") != std::string::npos);

    const std::string classicOpt = UI::Tests::ReadFile(root / "themes/classic/option_window.rcss");
    CHECK(classicOpt.find("../../../Classic/Level_box.jpg") != std::string::npos);
    CHECK(classicOpt.find("../../../Classic/Message_box1_440x300.jpg") != std::string::npos);
    CHECK(classicOpt.find("token(surface-control)") == std::string::npos);

    const std::string legacyMhc = UI::Tests::ReadFile(root / "themes/legacy/mu_helper_config.rcss");
    CHECK(legacyMhc.find("../../../MacroUI/MacroUI_InputNumber.tga") != std::string::npos);
    CHECK(legacyMhc.find("../../../newui_guild_tab04.tga") != std::string::npos);

    const std::string classicMhc = UI::Tests::ReadFile(root / "themes/classic/mu_helper_config.rcss");
    CHECK(classicMhc.find("../../../Classic/Message_box1.jpg") != std::string::npos);
    CHECK(classicMhc.find("../../../win_check.tga") != std::string::npos);

    CHECK(UI::Tests::ReadFile(root / "themes/legacy/generic_confirm_dialog.rcss").find("../../../newui_Bar_switch01.jpg") !=
          std::string::npos);
    CHECK(UI::Tests::ReadFile(root / "themes/classic/generic_confirm_dialog.rcss").find("../../../Classic/Progress_back.jpg") !=
          std::string::npos);
    CHECK(UI::Tests::ReadFile(root / "themes/legacy/generic_menu_dialog.rcss").find("legacy-scroll-track") !=
          std::string::npos);
}
