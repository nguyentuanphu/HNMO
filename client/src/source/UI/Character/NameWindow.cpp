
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
#include "UI/HUD/PingDisplay.h"
#include "UI/HUD/HudStatus.h"
#include "Network/Server/WSclient.h"
#include <algorithm>
#include <chrono>
#include "World/GameMaps/GMBattleCastle.h"
#include "World/GameMaps/GMHellas.h"
#include "World/GameMaps/GM_Kanturu_3rd.h"
#include "Render/Text/CUIRenderText.h"
#include "GameLogic/DevQa/DevQaBotStudio.h"
#include "Data/GameConfig/GameConfig.h"
#include "UI/Core/WindowSystem.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "Render/Look/CustomVisualsClient.h"
#include "Guild/GuildTypes.h"
#include "Render/Look/CustomRanksState.h"
#include "UI/Hnmo/HnmoInspectWindow.h"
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
    if (SelectedNpc == -1 && SelectedCharacter != -1 && SelectedCharacter < MAX_CHARACTERS_CLIENT
        && UI::QoL::GlobalEquipmentInspectWindow().ShouldShowContextMenuAction())
    {
        const CHARACTER* c = &CharactersClient[SelectedCharacter];
        if (c->Object.Live && c->Object.Kind == KIND_PLAYER && c != Hero)
        {
            if (mu::ui::window::IsRelease(VK_LBUTTON) && MouseX >= 260 && MouseX < 380 && MouseY >= 1 && MouseY < 19)
            {
                const bool isVi = GameConfig::GetInstance().IsVietnamese();
                const std::string targetName = Core::Text::ToUtf8(c->ID);
                const std::int64_t nowMs = std::chrono::duration_cast<std::chrono::milliseconds>(
                    std::chrono::steady_clock::now().time_since_epoch()).count();
                const int dx = static_cast<int>(c->PositionX) - static_cast<int>(Hero->PositionX);
                const int dy = static_cast<int>(c->PositionY) - static_cast<int>(Hero->PositionY);
                const int tileDist = static_cast<int>(std::sqrt(static_cast<double>(dx * dx + dy * dy)));
                const auto& s9State = GameLogic::SeasonNine::SeasonNineClientState::Instance();
                std::string_view realm = "s6.3";
                switch (GameLogic::SeasonNine::RealmSessionCache::Instance().ActiveRealm())
                {
                case GameLogic::SeasonNine::RealmKey::Classic: realm = "classic"; break;
                case GameLogic::SeasonNine::RealmKey::SeasonNine: realm = "s9"; break;
                case GameLogic::SeasonNine::RealmKey::Arena: realm = "arena"; break;
                case GameLogic::SeasonNine::RealmKey::SeasonSix:
                default: realm = s9State.IsClassicRealm() ? "classic" : (s9State.IsSeasonNineRealm() ? "s9" : "s6.3"); break;
                }
                UI::QoL::TargetProximityContext prox{realm, realm, gMapManager.WorldActive, gMapManager.WorldActive, tileDist, true};
                UI::QoL::GlobalEquipmentInspectWindow().RequestInspect(targetName, realm, realm, isVi ? "vi" : "en", prox, nowMs);
                PlayBuffer(SOUND_CLICK01);
                return false;
            }
        }
    }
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

    if (UI::QoL::GlobalEquipmentInspectWindow().IsOpen() && mu::ui::window::IsPress('P') == true)
    {
        auto& inspectWin = UI::QoL::GlobalEquipmentInspectWindow();
        const auto& s9State = GameLogic::SeasonNine::SeasonNineClientState::Instance();
        std::string_view realm = "s6.3";
        switch (GameLogic::SeasonNine::RealmSessionCache::Instance().ActiveRealm())
        {
        case GameLogic::SeasonNine::RealmKey::Classic:
            realm = "classic";
            break;
        case GameLogic::SeasonNine::RealmKey::SeasonNine:
            realm = "s9";
            break;
        case GameLogic::SeasonNine::RealmKey::Arena:
            realm = "arena";
            break;
        case GameLogic::SeasonNine::RealmKey::SeasonSix:
        default:
            realm = s9State.IsClassicRealm()
                ? "classic"
                : (s9State.IsSeasonNineRealm() ? "s9" : "s6.3");
            break;
        }
        const std::string heroName = (Hero != nullptr) ? Core::Text::ToUtf8(Hero->ID) : std::string{};
        inspectWin.RequestSetPrivacy(realm, heroName, !inspectWin.HideMyEquipment(), false);
        PlayBuffer(SOUND_CLICK01);
        return false;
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
    mu::ui::hnmo::CHnmoInspectWindow::Instance().Sync();
    Render::Look::GlobalCustomVisualsClient().ApplyPendingFetchResult();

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
    RenderCustomTitlesAndRanks();
    matchEvent::RenderMatchTimes();
    UI::Chat::RenderBooleans();
    RenderMonsterHealthBars();
    DrawPersonalShopTitleImp();
    const std::string_view activeLocale = GameConfig::GetInstance().IsVietnamese() ? "vi" : "en";
    if (GameConfig::GetInstance().GetShowPing())
    {
        auto& pingTracker = UI::Hud::GlobalPingDisplayTracker();
        if (SocketClient != nullptr)
        {
            const auto nowMs = std::chrono::duration_cast<std::chrono::milliseconds>(
                std::chrono::steady_clock::now().time_since_epoch()).count();
            pingTracker.CheckEchoTimeout(nowMs);
            if (pingTracker.ShouldSendEcho(nowMs))
            {
                std::uint8_t echoPkt[UI::Hud::kPingEchoPacketSize]{};
                if (UI::Hud::PingDisplayTracker::BuildPingEchoPacket(nowMs, echoPkt))
                {
                    SocketClient->Send(echoPkt, static_cast<int32_t>(sizeof(echoPkt)));
                }
            }
        }
        else
        {
            pingTracker.Reset();
        }
        const auto pingSnap = pingTracker.GetSnapshot();
        const std::string pingText = GameConfig::GetInstance().IsVietnamese() ? pingSnap.textVi : pingSnap.textEn;
        if (pingSnap.connected && pingSnap.medianRttMs.has_value())
        {
            if (pingSnap.tier == UI::Hud::NetworkQualityTier::Good)
                g_pRenderText->SetTextColor(120, 255, 160, 255);
            else if (pingSnap.tier == UI::Hud::NetworkQualityTier::Fair)
                g_pRenderText->SetTextColor(255, 220, 120, 255);
            else
                g_pRenderText->SetTextColor(255, 120, 120, 255);
        }
        else
        {
            g_pRenderText->SetTextColor(210, 220, 235, 255);
        }
        g_pRenderText->SetBgColor(12, 18, 28, 190);
        const std::wstring wPing = Core::Text::FromUtf8(pingText);
        g_pRenderText->RenderText(634, 4, wPing.c_str(), 0, 0, RT3_WRITE_RIGHT_TO_LEFT);
    }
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
        else if (c->Object.Kind == KIND_PLAYER && c != Hero
                 && UI::QoL::GlobalEquipmentInspectWindow().ShouldShowContextMenuAction())
        {
            const bool isVi = GameConfig::GetInstance().IsVietnamese();
            const wchar_t* label = isVi ? L"Xem trang bị" : L"Inspect";
            g_pRenderText->SetFont(g_hFontBold);
            g_pRenderText->SetTextColor(255, 224, 150, 255);
            g_pRenderText->SetBgColor(18, 28, 42, 220);
            g_pRenderText->RenderText(320, 2, label, 0, 0, RT3_WRITE_CENTER);
            g_pRenderText->SetFont(g_hFont);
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

void mu::ui::window::CNameWindow::RenderCustomTitlesAndRanks()
{
#ifndef GUILD_WAR_EVENT
    if (gMapManager.InChaosCastle() == true)
    {
        return;
    }
#endif//GUILD_WAR_EVENT

    const auto& ranks = Render::Look::GlobalCustomRanksState();
    if (!ranks.IsEnabled() || !ranks.ShowByNameplate())
    {
        return;
    }

    const auto& visuals = Render::Look::GlobalCustomVisualsClient();
    const std::string_view activeLocale = GameConfig::GetInstance().IsVietnamese() ? "vi" : "en";

    for (int i = 0; i < MAX_CHARACTERS_CLIENT; i++)
    {
        const CHARACTER* c = &CharactersClient[i];
        const OBJECT* o = &c->Object;

        if (!o->Live || !o->Visible || o->Alpha <= 0.f || c->Dead > 0 || o->Kind != KIND_PLAYER)
            continue;

        const std::string playerName = Core::Text::ToUtf8(c->ID);
        const bool guildCrestGlowEligible = (c->GuildStatus != G_NONE);
        const bool inSafezone = false;
        const auto badge = ranks.ResolvePlayerBadge(
            playerName,
            activeLocale,
            visuals,
            guildCrestGlowEligible,
            false,
            inSafezone);
        if (!badge.visible)
            continue;

        int ScreenX = 0;
        int ScreenY = 0;
        int lineHeight = 14;
        if (!UI::Chat::TryGetBooleanTopAnchor(c, &ScreenX, &ScreenY, &lineHeight))
        {
            vec3_t Position;
            // Match RenderBooleans() head anchor (+60.f) when no nameplate/balloon box is active.
            Vector(o->Position[0], o->Position[1], o->Position[2] + o->BoundingBoxMax[2] + 60.f, Position);

            vec3_t transformPos;
            VectorTransform(Position, g_Camera.Matrix, transformPos);
            if (transformPos[2] >= 0)
                continue;

            CameraProjection::WorldToScreen(g_Camera, Position, &ScreenX, &ScreenY);
        }

        if (lineHeight <= 0)
        {
            lineHeight = 14;
        }

        if (ScreenX < -100 || ScreenY < -100
            || ScreenX > (REFERENCE_WIDTH + 100)
            || ScreenY > (REFERENCE_HEIGHT + 100))
            continue;

        g_pRenderText->SetTextColor(badge.color.r, badge.color.g, badge.color.b, 255);
        g_pRenderText->SetBgColor(10, 14, 22, 175);

        const int bottomY = ScreenY - 2;
        if (!badge.titleText.empty() && !badge.badgeText.empty())
        {
            const std::wstring wTitle = Core::Text::FromUtf8(badge.titleText);
            const std::wstring wBadge = Core::Text::FromUtf8(badge.badgeText);
            const int badgeY = std::max(0, bottomY - lineHeight);
            const int titleY = std::max(0, badgeY - lineHeight);
            g_pRenderText->RenderText(ScreenX, titleY, wTitle.c_str(), 0, 0, RT3_WRITE_CENTER);
            g_pRenderText->RenderText(ScreenX, badgeY, wBadge.c_str(), 0, 0, RT3_WRITE_CENTER);
        }
        else if (!badge.titleText.empty())
        {
            const std::wstring wTitle = Core::Text::FromUtf8(badge.titleText);
            g_pRenderText->RenderText(ScreenX, std::max(0, bottomY - lineHeight), wTitle.c_str(), 0, 0, RT3_WRITE_CENTER);
        }
        else if (!badge.badgeText.empty())
        {
            const std::wstring wBadge = Core::Text::FromUtf8(badge.badgeText);
            g_pRenderText->RenderText(ScreenX, std::max(0, bottomY - lineHeight), wBadge.c_str(), 0, 0, RT3_WRITE_CENTER);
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
