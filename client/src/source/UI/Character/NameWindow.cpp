
#include "stdafx.h"
#include "UI/Scaling/UITransform.h"
#include "UI/Chat/Chat.h"
#include "UI/Character/NameWindow.h"
#include "Render/Models/ZzzBMD.h"
#include "Engine/Object/ZzzObject.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Engine/Object/ZzzInterface.h"
#include "Engine/Object/ZzzInventory.h"
#include "GameLogic/Events/CSChaosCastle.h"
#include "GameLogic/Items/PersonalShopTitleImp.h"
#include "GameLogic/Events/MatchEvent.h"
#include "World/MapInfra/MapManager.h"
#include "Camera/CameraProjection.h"
#include "Camera/CameraState.h"
#include "UI/Combat/MonsterHealthBar.h"
#include "UI/HUD/HudStatus.h"
#include "World/GameMaps/GMBattleCastle.h"
#include "World/GameMaps/GMHellas.h"
#include "World/GameMaps/GM_Kanturu_3rd.h"
#include "Render/Text/CUIRenderText.h"
#include "GameLogic/DevQa/DevQaBotStudio.h"
#include "Data/GameConfig/GameConfig.h"
#include "UI/Core/WindowSystem.h"
#include "UI/QoL/EquipmentInspectWindow.h"
#include "UI/QoL/EventsTimetableWindow.h"
#include "Core/Text/Utf8.h"
#include "Core/Platform/GameWindow.h"
#include "Audio/DSPlaySound.h"
#include <SDL3/SDL_video.h>
#include <ctime>

// DevEditor forward declarations (must be at global scope)
#ifdef _EDITOR
extern "C" bool DevEditor_ShouldRenderItemLabels();
#endif

using namespace SEASON3B;
using namespace mu::ui::window;

namespace
{

// Draws a segmented monster HP bar centered on centerX/topY; steps sets segment count, scale compresses width.
void DrawHealthBar(int centerX, int topY, float health, int steps, float scale)
{
    const float borderHeight = 2.f;                  // vertical inset (unscaled)
    const float borderWidth = 2.f * scale;           // horizontal inset
    const float stepSeparatorWidth = 1.f * scale;    // gap between segments
    const float segmentSpan = 80.f * scale;          // total span of the segment track
    const float widthPerStep = segmentSpan / steps;  // derived: fewer steps -> wider segments
    const float stepsWidth = segmentSpan - 2.f * stepSeparatorWidth;
    const float totalWidth = stepsWidth + borderWidth * 2.f;

    const int x = centerX - (int)(totalWidth / 2);
    const int y = topY;

    // Drop shadow.
    EnableAlphaTest();
    RenderColorQuadARGB((float)(x + 1), (float)(y + 1), totalWidth, 5.f, 0x80000000u);

    // Dark backing.
    EnableAlphaBlend();
    RenderColorQuadARGB((float)x, (float)y, totalWidth, 5.f, 0xFF330000u);

    // Inner track.
    RenderColorQuadARGB((float)(x + borderWidth), (float)(y + borderHeight), stepsWidth, 1.f,
        0xFF320A00u);

    // HealthStatus < 0 is the "unknown HP" sentinel; render a full bar for it instead of empty.
    const float clampedHealth = (health < 0.f) ? 1.f : health;
    const int stepHP = (int)(clampedHealth * steps);

    // Filled health segments.
    for (int k = 0; k < stepHP; ++k)
    {
        RenderColorQuadARGB(
            (float)(x + borderWidth + (k * widthPerStep)),
            (float)(y + borderHeight),
            widthPerStep - stepSeparatorWidth,
            2.f,
            0xFFFA0A00u);
    }
    DisableAlphaBlend();
}
}

//////////////////////////////////////////////////////////////////////
// Construction/Destruction
//////////////////////////////////////////////////////////////////////

mu::ui::window::CNameWindow::CNameWindow()
{
    m_pNewUIMng = NULL;

    m_bShowItemName = false;
    m_bShowMonsterHealthBar = false;
}

mu::ui::window::CNameWindow::~CNameWindow()
{
    Release();
}

