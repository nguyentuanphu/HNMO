
#include "stdafx.h"
#include "I18N/All.h"

#include "UI/Events/BloodCastleEnter.h"
#include "UI/Core/WindowSystem.h"
#include "UI/Core/WindowGeometry.h"

#include "GameLogic/Events/EventLevelBands.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "Character/CharacterManager.h"
#include "Audio/DSPlaySound.h"
#include "UI/RmlBridge/RmlTheme.h"

#include <string>
#include <vector>

using namespace SEASON3B;
using namespace mu::ui::window;

CEnterBloodCastle::CEnterBloodCastle() : m_View("blood_castle_enter", "Data/Interface/RmlUi/blood_castle_enter.rml")
{
    m_pNewUIMng = NULL;

    m_iNumActiveBtn = 1;

}

CEnterBloodCastle::~CEnterBloodCastle()
{
    Release();
}

//---------------------------------------------------------------------------------------------
// Create
bool CEnterBloodCastle::Create(CManager* pNewUIMng)
{
    if (NULL == pNewUIMng)
        return false;

    m_pNewUIMng = pNewUIMng;
    m_pNewUIMng->AddUIObj(mu::ui::window::INTERFACE_BLOODCASTLE, this);

    m_View.Build();

    Show(false);

    return true;
}

//---------------------------------------------------------------------------------------------
// Release
void CEnterBloodCastle::Release()
{
    m_View.Release();

    if (m_pNewUIMng)
    {
        m_pNewUIMng->RemoveUIObj(this);
        m_pNewUIMng = NULL;
    }
}

//---------------------------------------------------------------------------------------------
// SetPos
//---------------------------------------------------------------------------------------------
// UpdateMouseEvent
bool CEnterBloodCastle::UpdateMouseEvent()
{
    return !m_View.IsPointerOver();
}

//---------------------------------------------------------------------------------------------
// UpdateKeyEvent
bool CEnterBloodCastle::UpdateKeyEvent()
{
    if (g_pNewUISystem->IsVisible(mu::ui::window::INTERFACE_BLOODCASTLE) == true)
    {
        if (mu::ui::window::IsPress(VK_ESCAPE) == true)
        {
            g_pNewUISystem->Hide(mu::ui::window::INTERFACE_BLOODCASTLE);
            PlayBuffer(SOUND_CLICK01);
            return false;
        }
    }

    return true;
}

bool CEnterBloodCastle::Update()
{
    m_View.Sync(IsVisible());

    // Clicks RmlUi reported: the exit button hides the window, the enabled level button asks the
    // server to enter that level band (the original's BtnProcess()).
    const bool exitPressed = m_View.TakeExitPressed();
    const int pressed = m_View.TakePressedButton();
    if (!IsVisible())
        return true;
    if (exitPressed)
    {
        g_pNewUISystem->Hide(mu::ui::window::INTERFACE_BLOODCASTLE);
        return true;
    }
    if (pressed >= 0 && pressed == m_iNumActiveBtn)
    {
        SocketClient->ToGameServer()->SendBloodCastleEnterRequest(m_iNumActiveBtn + 1, 0xFF);
        g_pNewUISystem->Hide(mu::ui::window::INTERFACE_BLOODCASTLE);
    }

    return true;
}

bool CEnterBloodCastle::Render()
{
    // Nothing native left: the frame, the texts and the buttons are RmlUi. Kept because CObject
    // requires the override.
    return true;
}

float CEnterBloodCastle::GetLayerDepth()
{
    return 4.1f;
}

void CEnterBloodCastle::OpenningProcess()
{
    SocketClient->ToGameServer()->SendCloseNpcRequest();

    const int baseClass = gCharacterManager.GetBaseClass(Hero->Class);
    const bool startsHigher = baseClass == CLASS_DARK || baseClass == CLASS_DARK_LORD || baseClass == CLASS_RAGEFIGHTER;
    const bool classic = GameLogic::SeasonNine::ClientState().IsClassicRealm();
    const auto bands = GameLogic::Events::LevelBands(GameLogic::Events::BandedEvent::BloodCastle, startsHigher, classic);

    // Every button locked (grey, never hovered) but the hero's band.
    std::vector<EventEntryView::Button> buttons;
    wchar_t sztext[255] = { 0, };
    for (std::size_t i = 0; i < bands.size(); i++)
    {
        mu_swprintf(sztext, I18N::Game::CastleDLevelDD, static_cast<int>(i) + 1, bands[i].lowest, bands[i].highest);
        buttons.push_back({sztext, false});
    }

    // Classic has no master levels.
    if (!classic)
    {
        mu_swprintf(sztext, I18N::Game::CastleNoDMasterLevel, 8);
        buttons.push_back({sztext, false});
    }

    m_iNumActiveBtn = !classic && gCharacterManager.IsMasterLevel(CharacterAttribute->Class)
        ? static_cast<int>(bands.size())
        : GameLogic::Events::BandOfLevel(bands, CharacterAttribute->Level);
    buttons[m_iNumActiveBtn].enabled = true;

    SetViewContent(buttons);
}

void CEnterBloodCastle::ClosingProcess()
{
    SocketClient->ToGameServer()->SendCloseNpcRequest();
}

void CEnterBloodCastle::SetViewContent(const std::vector<EventEntryView::Button>& buttons)
{
    const std::vector<std::wstring> lines = {I18N::Game::YourWillToHelpTheArchangel};
    m_View.SetContent(I18N::Game::MessengerOfArchangel, lines, buttons);
}
