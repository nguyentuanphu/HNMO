#include "stdafx.h"
#include "GameLogic/SeasonNine/PentagramTexts.h"

#include <algorithm>
#include <array>
#include <utility>

namespace GameLogic::SeasonNine
{
namespace
{
constexpr int HighestRate = 10000;
constexpr int FirstBagSlot = 12;
constexpr int BagWidth = 8;

struct TranslatedText
{
    std::string_view english;
    std::string_view vietnamese;
};

// The server sends the option names in English; these are the Vietnamese ones, without the kind of fight.
constexpr TranslatedText OptionNames[] = {
    {"Elemental Dmg +%d", "Sát thương nguyên tố +%d"},
    {"Elemental Dmg -%d%%", "Giảm sát thương nguyên tố %d%%"},
    {"Elemental Damage +%d%%", "Sát thương nguyên tố +%d%%"},
    {"Elemental Damage Absorb %d%%", "Hấp thụ sát thương nguyên tố %d%%"},
    {"+%d%% Attack Against Fire Element", "+%d%% tấn công hệ Lửa"},
    {"+%d%% Attack Against Water Element", "+%d%% tấn công hệ Nước"},
    {"+%d%% Attack Against Earth Element", "+%d%% tấn công hệ Đất"},
    {"+%d%% Attack Against Wind Element", "+%d%% tấn công hệ Gió"},
    {"+%d%% Attack Against Dark Element", "+%d%% tấn công hệ Bóng tối"},
    {"+%d%% Defense Against Fire Element", "+%d%% phòng thủ trước hệ Lửa"},
    {"+%d%% Defense Against Water Element", "+%d%% phòng thủ trước hệ Nước"},
    {"+%d%% Defense Against Earth Element", "+%d%% phòng thủ trước hệ Đất"},
    {"+%d%% Defense Against Wind Element", "+%d%% phòng thủ trước hệ Gió"},
    {"+%d%% Defense Against Dark Element", "+%d%% phòng thủ trước hệ Bóng tối"},
    {"Elemental Attack Dmg +%d", "Sát thương tấn công nguyên tố +%d"},
    {"Ranged Elemental Attack Dmg +%d", "Sát thương nguyên tố tầm xa +%d"},
    {"Melee Elemental Attack Dmg +%d", "Sát thương nguyên tố cận chiến +%d"},
    {"Elemental Critical Rate +%d%%", "Tỉ lệ chí mạng nguyên tố +%d%%"},
    {"Elemental Defense +%d", "Phòng thủ nguyên tố +%d"},
    {"Ranged Elemental Defense +%d", "Phòng thủ nguyên tố tầm xa +%d"},
    {"Melee Elemental Defense +%d", "Phòng thủ nguyên tố cận chiến +%d"},
    {"Elemental Attack Success Rate +%d%%", "Tỉ lệ đánh trúng nguyên tố +%d%%"},
    {"Elemental Defense Success Rate +%d%%", "Tỉ lệ tránh đòn nguyên tố +%d%%"},
    {"Elemental Debuff Success Rate +%d%%", "Tỉ lệ gây hiệu ứng xấu nguyên tố +%d%%"},
    {"Strength +%d", "Sức mạnh +%d"},
    {"Agility +%d", "Nhanh nhẹn +%d"},
    {"Energy +%d", "Năng lượng +%d"},
    {"Stamina +%d", "Thể lực +%d"},
    {"Maximum HP +%d", "HP tối đa +%d"},
    {"Maximum Mana +%d", "Mana tối đa +%d"},
    {"Maximum AG +%d", "AG tối đa +%d"},
    {"Maximum SP +%d", "SD tối đa +%d"},
    {"Elemental Attack Excellent Rate +%d%%", "Tỉ lệ sát thương hoàn hảo nguyên tố +%d%%"},
    {"Additional Elemental Occurence Chance +%d%%", "Tỉ lệ thêm hiệu ứng nguyên tố +%d%%"},
};

constexpr TranslatedText SetOptions[] = {
    {"Elemental damage +10%", "Sát thương nguyên tố +10%"},
    {"Elemental defense +10%", "Phòng thủ nguyên tố +10%"},
    {"Chance of a critical elemental hit +10%", "Tỉ lệ chí mạng nguyên tố +10%"},
    {"5% of your defense counts as elemental defense", "5% phòng thủ tính thêm vào phòng thủ nguyên tố"},
    {"1% of your damage counts as elemental damage", "1% sát thương tính thêm vào sát thương nguyên tố"},
    {"5% less damage from the stronger element", "Giảm 5% sát thương từ hệ khắc mình"},
    {"5% less elemental damage", "Giảm 5% sát thương nguyên tố"},
};

struct ResultText
{
    std::string_view result;
    const char* english;
    const char* vietnamese;
};

constexpr ResultText Results[] = {
    {"Ok", "Done.", "Đã xong."},
    {"Disabled", "The pentagram system is off.", "Hệ thống ngũ hành đang tắt."},
    {"InvalidItem", "That item can't be used here.", "Không dùng được vật phẩm này."},
    {"Occupied", "That slot is already taken.", "Ô này đã có đồ."},
    {"Empty", "Nothing is there.", "Ô này đang trống."},
    {"ElementMismatch", "The element (or rank) doesn't match.", "Nguyên tố (hoặc bậc) không khớp."},
    {"BagFull", "Make room in your bag first.", "Hãy dọn chỗ trong túi đồ trước."},
    {"SaveFailed", "It couldn't be saved; nothing changed. Please try again.",
     "Không lưu được, chưa có gì thay đổi. Vui lòng thử lại."},
    {"WrongPlace", "Do this at the pentagram NPC (or in a safe zone).",
     "Hãy làm ở NPC ngũ hành (hoặc trong vùng an toàn)."},
    {"NotEnoughZen", "Not enough Zen.", "Không đủ Zen."},
    {"MaximumReached", "It is already at its highest level or rank.", "Đã đạt cấp hoặc bậc cao nhất."},
    {"Failed", "The mix failed.", "Ghép thất bại."},
    {"Broken", "The errtel broke while being taken out.", "Errtel đã vỡ khi tháo ra."},
    {"TermsChanged",
     "The price, chance, place or items changed since you looked. Nothing was done; check the details again.",
     "Giá, tỉ lệ, địa điểm hoặc vật phẩm đã thay đổi từ lúc bạn xem. Chưa làm gì; hãy xem lại chi tiết."},
    {"MissingMaterials", "A material is missing (or locked). Nothing was taken.",
     "Thiếu vật liệu (hoặc vật liệu đang bị khóa). Chưa mất gì."},
    {"Busy", "Close the trade or mix window first.", "Hãy đóng cửa sổ giao dịch hoặc ghép đồ trước."},
    {"ErrtelsInside", "Take all Errtels out of the pentagram first.", "Hãy tháo hết Errtel ra khỏi ngũ hành trước."},
};

// Replaces the first `from` of the text; whether there was one.
bool ReplaceFirst(std::string& text, std::string_view from, std::string_view to)
{
    const std::size_t at = text.find(from);
    if (at == std::string::npos)
        return false;
    text.replace(at, from.size(), to);
    return true;
}

// A name without a translation stays as the server sent it.
std::string OptionName(const std::string& name, bool vi)
{
    if (!vi)
        return name;
    std::string plain = name;
    const char* fight = ReplaceFirst(plain, " (in PvP)", "")     ? " (PvP)"
                        : ReplaceFirst(plain, " (in Raids)", "") ? " (đánh quái)"
                                                                 : "";
    const auto* found = std::ranges::find(OptionNames, std::string_view(plain), &TranslatedText::english);
    return found == std::end(OptionNames) ? name : std::string(found->vietnamese) + fight;
}

std::string RateText(int rate)
{
    std::string text = std::to_string(rate / 100);
    if (const int rest = rate % 100; rest != 0)
    {
        text += rest < 10 ? ".0" : ".";
        text += std::to_string(rest % 10 == 0 ? rest / 10 : rest);
    }
    return text + "%";
}

std::string ZenText(std::int64_t zen)
{
    std::string text = std::to_string(zen);
    for (std::size_t at = text.size(); at > 3; at -= 3)
        text.insert(at - 3, ",");
    return text + " Zen";
}

// A bag slot as "row r, column c".
std::string BagSlotText(int slot, bool vi)
{
    const int index = std::max(0, slot - FirstBagSlot);
    return (vi ? "hàng " : "row ") + std::to_string(index / BagWidth + 1) + (vi ? ", cột " : ", column ") +
           std::to_string(index % BagWidth + 1);
}

std::string OptionsText(const ErrtelEntry& errtel, bool vi)
{
    std::string text = ElementName(errtel.element, vi);
    for (std::size_t i = 0; i < errtel.options.size(); ++i)
        text += (i == 0 ? ": " : ", ") + ErrtelOptionText(errtel.options[i], vi);
    return text;
}

std::string MaterialsText(const std::vector<PentagramMaterial>& materials)
{
    std::string text;
    for (const auto& material : materials)
    {
        text += (text.empty() ? "" : ", ") + material.name + " " + std::to_string(material.have) + "/" +
                std::to_string(material.need);
    }
    return text;
}

std::string MissingText(const std::vector<PentagramMaterial>& materials, bool vi)
{
    std::string text;
    for (const auto& material : materials)
    {
        if (material.have < material.need)
            text += (text.empty() ? "" : ", ") + material.name + " x" + std::to_string(material.need - material.have);
    }
    return text.empty() ? text : (vi ? "Còn thiếu: " : "Still missing: ") + text + ".";
}

PentagramCard StartCard(PentagramCard::Kind kind, const PentagramTerms& terms, int slot, int index, bool vi)
{
    PentagramCard card;
    card.kind = kind;
    card.slot = slot;
    card.index = index;
    card.terms = terms.terms;
    card.lines.push_back((vi ? "Giá: " : "Price: ") + ZenText(terms.zen));
    card.lines.push_back((vi ? "Tỉ lệ thành công: " : "Success rate: ") + RateText(terms.successRate));
    return card;
}

std::string PlaceLine(const PentagramStateData& state, bool vi)
{
    if (state.mixNpc <= 0)
        return vi ? "Địa điểm: trong vùng an toàn" : "Where: in a safe zone";
    if (state.mixNpcName.empty())
        return vi ? "Địa điểm: tại NPC ngũ hành" : "Where: at the pentagram NPC";
    return (vi ? "Địa điểm: đứng cạnh " : "Where: next to ") + state.mixNpcName;
}

std::string MaterialsLine(const std::vector<PentagramMaterial>& materials, bool vi)
{
    return (vi ? "Vật liệu (có/cần): " : "Materials (have/need): ") + MaterialsText(materials);
}

const PentagramBagEntry* FindErrtel(const PentagramStateData& state, int slot)
{
    const auto found = std::ranges::find_if(state.items, [slot](const PentagramBagEntry& item)
                                            { return item.slot == slot && !item.isPentagram; });
    return found == state.items.end() ? nullptr : &*found;
}

std::optional<PentagramCard> ExtractCard(const PentagramStateData& state, int place, bool vi)
{
    const auto& worn = state.worn;
    if (!state.hasWorn || place < 0 || place >= static_cast<int>(worn.extract.size()) || !worn.extract[place] ||
        !worn.hasErrtel[place])
        return std::nullopt;
    const PentagramTerms& terms = *worn.extract[place];
    PentagramCard card = StartCard(PentagramCard::Kind::Extract, terms, 0, place, vi);
    card.title = vi ? "Tháo Errtel ra" : "Take the Errtel out";
    card.lines.push_back(PlaceLine(state, vi));
    card.lines.push_back((vi ? "Ô " : "Slot ") + std::to_string(place + 1) + ": " +
                         OptionsText(worn.errtels[place], vi));
    const std::string risk = RateText(HighestRate - terms.successRate);
    card.warning =
        vi ? "Có " + risk + " khả năng Errtel bị VỠ và mất vĩnh viễn; Zen mất dù thế nào."
           : "There is a " + risk + " chance the Errtel BREAKS and is lost for good; the Zen is taken either way.";
    return card;
}

std::optional<PentagramCard> LevelUpCard(const PentagramStateData& state, int slot, bool vi)
{
    const PentagramBagEntry* item = FindErrtel(state, slot);
    if (item == nullptr || !item->levelUp)
        return std::nullopt;
    const PentagramUpgrade& upgrade = *item->levelUp;
    PentagramCard card = StartCard(PentagramCard::Kind::LevelUp, upgrade, slot, 0, vi);
    card.title = vi ? "Nâng cấp Errtel" : "Level up the Errtel";
    card.lines.push_back(PlaceLine(state, vi));
    card.lines.push_back(ErrtelLabel(item->errtel, vi) + ", " + BagSlotText(slot, vi));
    if (!upgrade.materials.empty())
        card.lines.push_back(MaterialsLine(upgrade.materials, vi));
    card.lines.push_back((vi ? "Thành công: mọi dòng lên +" : "Success: every option goes to +") +
                         std::to_string(upgrade.to));
    card.warning = upgrade.materials.empty()
                       ? (vi ? "Thất bại vẫn mất Zen. Errtel không bị mất."
                             : "A failure still takes the Zen. The Errtel itself is not lost.")
                       : (vi ? "Thất bại vẫn mất Zen và vật liệu. Errtel không bị mất."
                             : "A failure still takes the Zen and the materials. The Errtel itself is not lost.");
    card.blocked = MissingText(upgrade.materials, vi);
    return card;
}

std::optional<PentagramCard> RankUpCard(const PentagramStateData& state, int slot, bool vi)
{
    const PentagramBagEntry* item = FindErrtel(state, slot);
    if (item == nullptr || !item->rankUp)
        return std::nullopt;
    const PentagramUpgrade& upgrade = *item->rankUp;
    const PentagramBagEntry* partner = upgrade.partnerSlot > 0 ? FindErrtel(state, upgrade.partnerSlot) : nullptr;
    if (upgrade.materials.empty() && partner == nullptr)
        return std::nullopt;
    PentagramCard card = StartCard(PentagramCard::Kind::RankUp, upgrade, slot, upgrade.partnerSlot, vi);
    card.title = vi ? "Nâng bậc Errtel" : "Rank up the Errtel";
    card.lines.push_back(PlaceLine(state, vi));
    card.lines.push_back(ErrtelLabel(item->errtel, vi) + ", " + BagSlotText(slot, vi));
    if (!upgrade.materials.empty())
        card.lines.push_back(MaterialsLine(upgrade.materials, vi));
    else
        card.lines.push_back((vi ? "Errtel phụ bị dùng hết: " : "Second Errtel used up: ") +
                             ErrtelLabel(partner->errtel, vi) + ", " + BagSlotText(upgrade.partnerSlot, vi));
    const std::string rank = std::to_string(upgrade.to);
    card.lines.push_back(vi ? "Thành công: lên bậc " + rank + ", thêm một dòng ngẫu nhiên +0"
                            : "Success: rank " + rank + ", one more random option at +0");
    card.warning =
        !upgrade.materials.empty()
            ? (vi ? "Vật liệu và Zen MẤT dù thành công hay thất bại. Errtel không bị mất."
                  : "The materials and the Zen are LOST whether it succeeds or not. The Errtel itself is not lost.")
            : (vi ? "Errtel phụ sẽ MẤT dù thành công hay thất bại, và Zen cũng mất."
                  : "The second Errtel is LOST whether it succeeds or not, and the Zen is taken either way.");
    card.blocked = MissingText(upgrade.materials, vi);
    return card;
}

std::string MixTitle(const PentagramMixEntry& mix, bool vi)
{
    if (mix.usesPentagram)
        return (vi ? "Phân rã " : "Break down ") + mix.pentagramName + " (" + ElementName(mix.pentagramElement, vi) +
               ")";
    if (mix.results.size() == 1)
        return (vi ? "Ghép " : "Make ") + mix.results.front().name;
    return vi ? "Ghép Errtel" : "Make an Errtel";
}

std::optional<PentagramCard> MixCard(const PentagramStateData& state, int slot, int number, bool vi)
{
    const auto mix = std::ranges::find_if(state.mixes, [slot, number](const PentagramMixEntry& entry)
                                          { return entry.slot == slot && entry.mix == number; });
    if (mix == state.mixes.end())
        return std::nullopt;
    PentagramCard card = StartCard(PentagramCard::Kind::Mix, *mix, slot, number, vi);
    card.title = MixTitle(*mix, vi);
    card.lines.push_back((vi ? "Địa điểm: đứng cạnh " : "Where: next to ") +
                         (state.mixNpcName.empty() ? std::string("Adniel") : state.mixNpcName));
    if (mix->usesPentagram)
        card.lines.push_back((vi ? "Ngũ hành bị dùng hết: " : "Pentagram used up: ") + BagSlotText(slot, vi));
    card.lines.push_back(MaterialsLine(mix->materials, vi));
    int total = 0;
    for (const auto& result : mix->results)
        total += result.share;
    std::string results;
    for (const auto& result : mix->results)
    {
        results += (results.empty() ? "" : ", ") + result.name;
        if (mix->results.size() > 1 && total > 0)
            results +=
                " " +
                RateText(static_cast<int>((static_cast<std::int64_t>(result.share) * HighestRate + total / 2) / total));
    }
    card.lines.push_back((vi ? "Thành công nhận: " : "A success gives: ") + results);
    card.warning = vi ? "Vật liệu và Zen MẤT dù thành công hay thất bại."
                      : "The materials and the Zen are LOST whether it succeeds or not.";
    card.blocked = mix->hasErrtels ? (vi ? "Hãy tháo hết Errtel ra khỏi ngũ hành này trước."
                                         : "Take all Errtels out of this pentagram first.")
                                   : MissingText(mix->materials, vi);
    return card;
}
} // namespace

const char* ElementName(int element, bool vietnamese)
{
    static constexpr const char* English[] = {"None", "Fire", "Water", "Earth", "Wind", "Darkness"};
    static constexpr const char* Vietnamese[] = {"Không", "Lửa", "Nước", "Đất", "Gió", "Bóng tối"};
    const int known = element >= 1 && element <= 5 ? element : 0;
    return vietnamese ? Vietnamese[known] : English[known];
}

std::vector<int> ElementsByStrength(int own)
{
    // Each element is strong against the next one: fire, darkness, wind, earth, water, and fire again.
    static constexpr std::array<int, 5> Ring = {1, 5, 4, 3, 2};
    const auto* found = std::ranges::find(Ring, own);
    if (found == Ring.end())
        return {};
    const int at = static_cast<int>(found - Ring.begin());
    std::vector<int> elements;
    for (const int step : {4, 3, 0, 2, 1})
        elements.push_back(Ring[(at + step) % Ring.size()]);
    return elements;
}

ElementBonus BonusAgainst(const PentagramWornEntry& worn, int element)
{
    ElementBonus bonus;
    const std::size_t places = std::min(worn.errtels.size(), static_cast<std::size_t>(std::max(0, worn.usable)));
    for (std::size_t place = 0; place < places; ++place)
    {
        for (const auto& option : worn.errtels[place].options)
        {
            if (option.index == 9 + element || option.index == 109 + element)
                bonus.attack += option.value;
            else if (option.index == 59 + element || option.index == 159 + element)
                bonus.defense += option.value;
        }
    }
    return bonus;
}

std::string ErrtelOptionText(const ErrtelOptionEntry& option, bool vietnamese)
{
    std::string text = OptionName(option.name, vietnamese);
    if (ReplaceFirst(text, "%d", std::to_string(option.value)))
        ReplaceFirst(text, "%%", "%");
    else
        text += " " + std::to_string(option.value);
    return text + " (+" + std::to_string(option.level) + ")";
}

std::string ErrtelLabel(const ErrtelEntry& errtel, bool vietnamese)
{
    std::string text = std::string("Errtel ") + ElementName(errtel.element, vietnamese) + (vietnamese ? " B" : " R") +
                       std::to_string(errtel.options.size());
    for (const auto& option : errtel.options)
        text += " +" + std::to_string(option.level);
    return text;
}

std::vector<std::string> PentagramLines(const PentagramWornEntry& worn, const PentagramItemName& itemName,
                                        bool vietnamese)
{
    std::vector<std::string> lines{itemName(worn.number) + " (" + ElementName(worn.element, vietnamese) + ")"};
    for (const auto& option : worn.set)
    {
        if (option.option < 1 || option.option > static_cast<int>(std::size(SetOptions)))
            continue;
        const TranslatedText& texts = SetOptions[option.option - 1];
        std::string text = (vietnamese ? "Bộ: " : "Set: ") + std::string(vietnamese ? texts.vietnamese : texts.english);
        if (!option.active)
        {
            text += vietnamese ? " (cần " : " (needs ";
            for (std::size_t i = 0; i < option.needs.size(); ++i)
            {
                const auto& need = option.needs[i];
                text += (i == 0 ? "" : ", ") + itemName(need.number) + (vietnamese ? " bậc " : " rank ") +
                        std::to_string(need.rank) + " +" + std::to_string(need.level);
            }
            text += ")";
        }
        lines.push_back(std::move(text));
    }

    for (int place = 0; place < worn.usable && place < static_cast<int>(worn.errtels.size()); ++place)
    {
        const std::string number = std::to_string(place + 1) + ". ";
        if (!worn.hasErrtel[place])
        {
            lines.push_back(number + (vietnamese ? "trống" : "empty"));
            continue;
        }
        lines.push_back(number + itemName(worn.errtels[place].number));
        for (const auto& option : worn.errtels[place].options)
            lines.push_back("- " + ErrtelOptionText(option, vietnamese));
    }
    return lines;
}

std::string PentagramResultText(std::string_view result, bool vietnamese)
{
    const auto* found = std::ranges::find(Results, result, &ResultText::result);
    if (found == std::end(Results))
        return {};
    return vietnamese ? found->vietnamese : found->english;
}

std::optional<PentagramCard> MakePentagramCard(const PentagramStateData& state, PentagramCard::Kind kind, int slot,
                                               int index, bool vietnamese)
{
    if (!state.enabled || !state.hasTerms)
        return std::nullopt;
    switch (kind)
    {
    case PentagramCard::Kind::Extract:
        return ExtractCard(state, index, vietnamese);
    case PentagramCard::Kind::LevelUp:
        return LevelUpCard(state, slot, vietnamese);
    case PentagramCard::Kind::RankUp:
        return RankUpCard(state, slot, vietnamese);
    case PentagramCard::Kind::Mix:
        return MixCard(state, slot, index, vietnamese);
    }
    return std::nullopt;
}

bool IsStillOffered(const PentagramStateData& state, const PentagramCard& card)
{
    const auto now = MakePentagramCard(state, card.kind, card.slot, card.index, false);
    return now && now->blocked.empty() && now->terms == card.terms && now->slot == card.slot &&
           now->index == card.index;
}

std::string MixLabel(const PentagramMixEntry& mix, bool vietnamese)
{
    if (mix.usesPentagram)
        return std::string(vietnamese ? "Phân rã (" : "Break down (") + ElementName(mix.pentagramElement, vietnamese) +
               ")";
    return MixTitle(mix, vietnamese);
}
} // namespace GameLogic::SeasonNine
