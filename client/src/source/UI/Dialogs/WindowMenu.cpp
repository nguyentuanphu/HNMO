
#include "stdafx.h"
#include "UI/Dialogs/WindowMenu.h"
#include "GameLogic/SeasonNine/S9ServerFeatures.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "UI/Core/WindowSystem.h"
#include "UI/Core/WindowCommon.h" // ShowSystemMenuDialog
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/Hnmo/HnmoWindowList.h"
#include "Audio/DSPlaySound.h"
#include "I18N/All.h"

#include "Core/Utilities/StringUtils.h"
#include "Render/RmlUi/RmlUiRuntime.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlNativeTextSize.h"
#include "UI/RmlBridge/RmlSyncField.h"
#include "UI/RmlBridge/RmlTheme.h"

#include <RmlUi/Core/ElementDocument.h>

using namespace SEASON3B;
using namespace mu::ui::window;

namespace
{
// The row labels, top to bottom (CWindowMenu::MenuEntry order).
const wchar_t* const* const kMenuLabels[] = {
    &I18N::Game::SystemEsc, &I18N::Game::HelpF1, &I18N::Game::GuildG,
    &I18N::Game::MoveM,     &I18N::Game::MapTab, &I18N::Game::GensInfoB,
};
static_assert(std::size(kMenuLabels) == CWindowMenu::MENU_MAX_INDEX, "one label per menu row");

std::vector<WindowMenuRowEntry> StandardMenuRows()
{
    const bool gensEnabled = GameLogic::SeasonNine::ClientState().GensEnabled();
    std::vector<WindowMenuRowEntry> rows;
    rows.reserve(CWindowMenu::MENU_MAX_INDEX);
    for (int i = 0; i < CWindowMenu::MENU_MAX_INDEX; ++i)
    {
        if (i == CWindowMenu::MENU_GENS && !gensEnabled)
            continue;
        rows.push_back({StringUtils::WideToNarrow(*kMenuLabels[i]), i});
    }
    return rows;
}

// The Season 9 rows of this Realm, with their labels and entries.
std::vector<WindowMenuRowEntry> SeasonNineRows()
{
    using GameLogic::SeasonNine::Features::MenuWindow;
    std::vector<WindowMenuRowEntry> rows;
    for (const auto window : GameLogic::SeasonNine::Features::SeasonNineMenuRows(
             GameLogic::SeasonNine::ClientState().IsSeasonNineRealm()))
    {
        switch (window)
        {
        case MenuWindow::GremoryCase:
            rows.push_back({StringUtils::WideToNarrow(I18N::Game::S9MenuGremory), CWindowMenu::MENU_S9_GREMORY_CASE});
            break;
        case MenuWindow::Matching:
            rows.push_back({StringUtils::WideToNarrow(I18N::Game::S9MenuMatching), CWindowMenu::MENU_S9_MATCHING});
            break;
        case MenuWindow::StoreSearch:
            rows.push_back({StringUtils::WideToNarrow(I18N::Game::S9MenuStoreSearch), CWindowMenu::MENU_S9_STORE_SEARCH});
            break;
        case MenuWindow::EventInventory:
            rows.push_back(
                {StringUtils::WideToNarrow(I18N::Game::S9MenuEventInventory), CWindowMenu::MENU_S9_EVENT_INVENTORY});
            break;
        }
    }
    return rows;
}

// The HNMO windows this Realm offers; the entry is the window's place in the list.
std::vector<WindowMenuRowEntry> HnmoRows()
{
    std::vector<WindowMenuRowEntry> rows;
    const auto windows = mu::ui::hnmo::HnmoWindows();
    for (std::size_t i = 0; i < windows.size(); ++i)
    {
        if (mu::ui::hnmo::OffersNow(windows[i]))
            rows.push_back({mu::ui::hnmo::Tx(windows[i].en, windows[i].vi),
                            CWindowMenu::MENU_HNMO_FIRST + static_cast<int>(i)});
    }
    return rows;
}

// A Season 9 row opens (or closes) its window and closes the menu.
void ToggleFromMenu(DWORD window)
{
    g_pNewUISystem->Hide(mu::ui::window::INTERFACE_WINDOW_MENU);
    g_pNewUISystem->Toggle(window);
}

template <typename Model>
void SyncFloat(RmlModelBinder<Model>& binder, float Model::* field, const char* name, float value)
{
    Model& model = binder.GetModel();
    if (model.*field == value)
        return;
    model.*field = value;
    binder.MarkDirty(name);
}
} // namespace