bool mu::ui::window::CNameWindow::Create(CManager* pNewUIMng)
{
    if (NULL == pNewUIMng)
        return false;

    m_pNewUIMng = pNewUIMng;
    m_pNewUIMng->AddUIObj(mu::ui::window::INTERFACE_NAME_WINDOW, this);

    m_labelLayer.Create();

    Show(true);

    return true;
}

void mu::ui::window::CNameWindow::Release()
{
    m_labelLayer.Release();
    m_statusTexts.Release();
    m_matchStatus.Release();

    if (m_pNewUIMng)
    {
        m_pNewUIMng->RemoveUIObj(this);
        m_pNewUIMng = NULL;
    }
}

bool mu::ui::window::CNameWindow::UpdateMouseEvent()
{
    return true;
}

bool mu::ui::window::CNameWindow::UpdateKeyEvent()
{
    if (mu::ui::window::IsPress(VK_MENU) == true)
    {
        m_bShowItemName = !m_bShowItemName;
    }

    if (mu::ui::window::IsPress(VK_F8) == true)
    {
        m_bShowMonsterHealthBar = !m_bShowMonsterHealthBar;
    }

    return true;
}

bool mu::ui::window::CNameWindow::Update()
{
    RefreshNameTags();
    return true;
}

// The chat shows the selected NPC's or player's name (every player's, for a GM observing) while this keeps its tag.
void mu::ui::window::CNameWindow::RefreshNameTags()
{
    if (g_bGMObservation == true)
    {
        for (int i = 0; i < MAX_CHARACTERS_CLIENT; i++)
        {
            CHARACTER* c = &CharactersClient[i];
            if (c->Object.Live && c->Object.Kind == KIND_PLAYER && IsShopTitleVisible(c) == false)
            {
                UI::Chat::CreateChat(c->ID, L"", c);
            }
        }
    }

#ifndef GUILD_WAR_EVENT
    if (gMapManager.InChaosCastle() == true && (SelectedNpc != -1 || SelectedCharacter != -1))
    {
        return;
    }
#endif // GUILD_WAR_EVENT

    if (SelectedItem != -1 || SelectedNpc != -1 || SelectedCharacter != -1)
    {
        if (SelectedNpc != -1)
        {
            CHARACTER* c = &CharactersClient[SelectedNpc];
            UI::Chat::CreateChat(c->ID, L"", c);
        }
        else if (SelectedCharacter != -1)
        {
            CHARACTER* c = &CharactersClient[SelectedCharacter];
            if (c->Object.Kind != KIND_MONSTER
#ifdef ASG_ADD_GENS_SYSTEM
#ifndef PBG_MOD_STRIFE_GENSMARKRENDER
                && (!::IsStrifeMap(World) || Hero->m_byGensInfluence == c->m_byGensInfluence)
#endif // PBG_MOD_STRIFE_GENSMARKRENDER
#endif // ASG_ADD_GENS_SYSTEM
                && IsShopTitleVisible(c) == false)
            {
                UI::Chat::CreateChat(c->ID, L"", c);
            }
        }
    }
}

void mu::ui::window::CNameWindow::Show(bool bShow)
{
    CObject::Show(bShow);
    if (!bShow)
    {
        m_labelLayer.Hide();
        m_statusTexts.Hide();
        m_matchStatus.Hide();
    }
}

void mu::ui::window::CNameWindow::PrepareFrame()
{
    m_statusTexts.Sync(IsVisible(), g_Camera.TopViewEnable == false);
    m_matchStatus.Sync(IsVisible());

    // Recorded before the windows render, with this frame's camera and selection; the document
    // sits under every window, as the original's depth-1.0 window did.
    if (!m_labelLayer.Create())
        return;

    m_labelLayer.BeginFrame();
    {
        // Everything here stands over the world, in the original's screen stretched over the window.
        const UI::Scaling::ScopedScreenStretch screen(static_cast<int>(WindowWidth), static_cast<int>(WindowHeight));
        Render::Renderer::Overlay2DRecordScope record(&m_labelLayer);
        // The main scene's overlays first, in its order: the original drew the Kalima object
        // labels and then RenderInterface()'s overlays (top view off only) before this window's
        // labels.
        RenderObjectDescription();
        if (g_Camera.TopViewEnable == false)
        {
            RenderPartyHP();
            battleCastle::RenderBuildTimes();
            M39Kanturu3rd::RenderKanturu3rdinterface();
        }
        RenderLabels();
    }
    m_labelLayer.EndFrame();
}

