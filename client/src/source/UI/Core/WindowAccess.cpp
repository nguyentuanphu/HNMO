#include "stdafx.h"

#include "UI/Core/WindowAccess.h"

#include "UI/Core/UIManager.h"
#include "UI/Core/WindowSystem.h"

#include <RmlUi/Core/ElementDocument.h>

namespace UI::Windows
{
bool HandleSeasonNineFeaturePacket(const unsigned char* data, int size)
{
    auto* system = g_pNewUISystem;
    return system != nullptr && system->HandleSeasonNineFeaturePacket(data, size);
}

void Show(WindowId id)
{
    g_pNewUISystem->Show(id);
}

void Hide(WindowId id)
{
    g_pNewUISystem->Hide(id);
}

bool IsVisible(WindowId id)
{
    return g_pNewUISystem->IsVisible(id);
}

void HideAll()
{
    g_pNewUISystem->HideAll();
}

void HideAllForLogout()
{
    if (g_pNewUISystem)
        g_pNewUISystem->HideAllForLogout();
}

Rml::Element* FindElement(WindowId id, const char* selector)
{
    if (!g_pNewUISystem->IsVisible(id))
        return nullptr;
    mu::ui::window::CObject* window = g_pNewUIMng->FindUIObj(id);
    Rml::ElementDocument* document = window != nullptr ? window->GetPlacedDocument() : nullptr;
    if (document == nullptr)
        return nullptr;
    Rml::ElementList matches;
    document->QuerySelectorAll(matches, selector);
    for (Rml::Element* match : matches)
    {
        // Skip hidden `data-for` template elements so callers get the first visible item.
        if (match != nullptr && match->IsVisible(true))
            return match;
    }
    return matches.empty() ? nullptr : matches.front();
}

void ResetLegacyPanels()
{
    if (g_pUIManager)
        g_pUIManager->Init();
}

void OpenServerDivision()
{
    g_pUIManager->Open(::MUTEX_SERVERDIVISION);
}
}