mu::ui::window::CWindowMenu::CWindowMenu()
{
    m_pNewUIMng = NULL;
}

mu::ui::window::CWindowMenu::~CWindowMenu()
{
    Release();
}

bool mu::ui::window::CWindowMenu::Create(CManager* pNewUIMng)
{
    if (NULL == pNewUIMng)
        return false;

    m_pNewUIMng = pNewUIMng;
    m_pNewUIMng->AddUIObj(mu::ui::window::INTERFACE_WINDOW_MENU, this);

    BuildRmlUi();

    Show(false);

    return true;
}

void mu::ui::window::CWindowMenu::Release()
{

    if (m_pNewUIMng)
    {
        m_pNewUIMng->RemoveUIObj(this);
        m_pNewUIMng = NULL;
    }

    m_RmlView.Release();
}

bool mu::ui::window::CWindowMenu::UpdateMouseEvent()
{
    // Row hover and clicks are RmlUi's. Modal: consumes every mouse event while visible so
    // nothing behind it can fire.
    return false;
}

bool mu::ui::window::CWindowMenu::UpdateKeyEvent()
{
    if (g_pNewUISystem->IsVisible(mu::ui::window::INTERFACE_WINDOW_MENU) == true)
    {
        if (mu::ui::window::IsPress(VK_ESCAPE) == true)
        {
            g_pNewUISystem->Hide(mu::ui::window::INTERFACE_WINDOW_MENU);
            PlayBuffer(SOUND_CLICK01);

            return false;
        }
    }

    return true;
}

bool mu::ui::window::CWindowMenu::Update()
{
    SyncRmlModel();

    if (m_PendingEntry >= 0)
    {
        const int entry = m_PendingEntry;
        m_PendingEntry = -1;
        if (IsVisible())
            RunMenuEntry(entry);
    }

    return true;
}

bool mu::ui::window::CWindowMenu::Render()
{
    // Nothing native left: frame, rows, hover and arrows are RmlUi. Kept because CObject
    // requires the override.
    return true;
}

void mu::ui::window::CWindowMenu::RunMenuEntry(int entry)
{
    switch (entry)
    {
    case MENU_SYSTEM:
        g_pNewUISystem->Hide(mu::ui::window::INTERFACE_WINDOW_MENU);
        mu::ui::window::ShowSystemMenuDialog();
        break;
    case MENU_HELP:
        if (g_pNewUISystem->IsVisible(mu::ui::window::INTERFACE_HELP))
            g_pHelp->AutoUpdateIndex();
        else
            g_pNewUISystem->Show(mu::ui::window::INTERFACE_HELP);
        break;
    case MENU_GUILD:
        g_pNewUISystem->Show(mu::ui::window::INTERFACE_GUILDINFO);
        g_pNewUISystem->Hide(mu::ui::window::INTERFACE_WINDOW_MENU);
        break;
    case MENU_MOVE:
        g_pNewUISystem->Toggle(mu::ui::window::INTERFACE_MOVEMAP);
        break;
    case MENU_MINIMAP:
        g_pNewUISystem->Hide(mu::ui::window::INTERFACE_WINDOW_MENU);
        if (g_pNewUIMiniMap->m_bSuccess == false)
            g_pNewUISystem->Hide(mu::ui::window::INTERFACE_MINI_MAP);
        else
            g_pNewUISystem->Toggle(mu::ui::window::INTERFACE_MINI_MAP);
        break;
    case MENU_GENS:
        if (!GameLogic::SeasonNine::ClientState().GensEnabled())
            break;
        if (g_pNewUIGensRanking->SetGensInfo())
        {
            g_pNewUISystem->Show(mu::ui::window::INTERFACE_GENSRANKING);
            g_pNewUISystem->Hide(mu::ui::window::INTERFACE_WINDOW_MENU);
        }
        break;
    case MENU_S9_GREMORY_CASE:
        ToggleFromMenu(mu::ui::window::INTERFACE_GREMORY_CASE);
        break;
    case MENU_S9_MATCHING:
        ToggleFromMenu(mu::ui::window::INTERFACE_MATCHING);
        break;
    case MENU_S9_STORE_SEARCH:
        ToggleFromMenu(mu::ui::window::INTERFACE_STORE_SEARCH);
        break;
    case MENU_S9_EVENT_INVENTORY:
        ToggleFromMenu(mu::ui::window::INTERFACE_EVENT_INVENTORY);
        break;
    default:
        if (const auto windows = mu::ui::hnmo::HnmoWindows();
            entry >= MENU_HNMO_FIRST && entry < MENU_HNMO_FIRST + static_cast<int>(windows.size()))
        {
            const auto& window = windows[entry - MENU_HNMO_FIRST];
            if (!mu::ui::hnmo::OffersNow(window))
                break;
            g_pNewUISystem->Hide(mu::ui::window::INTERFACE_WINDOW_MENU);
            mu::ui::hnmo::ToggleHnmoWindow(window);
        }
        break;
    }
}