bool mu::ui::window::CNameWindow::RecordsInterfaceOverlays() const
{
    return IsVisible() && m_labelLayer.IsAvailable();
}

bool mu::ui::window::CNameWindow::Render()
{
    if (!m_labelLayer.IsAvailable())
        RenderLabels();
    return true;
}

void mu::ui::window::CNameWindow::RenderLabels()
{
    // Names and bars stand over the characters, in the original's screen stretched over the window.
    const UI::Scaling::ScopedScreenStretch screen(static_cast<int>(WindowWidth), static_cast<int>(WindowHeight));
    EnableAlphaTest();
    RenderName();
    matchEvent::RenderMatchTimes();
    UI::Chat::RenderBooleans();
    RenderMonsterHealthBars();
    DrawPersonalShopTitleImp();
    const std::string_view activeLocale = GameConfig::GetInstance().IsVietnamese() ? "vi" : "en";
    if (GameLogic::DevQa::GlobalDevQaBotDriver().ShouldRenderOverlay())
    {
        const auto vm = GameLogic::DevQa::GlobalDevQaBotDriver().BuildOverlayViewModel(
            activeLocale, static_cast<std::int64_t>(std::time(nullptr)));
        if (vm.visible)
        {
            char line[256]{};
            std::snprintf(line, sizeof(line), "%s | %s | %dx | Bots:%d | %s (%d/%d) | P:%d F:%d P0:%d | %llds",
                          vm.titleLabel.c_str(), vm.statusLabel.c_str(), vm.pacingMultiplier, vm.botCount,
                          vm.currentScenarioId.empty() ? "idle" : vm.currentScenarioId.c_str(),
                          vm.stepIndex, vm.totalSteps, vm.counters.passed, vm.counters.failed, vm.counters.p0,
                          static_cast<long long>(vm.remainingLeaseSeconds));
            g_pRenderText->SetFont(g_hFontBold);
            g_pRenderText->SetTextColor(180, 255, 200, 255);
            g_pRenderText->SetBgColor(16, 24, 32, 210);
            const std::wstring wline = Core::Text::FromUtf8(line);
            g_pRenderText->RenderText(320, 26, wline.c_str(), 0, 0, RT3_WRITE_CENTER);
            g_pRenderText->SetFont(g_hFont);
        }
    }

    {
        const auto& inspectWin = UI::QoL::GlobalEquipmentInspectWindow();
        if (inspectWin.IsOpen())
        {
            const auto vm = inspectWin.BuildViewModel(activeLocale, static_cast<int>(WindowWidth), static_cast<int>(WindowHeight));
            const bool vi = activeLocale == "vi";
            char headerBuf[160]{};
            if (vm.hiddenByTarget)
            {
                std::snprintf(headerBuf, sizeof(headerBuf), "%s — %s", vm.titleText.c_str(), vm.statusMessage.c_str());
            }
            else if (vm.character.has_value())
            {
                std::snprintf(headerBuf, sizeof(headerBuf), "%s: %s (Lv.%d R.%d) [Esc]",
                              vm.titleText.c_str(), vm.character->characterName.c_str(),
                              vm.character->level, vm.character->resetCount);
            }
            if (headerBuf[0] != '\0')
            {
                g_pRenderText->SetFont(g_hFontBold);
                g_pRenderText->SetTextColor(255, 230, 170, 255);
                g_pRenderText->SetBgColor(16, 20, 30, 220);
                const std::wstring wHeader = Core::Text::FromUtf8(headerBuf);
                g_pRenderText->RenderText(320, 44, wHeader.c_str(), 0, 0, RT3_WRITE_CENTER);

                if (!vm.hiddenByTarget && !vm.slots.empty())
                {
                    g_pRenderText->SetFont(g_hFont);
                    g_pRenderText->SetTextColor(235, 235, 235, 255);
                    g_pRenderText->SetBgColor(16, 20, 30, 200);
                    const auto& slotLabels = UI::QoL::EquipmentInspectWindow::CanonicalSlotLabels();
                    int rowY = 58;
                    for (std::size_t idx = 0; idx < slotLabels.size(); ++idx)
                    {
                        const auto& meta = slotLabels[idx];
                        const char* slotName = vi ? meta.labelVi.data() : meta.labelEn.data();
                        char slotBuf[192]{};
                        bool found = false;
                        for (const auto& item : vm.slots)
                        {
                            if (item.slotIndex == meta.slotIndex)
                            {
                                const std::string& itemName = (vi && !item.itemNameVi.empty()) ? item.itemNameVi : item.itemNameEn;
                                if (item.upgradeLevel > 0)
                                    std::snprintf(slotBuf, sizeof(slotBuf), "%s: %s +%d", slotName, itemName.c_str(), item.upgradeLevel);
                                else
                                    std::snprintf(slotBuf, sizeof(slotBuf), "%s: %s", slotName, itemName.c_str());
                                found = true;
                                break;
                            }
                        }
                        if (!found)
                            std::snprintf(slotBuf, sizeof(slotBuf), "%s: %s", slotName, vi ? "Trống" : "Empty");
                        const std::wstring wSlot = Core::Text::FromUtf8(slotBuf);
                        g_pRenderText->RenderText(320, rowY, wSlot.c_str(), 0, 0, RT3_WRITE_CENTER);
                        rowY += 12;
                    }
                }
                g_pRenderText->SetFont(g_hFont);
            }
        }

        auto& eventsWin = UI::QoL::GlobalEventsTimetableWindow();
        if (eventsWin.IsFeatureEnabled())
        {
            const std::int64_t clientNow = static_cast<std::int64_t>(std::time(nullptr));
            const std::int64_t serverNow = eventsWin.GetServerAdjustedNowSeconds(clientNow);
            const bool audioMuted = (g_pOption != nullptr && g_pOption->GetVolumeLevel() <= 0);
#ifdef _WIN32
            const bool minimized = (g_hWnd != nullptr && IsIconic(g_hWnd) != FALSE);
#else
            SDL_Window* const sdlWin = Core::Platform::GameWindow();
            const bool minimized = (sdlWin != nullptr && (SDL_GetWindowFlags(sdlWin) & SDL_WINDOW_MINIMIZED) != 0);
#endif
            eventsWin.PollDueReminders(
                serverNow,
                activeLocale,
                audioMuted,
                minimized,
                [](std::string_view, int) { PlayBuffer(SOUND_CLICK01); },
                [](std::string_view title, std::string_view body) {
                    return UI::QoL::EventsTimetableWindow::TryShowWindowsTrayNotification(
                        g_hWnd, title, body);
                });

            if (eventsWin.IsOpen())
            {
                const auto vm = eventsWin.BuildViewModel(activeLocale, clientNow, static_cast<int>(WindowWidth));
                const bool vi = activeLocale == "vi";
                char evBuf[160]{};
                std::snprintf(evBuf, sizeof(evBuf), "%s | %s: %zu | Rev: %lld [Esc]",
                              vm.titleText.c_str(), vi ? "Sự kiện" : "Events", vm.rows.size(),
                              static_cast<long long>(vm.scheduleRevision));
                g_pRenderText->SetFont(g_hFontBold);
                g_pRenderText->SetTextColor(180, 235, 255, 255);
                g_pRenderText->SetBgColor(16, 20, 30, 220);
                const std::wstring wEv = Core::Text::FromUtf8(evBuf);
                g_pRenderText->RenderText(320, 62, wEv.c_str(), 0, 0, RT3_WRITE_CENTER);

                g_pRenderText->SetFont(g_hFont);
                g_pRenderText->SetTextColor(235, 240, 250, 255);
                g_pRenderText->SetBgColor(16, 20, 30, 200);
                int rowY = 76;
                const std::size_t maxRows = std::min<std::size_t>(vm.rows.size(), 8);
                for (std::size_t i = 0; i < maxRows; ++i)
                {
                    const auto& row = vm.rows[i];
                    char lineBuf[192]{};
                    if (row.status == UI::QoL::EventLiveStatus::OpenNow)
                    {
                        std::snprintf(lineBuf, sizeof(lineBuf), "%s — %s%s",
                                      row.title.c_str(), vi ? "Đang mở" : "Open now",
                                      row.hasReminder ? " [*]" : "");
                    }
                    else
                    {
                        const long long mins = static_cast<long long>(row.countdownSeconds / 60);
                        const long long secs = static_cast<long long>(row.countdownSeconds % 60);
                        std::snprintf(lineBuf, sizeof(lineBuf), "%s — %lld:%02lld%s",
                                      row.title.c_str(), mins, secs, row.hasReminder ? " [*]" : "");
                    }
                    const std::wstring wRow = Core::Text::FromUtf8(lineBuf);
                    g_pRenderText->RenderText(320, rowY, wRow.c_str(), 0, 0, RT3_WRITE_CENTER);
                    rowY += 12;
                }
                g_pRenderText->SetFont(g_hFont);
            }
        }
    }
    DisableAlphaBlend();
}

