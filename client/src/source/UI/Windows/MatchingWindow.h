#pragma once

#include "GameLogic/SeasonNine/S9ServerFeatures.h"
#include "UI/Core/WindowObject.h"
#include "UI/RmlBridge/RmlStackingOrder.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include "UI/Windows/MatchingRmlModel.h"

#include <cstddef>
#include <cstdint>
#include <optional>
#include <vector>

namespace mu::ui::window
{
class CManager;

/// Season 9 Party / Guild Matching on the server's board (F5 67 -> F5 68, notices F5 69). Nothing is listed or
/// posted locally: a post counts only when the server's state says ok, and the party size is the server's.
class CMatchingWindow : public CObject
{
public:
    static constexpr float LayerDepth = UI::RmlBridge::ForegroundPanelLayerDepth;

    CMatchingWindow();
    ~CMatchingWindow() override;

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

    /// F5 68/69 from the server; false for any other packet.
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    void BuildRmlUi();
    void SyncRmlModel();
    void BindRmlModel(Rml::DataModelConstructor& c, MatchingRmlModel& model);
    void Send(GameLogic::SeasonNine::Features::MatchingCommand command);

    CManager* m_pNewUIMng = nullptr;
    UI::RmlBridge::ThemedView<MatchingRmlModel> m_RmlView{"matching_window",
        [this](Rml::DataModelConstructor& c, MatchingRmlModel& model) { BindRmlModel(c, model); },
        {{"Data/Interface/RmlUi/matching_window.rml"}}};
    bool m_PendingClose = false;
    int m_ActiveTab = 0; // 0 = party, 1 = guild
    // Commands from the RML events, sent in Update.
    std::vector<GameLogic::SeasonNine::Features::MatchingCommand> m_PendingCommands;
    std::optional<GameLogic::SeasonNine::Features::MatchingState> m_State;
    Rml::String m_Status;
};
} // namespace mu::ui::window
