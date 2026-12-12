#pragma once

#include "GameLogic/SeasonNine/S9ServerFeatures.h"
#include "UI/Core/WindowObject.h"
#include "UI/RmlBridge/RmlStackingOrder.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include "UI/Windows/GremoryCaseRmlModel.h"

#include <cstddef>
#include <cstdint>

namespace mu::ui::window
{
class CManager;

/// The Season 9 Gremory Case (Alt+K): the rewards the server lists (F5 61/62). A claim (F5 63) removes its row only
/// when the server answers ok (F5 64); an error keeps it and shows the server's message, and the button comes back
/// after 10 seconds without an answer or on a refresh. A notice (F5 66) reloads the list.
class CGremoryCaseWindow : public CObject
{
public:
    static constexpr float LayerDepth = UI::RmlBridge::ForegroundPanelLayerDepth;

    CGremoryCaseWindow();
    ~CGremoryCaseWindow() override;

    bool Create(CManager* pNewUIMng);
    void Release();

    bool UpdateMouseEvent() override;
    bool UpdateKeyEvent() override;
    bool Update() override;
    bool Render() override;

    Rml::ElementDocument* GetPlacedDocument() const override { return m_RmlView.Document(); }
    float GetLayerDepth() override { return LayerDepth; }
    float GetKeyEventOrder() override { return 7.0f; }

    void OpenningProcess();
    void ClosingProcess();

    /// F5 62/64/66 from the server; false for any other packet.
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

    const GameLogic::SeasonNine::Features::GremoryCaseModel& Model() const { return m_Model; }

private:
    void BuildRmlUi();
    void SyncRmlModel();
    void BindRmlModel(Rml::DataModelConstructor& c, GremoryCaseRmlModel& model);
    void Refresh();
    void Claim(const Rml::String& id);
    Rml::String StatusText() const;
    Rml::String MetaOf(const GameLogic::SeasonNine::Features::GremoryReward& reward, std::int64_t nowUtcMs) const;

    CManager* m_pNewUIMng = nullptr;
    UI::RmlBridge::ThemedView<GremoryCaseRmlModel> m_RmlView{"gremory_case",
        [this](Rml::DataModelConstructor& c, GremoryCaseRmlModel& model) { BindRmlModel(c, model); },
        {{"Data/Interface/RmlUi/gremory_case.rml"}}};
    bool m_PendingClose = false;
    bool m_PendingRefresh = false;
    int m_ActiveTab = 0; // 0 = character, 1 = account
    Rml::String m_PendingClaimId;
    GameLogic::SeasonNine::Features::GremoryCaseModel m_Model;
};
} // namespace mu::ui::window
