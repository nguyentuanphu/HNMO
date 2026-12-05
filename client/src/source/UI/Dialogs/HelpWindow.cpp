
#include "stdafx.h"
#include "UI/Dialogs/HelpWindow.h"
#include "UI/Core/WindowSystem.h"
#include "UI/Dialogs/HelpPages.h"
#include "Audio/DSPlaySound.h"

#include "Core/Utilities/StringUtils.h"
#include "Render/RmlUi/RmlUiRuntime.h"
#include "Render/Text/CUIRenderTextSDLTtf.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlNativeTextSize.h"
#include "UI/RmlBridge/RmlTheme.h"
#include "UI/RmlBridge/RmlWindowClose.h"
#include "Render/Text/CUIRenderText.h"

#include <RmlUi/Core/ElementDocument.h>

#include <algorithm>

using namespace SEASON3B;
using namespace mu::ui::window;

mu::ui::window::CHelpWindow::CHelpWindow()
{
    m_pNewUIMng = NULL;

    m_iIndex = 0;
}

mu::ui::window::CHelpWindow::~CHelpWindow()
{
    Release();
}

bool mu::ui::window::CHelpWindow::Create(CManager* pNewUIMng)
{
    if (NULL == pNewUIMng)
        return false;

    m_pNewUIMng = pNewUIMng;
    m_pNewUIMng->AddUIObj(mu::ui::window::INTERFACE_HELP, this);

    BuildRmlUi();

    Show(false);

    return true;
}

void mu::ui::window::CHelpWindow::Release()
{

    if (m_pNewUIMng)
    {
        m_pNewUIMng->RemoveUIObj(this);
        m_pNewUIMng = NULL;
    }

    m_RmlView.Release();
}

bool mu::ui::window::CHelpWindow::UpdateMouseEvent()
{
    return true;
}

bool mu::ui::window::CHelpWindow::UpdateKeyEvent()
{
    if (g_pNewUISystem->IsVisible(mu::ui::window::INTERFACE_HELP))
    {
        if (IsPress(VK_F1) == true)
        {
            if (++m_iIndex >= UI::Help::PageCount)
            {
                g_pNewUISystem->Hide(mu::ui::window::INTERFACE_HELP);
                PlayBuffer(SOUND_CLICK01);
            }

            return false;
        }

        if (IsPress(VK_ESCAPE) == true)
        {
            g_pNewUISystem->Hide(mu::ui::window::INTERFACE_HELP);
            PlayBuffer(SOUND_CLICK01);

            return false;
        }
    }

    return true;
}

bool mu::ui::window::CHelpWindow::Update()
{
    SyncRmlModel();
    return true;
}

bool mu::ui::window::CHelpWindow::Render()
{
    // Nothing native left: the page is an RmlUi document. Kept because CObject requires it.
    return true;
}

void mu::ui::window::CHelpWindow::BindRmlModel(Rml::DataModelConstructor& c, HelpWindowRmlModel& model)
{
    c.Bind("text_px", &model.textPx);
    c.Bind("bold_text_px", &model.boldTextPx);
    c.Bind("line_height", &model.lineHeight);
    c.Bind("bold_line_height", &model.boldLineHeight);

    auto line = c.RegisterStruct<HelpLineEntry>();
    line.RegisterMember("text", &HelpLineEntry::text);
    line.RegisterMember("key", &HelpLineEntry::key);
    line.RegisterMember("description", &HelpLineEntry::description);
    line.RegisterMember("heading", &HelpLineEntry::heading);
    line.RegisterMember("half_spacer", &HelpLineEntry::halfSpacer);
    c.RegisterArray<std::vector<HelpLineEntry>>();
    c.Bind("lines", &model.lines);
    c.Bind("page", &model.page);
    c.Bind("title", &model.title);
    c.Bind("key_page_title", &model.keyPageTitle);
    c.Bind("chat_page_title", &model.chatPageTitle);
    c.Bind("key_heading", &model.keyHeading);
    c.Bind("description_heading", &model.descriptionHeading);

    // A theme that shows the pages as tabs (Season 9's) turns to a page with a click on its tab.
    c.BindEventCallback("help_select_page",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& arguments)
        {
            const int page = arguments.size() == 1 ? arguments[0].Get<int>(-1) : -1;
            if (page < 0 || page >= UI::Help::PageCount || page == m_iIndex)
                return;
            m_iIndex = page;
            PlayBuffer(SOUND_CLICK01);
        });
    UI::RmlBridge::BindWindowClose(c, mu::ui::window::INTERFACE_HELP);
}

