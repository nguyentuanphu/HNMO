#include "stdafx.h"
#include "UI/Windows/PentagramWindow.h"

#include "Audio/DSPlaySound.h"
#include "Core/Utilities/StringUtils.h"
#include "Engine/Object/ZzzInventory.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "I18N/All.h"
#include "Network/Server/WSclient.h"
#include "UI/Core/WindowManager.h"
#include "UI/Core/WindowSystem.h"
#include "UI/Dialogs/GenericConfirmDialog.h"
#include "UI/Dialogs/GenericMenuDialog.h"
#include "UI/Inventory/InventoryCtrl.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlElementBox.h"
#include "UI/RmlBridge/RmlNativeTextSize.h"
#include "UI/RmlBridge/RmlPanelGeometry.h"
#include "UI/RmlBridge/RmlPointer.h"
#include "UI/RmlBridge/RmlSyncField.h"
#include "UI/Hnmo/HnmoWindowCommon.h"

#include <RmlUi/Core/ElementDocument.h>

#include <algorithm>
#include <utility>

namespace mu::ui::window
{
using hnmo::Tx;

namespace
{
namespace SeasonNine = GameLogic::SeasonNine;
using Card = SeasonNine::PentagramCard;

constexpr int ItemGroup = 12;
constexpr int PlaceCount = 5;
constexpr int ChoicesPerPage = 5;
constexpr const char* DialogTag = "pentagram";

enum Tab
{
    TabEffects = 0,
    TabElements = 1,
    TabMixes = 2,
};

// The command's actions which need no confirmation.
enum Action : BYTE
{
    ActionRequest = 1,
    ActionWear = 2,
    ActionTakeOff = 3,
    ActionAttach = 4,
};

void Send(int action, int slot = 0, int index = 0, std::uint32_t terms = 0)
{
    if (SocketClient == nullptr)
        return;
    SocketClient->ToGameServer()->SendHnmoPentagramCommand(static_cast<BYTE>(action), static_cast<BYTE>(slot),
                                                           static_cast<BYTE>(index), terms);
}

const SeasonNine::PentagramStateData& State()
{
    return SeasonNine::ClientState().Pentagram();
}

int ItemType(int number)
{
    return ItemGroup * MAX_ITEM_INDEX + number;
}

std::string ItemName(int number)
{
    return StringUtils::WideToNarrow(GetItemNameText(ItemType(number), 0).c_str());
}

void ShowMessage(const std::string& text)
{
    if (!text.empty() && g_pSystemLogBox != nullptr)
        g_pSystemLogBox->AddText(StringUtils::NarrowToWide(text).c_str(), TYPE_SYSTEM_MESSAGE);
}

void ShowResult(const char* result)
{
    ShowMessage(SeasonNine::PentagramResultText(result, hnmo::IsVietnamese()));
}

bool IsUsablePlace(int place)
{
    const auto& worn = State().worn;
    return State().hasWorn && place >= 0 && place < worn.usable && place < static_cast<int>(worn.hasErrtel.size());
}

void Drawn(const SeasonNine::PentagramStateData& state, Rml::ElementDocument* document, const char* id, int number)
{
    Rml::Element* box = document->GetElementById(id);
    Rml::Vector2f offset;
    Rml::Vector2f size;
    if (state.loaded && box != nullptr && UI::RmlBridge::DrawnContentBox(*box, offset, size))
        RenderItem3DInBox(offset.x, offset.y, size.x, size.y, ItemType(number), 0, 0, 0);
}
} // namespace

CPentagramWindow::CPentagramWindow() = default;

CPentagramWindow::~CPentagramWindow()
{
    Release();
}

bool CPentagramWindow::Create(CManager* pNewUIMng)
{
    if (pNewUIMng == nullptr)
    {
        return false;
    }

    m_pNewUIMng = pNewUIMng;
    m_pNewUIMng->AddUIObj(INTERFACE_PENTAGRAM, this);
    BuildRmlUi();
    Show(false);
    return true;
}

void CPentagramWindow::Release()
{
    if (m_pNewUIMng != nullptr)
    {
        m_pNewUIMng->RemoveUIObj(this);
        m_pNewUIMng = nullptr;
    }

    m_RmlView.Release();
}

void CPentagramWindow::OpenningProcess()
{
    m_PendingClose = false;
    m_Click = Click::None;
    m_HoverPlace = -1;
    m_Tab = State().open && State().generation != m_SeenGeneration ? TabMixes : TabEffects;
    Send(ActionRequest);
}

void CPentagramWindow::ClosingProcess()
{
    m_PendingClose = false;
    m_Click = Click::None;
    m_Items.Disable();
}

bool CPentagramWindow::UpdateMouseEvent()
{
    return !IsVisible() || !UI::RmlBridge::IsPointerOver(m_RmlView.Document());
}

bool CPentagramWindow::UpdateKeyEvent()
{
    if (IsVisible() && IsPress(VK_ESCAPE))
    {
        g_pNewUISystem->Hide(INTERFACE_PENTAGRAM);
        PlayBuffer(SOUND_CLICK01);
        return false;
    }

    return true;
}

bool CPentagramWindow::Update()
{
    if (m_PendingClose)
    {
        m_PendingClose = false;
        if (IsVisible())
        {
            g_pNewUISystem->Hide(INTERFACE_PENTAGRAM);
            PlayBuffer(SOUND_CLICK01);
        }
        return true;
    }

    DoClick();
    SyncRmlModel();
    return true;
}

bool CPentagramWindow::Render()
{
    return true;
}

void CPentagramWindow::BuildRmlUi()
{
    m_RmlView.Ensure();
}

void CPentagramWindow::BindRmlModel(Rml::DataModelConstructor& c, PentagramRmlModel& model)
{
    c.Bind("text_px", &model.textPx);
    c.Bind("title", &model.title);
    c.Bind("status_note", &model.statusNote);
    c.Bind("exit_tooltip", &model.exitTooltip);
    c.Bind("effects_label", &model.effectsLabel);
    c.Bind("elements_label", &model.elementsLabel);
    c.Bind("mixes_label", &model.mixesLabel);
    c.Bind("weak_label", &model.weakLabel);
    c.Bind("own_label", &model.ownLabel);
    c.Bind("strong_label", &model.strongLabel);
    c.Bind("choose_label", &model.chooseLabel);
    c.Bind("tab", &model.tab);
    c.Bind("ready", &model.ready);
    c.Bind("has_worn", &model.hasWorn);
    c.Bind("has_mixes", &model.hasMixes);
    c.Bind("worn_summary", &model.wornSummary);
    c.Bind("middle_action", &model.middleAction);
    c.Bind("middle_hint", &model.middleHint);

    auto place = c.RegisterStruct<PentagramPlaceUi>();
    place.RegisterMember("index", &PentagramPlaceUi::index);
    place.RegisterMember("open", &PentagramPlaceUi::open);
    place.RegisterMember("occupied", &PentagramPlaceUi::occupied);
    place.RegisterMember("rank", &PentagramPlaceUi::rank);
    place.RegisterMember("fits", &PentagramPlaceUi::fits);
    place.RegisterMember("refuses", &PentagramPlaceUi::refuses);
    place.RegisterMember("label", &PentagramPlaceUi::label);
    place.RegisterMember("action", &PentagramPlaceUi::action);
    place.RegisterMember("hint", &PentagramPlaceUi::hint);
    c.RegisterArray<std::vector<PentagramPlaceUi>>();
    c.Bind("places", &model.places);

    c.RegisterArray<std::vector<Rml::String>>();
    c.Bind("lines", &model.lines);

    auto element = c.RegisterStruct<PentagramElementUi>();
    element.RegisterMember("element", &PentagramElementUi::element);
    element.RegisterMember("name", &PentagramElementUi::name);
    element.RegisterMember("attack", &PentagramElementUi::attack);
    element.RegisterMember("defense", &PentagramElementUi::defense);
    c.RegisterArray<std::vector<PentagramElementUi>>();
    c.Bind("elements", &model.elements);

    auto mix = c.RegisterStruct<PentagramMixUi>();
    mix.RegisterMember("label", &PentagramMixUi::label);
    mix.RegisterMember("kind", &PentagramMixUi::kind);
    mix.RegisterMember("slot", &PentagramMixUi::slot);
    mix.RegisterMember("index", &PentagramMixUi::index);
    c.RegisterArray<std::vector<PentagramMixUi>>();
    c.Bind("mixes", &model.mixes);

    c.BindEventCallback("pentagram_tab",
                        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
                        {
                            if (!args.empty())
                                m_Tab = args[0].Get<int>();
                        });
    c.BindEventCallback("pentagram_middle", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
                        { m_Click = Click::Middle; });
    c.BindEventCallback("pentagram_place",
                        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
                        {
                            if (args.empty())
                                return;
                            m_Click = Click::Place;
                            m_ClickPlace = args[0].Get<int>();
                        });
    c.BindEventCallback("pentagram_hover", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
                        { m_HoverPlace = args.empty() ? -1 : args[0].Get<int>(); });
    c.BindEventCallback("pentagram_mix",
                        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
                        {
                            if (args.size() < 3)
                                return;
                            m_Click = Click::Mix;
                            m_ClickMix = {{}, args[0].Get<int>(), args[1].Get<int>(), args[2].Get<int>()};
                        });
    c.BindEventCallback("pentagram_exit",
                        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { m_PendingClose = true; });
}

void CPentagramWindow::SyncRmlModel()
{
    BuildRmlUi();
    if (!m_RmlView.Document())
    {
        return;
    }

    UI::RmlBridge::SyncDocumentVisibilityInFront(m_RmlView.Document(), IsVisible());
    if (!IsVisible())
    {
        m_Items.Disable();
        return;
    }

    UI::RmlBridge::SyncNativeTextSize(m_RmlView.Binder());
    auto& binder = m_RmlView.Binder();
    const auto& s = State();
    if (s.generation != m_SeenGeneration)
    {
        m_SeenGeneration = s.generation;
        // The player talked to the mix NPC.
        if (s.open)
            m_Tab = TabMixes;
    }

    PentagramRmlModel next;
    next.ready = s.loaded && s.enabled;
    next.hasWorn = next.ready && s.hasWorn;
    next.hasMixes = next.ready && s.hasTerms;
    next.tab = m_Tab == TabMixes && !next.hasMixes ? TabEffects : m_Tab;
    if (!s.loaded)
        next.statusNote = Tx("Loading...", "Đang tải...");
    else if (!s.enabled)
        next.statusNote = Tx("The pentagram system is off in this realm.", "Hệ thống ngũ hành đang tắt ở máy chủ này.");
    if (next.ready)
    {
        SyncPlaces(next);
        SyncLists(next);
    }

    SyncField(binder, &PentagramRmlModel::title, "title", Tx("Pentagram", "Ngũ hành"));
    SyncField(binder, &PentagramRmlModel::statusNote, "status_note", std::move(next.statusNote));
    SyncField(binder, &PentagramRmlModel::exitTooltip, "exit_tooltip", StringUtils::WideToNarrow(I18N::Game::Close388));
    SyncField(binder, &PentagramRmlModel::effectsLabel, "effects_label", Tx("Effects", "Hiệu quả"));
    SyncField(binder, &PentagramRmlModel::elementsLabel, "elements_label", Tx("Elements", "Nguyên tố"));
    SyncField(binder, &PentagramRmlModel::mixesLabel, "mixes_label", Tx("Mixes", "Ghép"));
    SyncField(binder, &PentagramRmlModel::weakLabel, "weak_label", Tx("Weak against", "Yếu trước"));
    SyncField(binder, &PentagramRmlModel::ownLabel, "own_label", Tx("Your own", "Của bạn"));
    SyncField(binder, &PentagramRmlModel::strongLabel, "strong_label", Tx("Strong against", "Mạnh trước"));
    SyncField(binder, &PentagramRmlModel::chooseLabel, "choose_label", Tx("Choose", "Chọn"));
    SyncField(binder, &PentagramRmlModel::tab, "tab", next.tab);
    SyncField(binder, &PentagramRmlModel::ready, "ready", next.ready);
    SyncField(binder, &PentagramRmlModel::hasWorn, "has_worn", next.hasWorn);
    SyncField(binder, &PentagramRmlModel::hasMixes, "has_mixes", next.hasMixes);
    SyncField(binder, &PentagramRmlModel::wornSummary, "worn_summary", std::move(next.wornSummary));
    SyncField(binder, &PentagramRmlModel::middleAction, "middle_action", std::move(next.middleAction));
    SyncField(binder, &PentagramRmlModel::middleHint, "middle_hint", std::move(next.middleHint));
    SyncField(binder, &PentagramRmlModel::places, "places", std::move(next.places));
    SyncField(binder, &PentagramRmlModel::lines, "lines", std::move(next.lines));
    SyncField(binder, &PentagramRmlModel::elements, "elements", std::move(next.elements));
    SyncField(binder, &PentagramRmlModel::mixes, "mixes", std::move(next.mixes));
    m_Items.Sync(m_RmlView.Document()->GetElementById("pg_items"), next.hasWorn);
}

void CPentagramWindow::SyncPlaces(PentagramRmlModel& next) const
{
    const bool vi = hnmo::IsVietnamese();
    const auto& s = State();
    next.middleAction = s.hasWorn ? Tx("Take off", "Tháo ra") : Tx("Wear", "Đeo");
    next.middleHint = s.hasWorn ? ItemName(s.worn.number) + " (" + SeasonNine::ElementName(s.worn.element, vi) + ")\n" +
                                      next.middleAction
                                : Tx("Wear a pentagram", "Đeo ngũ hành");
    next.wornSummary = s.hasWorn ? ItemName(s.worn.number) + " (" + SeasonNine::ElementName(s.worn.element, vi) + ")"
                                 : Tx("No pentagram is worn.", "Chưa đeo ngũ hành.");
    const auto* held = m_HoverPlace >= 0 ? HeldEntry() : nullptr;
    const bool holding = m_HoverPlace >= 0 && CInventoryCtrl::GetPickedItem() != nullptr;
    for (int i = 0; i < PlaceCount; ++i)
    {
        PentagramPlaceUi& place = next.places[i];
        place.index = i;
        place.open = IsUsablePlace(i);
        if (!place.open)
            continue;
        const std::string number = std::to_string(i + 1) + ". ";
        place.occupied = s.worn.hasErrtel[i];
        if (place.occupied)
        {
            const auto& errtel = s.worn.errtels[i];
            place.rank = static_cast<int>(errtel.options.size());
            place.action = Tx("Take out", "Tháo ra");
            place.label = number + SeasonNine::ErrtelLabel(errtel, vi);
            place.hint = ItemName(errtel.number);
            for (const auto& option : errtel.options)
                place.hint += "\n" + SeasonNine::ErrtelOptionText(option, vi);
        }
        else
        {
            place.action = Tx("Put in", "Gắn");
            place.label = number + Tx("empty", "trống");
            place.hint = Tx("Put an Errtel in", "Gắn Errtel");
        }
        if (holding && i == m_HoverPlace)
        {
            place.fits = !place.occupied && held != nullptr && !held->isPentagram && held->element == s.worn.element;
            place.refuses = !place.fits;
        }
    }
}

void CPentagramWindow::SyncLists(PentagramRmlModel& next) const
{
    const bool vi = hnmo::IsVietnamese();
    const auto& s = State();
    if (s.hasWorn)
    {
        next.lines = SeasonNine::PentagramLines(s.worn, ItemName, vi);
        for (const int element : SeasonNine::ElementsByStrength(s.worn.element))
        {
            const auto bonus = SeasonNine::BonusAgainst(s.worn, element);
            next.elements.push_back({element, SeasonNine::ElementName(element, vi),
                                     "+" + std::to_string(bonus.attack) + "%",
                                     "+" + std::to_string(bonus.defense) + "%"});
        }
    }
    else
    {
        next.lines.push_back(next.wornSummary);
    }

    if (!s.hasTerms)
        return;
    next.mixes.push_back({Tx("Level up an Errtel", "Nâng cấp Errtel"), static_cast<int>(Card::Kind::LevelUp), 0, 0});
    next.mixes.push_back({Tx("Rank up an Errtel", "Nâng bậc Errtel"), static_cast<int>(Card::Kind::RankUp), 0, 0});
    for (const auto& mix : s.mixes)
        next.mixes.push_back({SeasonNine::MixLabel(mix, vi), static_cast<int>(Card::Kind::Mix), mix.slot, mix.mix});
}

void CPentagramWindow::DrawItems()
{
    Rml::ElementDocument* document = m_RmlView.Document();
    const auto& s = State();
    if (document == nullptr || !s.hasWorn)
        return;
    Drawn(s, document, "pg_middle_item", s.worn.number);
    for (int i = 0; i < PlaceCount; ++i)
    {
        if (IsUsablePlace(i) && s.worn.hasErrtel[i])
            Drawn(s, document, ("pg_item_" + std::to_string(i)).c_str(), s.worn.errtels[i].number);
    }
}

int CPentagramWindow::TakeHeldItem()
{
    CPickedItem* held = CInventoryCtrl::GetPickedItem();
    const int slot =
        held != nullptr && held->GetSourceStorageType() == STORAGE_TYPE::INVENTORY ? held->GetSourceLinealPos() : -1;
    CInventoryCtrl::BackupPickedItem();
    return slot;
}

const SeasonNine::PentagramBagEntry* CPentagramWindow::HeldEntry()
{
    CPickedItem* held = CInventoryCtrl::GetPickedItem();
    if (held == nullptr || held->GetSourceStorageType() != STORAGE_TYPE::INVENTORY)
        return nullptr;
    const auto& items = State().items;
    const int slot = held->GetSourceLinealPos();
    const auto found = std::ranges::find(items, slot, &SeasonNine::PentagramBagEntry::slot);
    return found == items.end() ? nullptr : &*found;
}

void CPentagramWindow::DoClick()
{
    const Click click = std::exchange(m_Click, Click::None);
    if (click == Click::None || !State().loaded || !State().enabled)
        return;
    PlayBuffer(SOUND_CLICK01);
    if (click == Click::Middle)
        ClickMiddle();
    else if (click == Click::Place)
        ClickPlace(m_ClickPlace);
    else
        ClickMix(m_ClickMix);
}

void CPentagramWindow::ClickMiddle()
{
    const auto& s = State();
    if (CInventoryCtrl::GetPickedItem() != nullptr)
    {
        const auto* entry = HeldEntry();
        const bool isPentagram = entry != nullptr && entry->isPentagram;
        const int slot = TakeHeldItem();
        if (s.hasWorn)
            ShowResult("Occupied");
        else if (!isPentagram)
            ShowResult("InvalidItem");
        else
            Send(ActionWear, slot);
        return;
    }
    if (s.hasWorn)
    {
        Send(ActionTakeOff);
        return;
    }

    std::vector<std::wstring> labels;
    std::vector<int> slots;
    for (const auto& item : s.items)
    {
        if (!item.isPentagram)
            continue;
        labels.push_back(StringUtils::NarrowToWide(ItemName(item.number) + " (" +
                                                   SeasonNine::ElementName(item.element, hnmo::IsVietnamese()) + ")"));
        slots.push_back(item.slot);
    }
    if (slots.empty())
    {
        ShowMessage(Tx("There is no pentagram in your bag.", "Trong túi không có ngũ hành."));
        return;
    }
    Choose(StringUtils::NarrowToWide(Tx("Wear a pentagram", "Đeo ngũ hành")), std::move(labels),
           [slots](int chosen) { Send(ActionWear, slots[chosen]); });
}

void CPentagramWindow::ClickPlace(int place)
{
    if (!IsUsablePlace(place))
        return;
    const auto& s = State();
    const bool occupied = s.worn.hasErrtel[place];
    if (CInventoryCtrl::GetPickedItem() != nullptr)
    {
        const auto* entry = HeldEntry();
        const bool isErrtel = entry != nullptr && !entry->isPentagram;
        const bool sameElement = isErrtel && entry->element == s.worn.element;
        const int slot = TakeHeldItem();
        if (occupied)
            ShowResult("Occupied");
        else if (!isErrtel)
            ShowResult("InvalidItem");
        else if (!sameElement)
            ShowResult("ElementMismatch");
        else
            Send(ActionAttach, slot, place);
        return;
    }
    if (occupied)
    {
        ShowCard(Card::Kind::Extract, 0, place);
        return;
    }

    const bool vi = hnmo::IsVietnamese();
    std::vector<std::wstring> labels;
    std::vector<int> slots;
    for (const auto& item : s.items)
    {
        if (item.isPentagram || item.element != s.worn.element)
            continue;
        labels.push_back(StringUtils::NarrowToWide(SeasonNine::ErrtelLabel(item.errtel, vi)));
        slots.push_back(item.slot);
    }
    if (slots.empty())
    {
        const std::string element = SeasonNine::ElementName(s.worn.element, vi);
        ShowMessage(vi ? "Trong túi không có Errtel hệ " + element + "."
                       : "There is no Errtel of the element " + element + " in your bag.");
        return;
    }
    Choose(StringUtils::NarrowToWide(Tx("Put an Errtel in", "Gắn Errtel")), std::move(labels),
           [slots, place](int chosen) { Send(ActionAttach, slots[chosen], place); });
}

void CPentagramWindow::ClickMix(const PentagramMixUi& row)
{
    const auto kind = static_cast<Card::Kind>(row.kind);
    if (kind == Card::Kind::Mix)
    {
        ShowCard(kind, row.slot, row.index);
        return;
    }

    const bool levelUp = kind == Card::Kind::LevelUp;
    std::vector<std::wstring> labels;
    std::vector<int> slots;
    for (const auto& item : State().items)
    {
        if (item.isPentagram || !(levelUp ? item.levelUp : item.rankUp))
            continue;
        labels.push_back(StringUtils::NarrowToWide(SeasonNine::ErrtelLabel(item.errtel, hnmo::IsVietnamese())));
        slots.push_back(item.slot);
    }
    if (slots.empty())
    {
        ShowMessage(
            levelUp ? Tx("No Errtel in your bag can be levelled up.", "Trong túi không có Errtel nào nâng cấp được.")
                    : Tx("No Errtel in your bag can be ranked up.", "Trong túi không có Errtel nào nâng bậc được."));
        return;
    }
    Choose(StringUtils::NarrowToWide(levelUp ? Tx("Level up an Errtel", "Nâng cấp Errtel")
                                             : Tx("Rank up an Errtel", "Nâng bậc Errtel")),
           std::move(labels), [this, kind, slots](int chosen) { ShowCard(kind, slots[chosen], 0); });
}

void CPentagramWindow::Choose(std::wstring title, std::vector<std::wstring> labels, std::function<void(int)> chosen,
                              int from)
{
    const int count = static_cast<int>(labels.size());
    const int end = std::min(count, from + ChoicesPerPage);
    GenericMenuConfig menu;
    menu.id = "pentagram";
    menu.title = title;
    menu.highlightTitle = true;
    for (int i = from; i < end; ++i)
    {
        GenericMenuConfig::MenuButton button;
        button.label = labels[i];
        button.onClick = [this, chosen, i]
        {
            if (IsVisible())
                chosen(i);
        };
        menu.buttons.push_back(std::move(button));
    }
    if (count > ChoicesPerPage)
    {
        GenericMenuConfig::MenuButton more;
        more.label = StringUtils::NarrowToWide(Tx("More...", "Xem thêm..."));
        more.onClick = [this, title, labels = std::move(labels), chosen, next = end < count ? end : 0]
        {
            if (IsVisible())
                Choose(title, labels, chosen, next);
        };
        menu.buttons.push_back(std::move(more));
    }
    GenericMenuConfig::MenuButton close;
    close.label = I18N::Game::Close388;
    close.compact = true;
    close.dismiss = true;
    menu.buttons.push_back(std::move(close));
    g_pGenericMenuDialog->Show(std::move(menu));
}

void CPentagramWindow::ShowCard(Card::Kind kind, int slot, int index)
{
    const auto card = SeasonNine::MakePentagramCard(State(), kind, slot, index, hnmo::IsVietnamese());
    if (!card)
    {
        ShowResult("TermsChanged");
        return;
    }

    GenericDialogConfig dialog;
    dialog.tag = DialogTag;
    dialog.title = StringUtils::NarrowToWide(card->title);
    dialog.severity = GenericDialogConfig::Severity::Warning;
    dialog.tallPanel = true;
    for (const auto& line : card->lines)
        dialog.lines.push_back({StringUtils::NarrowToWide(line)});
    const bool blocked = !card->blocked.empty();
    dialog.lines.push_back({StringUtils::NarrowToWide(blocked ? card->blocked : card->warning), true});
    if (!blocked)
    {
        dialog.primaryLabel = StringUtils::NarrowToWide(Tx("OK", "Đồng ý"));
        dialog.cancelLabel = StringUtils::NarrowToWide(Tx("Cancel", "Hủy"));
        dialog.showCancel = true;
        dialog.isValid = [this] { return IsVisible(); };
        dialog.onPrimary = [shown = *card]
        {
            if (SeasonNine::IsStillOffered(State(), shown))
                Send(static_cast<int>(shown.kind), shown.slot, shown.index, shown.terms);
            else
                ShowResult("TermsChanged");
        };
    }
    g_pGenericConfirmDialog->Show(std::move(dialog));
}
} // namespace mu::ui::window