void mu::ui::window::CNameWindow::RenderName()
{
#ifndef GUILD_WAR_EVENT
    if (gMapManager.InChaosCastle() == true && (SelectedNpc != -1 || SelectedCharacter != -1))
    {
        return;
    }
#endif//GUILD_WAR_EVENT

    // The selected NPC's and player's names are chat tags (RefreshNameTags); a monster's is drawn here.
    if (SelectedNpc == -1 && SelectedCharacter != -1)
    {
        const CHARACTER* c = &CharactersClient[SelectedCharacter];
        if (c->Object.Kind == KIND_MONSTER)
        {
            g_pRenderText->SetTextColor(255, 230, 200, 255);
            g_pRenderText->SetBgColor(100, 0, 0, 255);
            g_pRenderText->RenderText(320, 2, c->ID, 0, 0, RT3_WRITE_CENTER);

            if (UI::Combat::HealthBar::ShouldRenderSelected(c->HealthStatus))
            {
                // Full-width bar centered under the selected monster's name.
                DrawHealthBar(320, 15, c->HealthStatus, 20, 1.f);
            }
        }
    }
    else if (SelectedNpc == -1 && SelectedItem != -1)
    {
#ifdef _EDITOR
        if (DevEditor_ShouldRenderItemLabels())
#endif
            RenderItemName(SelectedItem, &Items[SelectedItem].Object, &Items[SelectedItem].Item, false);
    }

    if (m_bShowItemName || mu::ui::window::IsRepeat(VK_MENU))
    {
#ifdef _EDITOR
        bool renderLabels = DevEditor_ShouldRenderItemLabels();
#else
        bool renderLabels = true;
#endif

        if (renderLabels)
        {
            for (int i = 0; i < MAX_ITEMS; i++)
            {
                const OBJECT* o = &Items[i].Object;
                if (o->Live)
                {
                    if (o->Visible && i != SelectedItem)
                    {
                        RenderItemName(i, o, &Items[i].Item, true);
                    }
                }
            }
        }
    }
}