void mu::ui::window::CHelpWindow::OnRmlReloaded()
{
    m_BuiltPage = -1;
}

void mu::ui::window::CHelpWindow::BuildRmlUi()
{
    m_RmlView.Ensure();
}

void mu::ui::window::CHelpWindow::SyncRmlModel()
{
    BuildRmlUi();
    if (!m_RmlView.Document())
        return;

    // The original drew this page over the location bar and the chat and system logs.
    const bool visible = IsVisible();
    UI::RmlBridge::SyncDocumentVisibilityInFront(m_RmlView.Document(), visible);
    if (!visible)
        return;

    RebuildPageModel();
}

void mu::ui::window::CHelpWindow::RebuildPageModel()
{
    const float textPx = UI::RmlBridge::NativeTextPx(UI::Scaling::FontRole::Normal);
    if (m_BuiltPage == m_iIndex && m_BuiltTextPx == textPx)
        return;

    m_BuiltPage = m_iIndex;
    m_BuiltTextPx = textPx;

    const std::vector<UI::Help::PageLine> page = UI::Help::BuildPage(m_iIndex);

    HelpWindowRmlModel& model = m_RmlView.GetModel();
    model.lines.clear();
    model.lines.reserve(page.size());

    for (const UI::Help::PageLine& pageLine : page)
    {
        HelpLineEntry entry;
        entry.heading = pageLine.heading;
        entry.halfSpacer = pageLine.halfSpacer;
        if (!pageLine.halfSpacer)
        {
            entry.text = StringUtils::WideToNarrow(pageLine.text.c_str());
            const UI::Help::KeyLine split = UI::Help::SplitKeyLine(pageLine.text);
            entry.key = StringUtils::WideToNarrow(split.key.c_str());
            entry.description = StringUtils::WideToNarrow(split.description.c_str());
        }
        model.lines.push_back(std::move(entry));
    }
    model.page = m_iIndex;
    model.title = StringUtils::WideToNarrow(UI::Help::PageTitle(m_iIndex).c_str());
    model.keyPageTitle = StringUtils::WideToNarrow(UI::Help::PageTitle(UI::Help::KeyFunctionPage).c_str());
    model.chatPageTitle = StringUtils::WideToNarrow(UI::Help::PageTitle(UI::Help::ChattingPage).c_str());
    const UI::Help::ColumnHeadings headings = UI::Help::PageColumnHeadings(m_iIndex);
    model.keyHeading = StringUtils::WideToNarrow(headings.key.c_str());
    model.descriptionHeading = StringUtils::WideToNarrow(headings.description.c_str());

    model.textPx = textPx;
    model.boldTextPx = UI::RmlBridge::NativeTextPx(UI::Scaling::FontRole::Bold);
    model.lineHeight = static_cast<float>(CUIRenderTextSDLTtf::LineHeight(UI::Scaling::FontRole::Normal));
    model.boldLineHeight = static_cast<float>(CUIRenderTextSDLTtf::LineHeight(UI::Scaling::FontRole::Bold));

    for (const char* field : {"lines", "text_px", "bold_text_px", "line_height", "bold_line_height", "page", "title",
                              "key_page_title", "chat_page_title", "key_heading", "description_heading"})
        m_RmlView.MarkDirty(field);
}

float mu::ui::window::CHelpWindow::GetLayerDepth()
{
    return 8.3f;
}

float mu::ui::window::CHelpWindow::GetKeyEventOrder()
{
    return 10.f;
}

void mu::ui::window::CHelpWindow::OpenningProcess()
{
    m_iIndex = UI::Help::KeyFunctionPage;
}

void mu::ui::window::CHelpWindow::ClosingProcess() {}

void mu::ui::window::CHelpWindow::AutoUpdateIndex()
{
    if (++m_iIndex >= UI::Help::PageCount)
    {
        g_pNewUISystem->Hide(mu::ui::window::INTERFACE_HELP);
    }
}
