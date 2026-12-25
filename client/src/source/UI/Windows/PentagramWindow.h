#pragma once

#include "GameLogic/SeasonNine/PentagramTexts.h"
#include "UI/Core/WindowObject.h"
#include "UI/Inventory/ItemCameraTarget.h"
#include "UI/RmlBridge/RmlStackingOrder.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include "UI/Windows/PentagramRmlModel.h"

#include <functional>
#include <string>
#include <vector>

namespace mu::ui::window
{
class CManager;

class CPentagramWindow : public CObject
{
public:
    static constexpr float LayerDepth = UI::RmlBridge::ForegroundPanelLayerDepth;

    CPentagramWindow();
    ~CPentagramWindow() override;

    bool Create(CManager* pNewUIMng);
    void Release();

    bool UpdateMouseEvent() override;
    bool UpdateKeyEvent() override;
    bool Update() override;
    bool Render() override;

    Rml::ElementDocument* GetPlacedDocument() const override
    {
        return m_RmlView.Document();
    }
    float GetLayerDepth() override
    {
        return LayerDepth;
    }
    float GetKeyEventOrder() override
    {
        return 7.0f;
    }

    void OpenningProcess();
    void ClosingProcess();

private:
    void BuildRmlUi();
    void SyncRmlModel();
    void BindRmlModel(Rml::DataModelConstructor& c, PentagramRmlModel& model);

    CManager* m_pNewUIMng = nullptr;
    UI::RmlBridge::ThemedView<PentagramRmlModel> m_RmlView{
        "pentagram_window",
        [this](Rml::DataModelConstructor& c, PentagramRmlModel& model) { BindRmlModel(c, model); },
        {{"Data/Interface/RmlUi/pentagram_window.rml"}}};
    // A click of the document, done in the next Update().
    enum class Click
    {
        None,
        Middle,
        Place,
        Mix
    };
    void DoClick();
    void ClickMiddle();
    void ClickPlace(int place);
    void ClickMix(const PentagramMixUi& row);
    // Takes the item off the pointer, back to where it was; the bag's slot, or -1 for one from elsewhere.
    static int TakeHeldItem();
    // The state's entry of the bag's item on the pointer, or null.
    static const GameLogic::SeasonNine::PentagramBagEntry* HeldEntry();
    // The game's menu with a page for each few choices; the choice is taken while the window is still open.
    void Choose(std::wstring title, std::vector<std::wstring> labels, std::function<void(int)> chosen, int from = 0);
    // Shows what an action costs and risks; only what is shown is sent, and only while it is still offered.
    void ShowCard(GameLogic::SeasonNine::PentagramCard::Kind kind, int slot, int index);
    void SyncPlaces(PentagramRmlModel& next) const;
    void SyncLists(PentagramRmlModel& next) const;
    void DrawItems();

    bool m_PendingClose = false;
    Click m_Click = Click::None;
    int m_ClickPlace = 0;
    PentagramMixUi m_ClickMix;
    int m_Tab = 0;
    int m_HoverPlace = -1;
    // The state which was last looked at for "open at the mixes".
    std::uint64_t m_SeenGeneration = 0;
    // The pictures of the worn pentagram and its errtels, over the whole disc.
    UI::Items::ItemCameraTarget m_Items{[this](const Rml::Vector2f&, const Rml::Vector2f&) { DrawItems(); }};
};
} // namespace mu::ui::window