void mu::ui::window::CNameWindow::RenderMonsterHealthBars()
{
    if (!m_bShowMonsterHealthBar)
        return;

    for (int i = 0; i < MAX_CHARACTERS_CLIENT; i++)
    {
        const CHARACTER* c = &CharactersClient[i];
        const OBJECT* o = &c->Object;

        if (!o->Live || !o->Visible || o->Alpha <= 0.f || c->Dead > 0 || o->Kind != KIND_MONSTER)
            continue;

        vec3_t Position;
        Vector(o->Position[0], o->Position[1], o->Position[2] + o->BoundingBoxMax[2] + 60.f, Position);

        int ScreenX, ScreenY;
        vec3_t transformPos;
        VectorTransform(Position, g_Camera.Matrix, transformPos);
        if (transformPos[2] >= 0)
            continue;

        CameraProjection::WorldToScreen(g_Camera, Position, &ScreenX, &ScreenY);

        if (ScreenX < -100 || ScreenY < -100
            || ScreenX > (REFERENCE_WIDTH + 100)
            || ScreenY > (REFERENCE_HEIGHT + 100))
            continue;

        // Fixed at ~3/7 width with 8 segments so each stays close to the original thickness.
        DrawHealthBar(ScreenX, ScreenY, c->HealthStatus, 8, 3.f / 7.f);
    }
}

float mu::ui::window::CNameWindow::GetLayerDepth()
{
    return 1.0f;
}