void mu::ui::window::CWindowMenu::BindRmlModel(Rml::DataModelConstructor& c, WindowMenuRmlModel& model)
{
    c.Bind("text_px", &model.textPx);
    c.Bind("compact", &model.compact);

    auto row = c.RegisterStruct<WindowMenuRowEntry>();
    row.RegisterMember("label", &WindowMenuRowEntry::label);
    row.RegisterMember("index", &WindowMenuRowEntry::index);
    c.RegisterArray<std::vector<WindowMenuRowEntry>>();
    c.Bind("rows", &model.rows);
    c.Bind("s9_rows", &model.s9Rows);
    c.Bind("hnmo_left", &model.hnmoLeft);
    c.Bind("hnmo_right", &model.hnmoRight);

    c.BindEventCallback("windowmenu_select",
                        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& arguments)
                        {
                            if (arguments.size() == 1)
                                m_PendingEntry = arguments[0].Get<int>(-1);
                        });

    model.rows = StandardMenuRows();
    model.compact = model.rows.size() < CWindowMenu::MENU_MAX_INDEX;
}

void mu::ui::window::CWindowMenu::BuildRmlUi()
{
    m_RmlView.Ensure();
}

void mu::ui::window::CWindowMenu::SyncRmlModel()
{
    BuildRmlUi();
    if (!m_RmlView.Document())
        return;

    // The original drew the menu over the HUD and over every window below its layer depth.
    UI::RmlBridge::SyncDocumentVisibilityInFront(m_RmlView.Document(), IsVisible());
    if (!IsVisible())
        return;

    // The Realm (and so Gens/Season 9 rows) is known only after the character enters the world.
    const auto rows = StandardMenuRows();
    SyncField(m_RmlView.Binder(), &WindowMenuRmlModel::rows, "rows", rows);
    SyncField(m_RmlView.Binder(), &WindowMenuRmlModel::compact, "compact",
              rows.size() < CWindowMenu::MENU_MAX_INDEX);
    SyncField(m_RmlView.Binder(), &WindowMenuRmlModel::s9Rows, "s9_rows", SeasonNineRows());
    // The two boxes end at the same line, so the left one takes the odd row.
    auto left = HnmoRows();
    const auto half = left.begin() + static_cast<std::ptrdiff_t>((left.size() + 1) / 2);
    std::vector<WindowMenuRowEntry> right(half, left.end());
    left.erase(half, left.end());
    SyncField(m_RmlView.Binder(), &WindowMenuRmlModel::hnmoLeft, "hnmo_left", std::move(left));
    SyncField(m_RmlView.Binder(), &WindowMenuRmlModel::hnmoRight, "hnmo_right", std::move(right));
    SyncTransform();
}

void mu::ui::window::CWindowMenu::SyncTransform()
{
    UI::RmlBridge::SyncNativeTextSize(m_RmlView.Binder());
}

float mu::ui::window::CWindowMenu::GetLayerDepth()
{
    return 10.4f;
}

float mu::ui::window::CWindowMenu::GetKeyEventOrder()
{
    return 10.f;
}

void mu::ui::window::CWindowMenu::OpenningProcess()
{
    m_PendingEntry = -1;
}

void mu::ui::window::CWindowMenu::ClosingProcess() {}
