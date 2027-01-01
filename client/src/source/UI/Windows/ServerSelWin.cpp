
#include "stdafx.h"
#include "ServerSelWin.h"
#include "Core/Input/Input.h"
#include "UI/Core/SceneUICoordinator.h"
#include "UI/Core/WindowSystem.h"
#include "I18N/All.h"

#include "Network/Server/ServerListManager.h"
#include "Network/Reconnect/LoginSceneReconnect.h"
#include "Network/Server/WSclient.h"
#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/MetadataEndpoint.h"
#include "GameLogic/SeasonNine/S9InterfaceImporter.h"
#include "Data/SeasonData/SeasonDataRoot.h"
#include "UI/RmlBridge/S9ThemeLayout.h"
#include "Core/Platform/GameWindow.h"
#include "Core/Platform/OneTimeLoginTicket.h"
#include "Core/Utilities/Log/ErrorReport.h"
#include "Scenes/LoginScene.h"
#include "Scenes/SceneCore.h"
#include "Core/Globals/_enum.h"

#include "Render/RmlUi/RmlUiRuntime.h"
#include "UI/RmlBridge/RmlTheme.h"
#include "UI/RmlBridge/RmlNativeText.h"
#include "Core/Text/Utf8.h"
#include "Core/Utilities/StringUtils.h"
#include "Render/Textures/ZzzOpenglUtil.h"
#include <RmlUi/Core/ElementDocument.h>
#include <RmlUi/Core/Element.h>
#include <RmlUi/Core/Event.h>
#include "Core/Color/Rgb.h"
#include "Core/Utilities/Log/MuLogger.h"
#include "Data/GameData/ServerListData/LoadBar.h"
#include <algorithm>
#include <array>
#include <atomic>
#include <chrono>
#include <cmath>
#include <condition_variable>
#include <filesystem>
#include <mutex>
#include <optional>
#include <set>
#include <string>
#include <string_view>
#include <vector>

namespace
{
// Where the host's metadata is read (i173): the connect server's host, config.ini WebScheme / LocalWebHttp / WebPort /
// WebCaFile.
// A refused setting is logged once per distinct reason; nothing is requested then, and never over plain HTTP.
GameLogic::SeasonNine::MetadataEndpoint CurrentMetadataEndpoint()
{
    auto endpoint = GameLogic::SeasonNine::ResolveMetadataEndpoint(
        GameLogic::SeasonNine::BuildMetadataEndpointSettings(szServerIpAddress, GameConfig::GetInstance()));
    static GameLogic::SeasonNine::MetadataEndpointError lastLogged = GameLogic::SeasonNine::MetadataEndpointError::None;
    if (!endpoint.ok && endpoint.error != lastLogged)
    {
        g_ErrorReport.Write(L"> Realm metadata settings refused: %hs\r\n",
                            GameLogic::SeasonNine::DescribeMetadataEndpointError(endpoint.error).c_str());
    }
    lastLogged = endpoint.error;
    return endpoint;
}

void LogMetadataFailure(GameLogic::SeasonNine::RealmFailureKind kind, const std::string& baseUrl)
{
    if (kind == GameLogic::SeasonNine::RealmFailureKind::None)
        return;
    g_ErrorReport.Write(L"> Realm metadata from %hs failed: %hs\r\n", baseUrl.c_str(),
                        GameLogic::SeasonNine::DescribeMetadataFailure(kind).c_str());
}

// Caps how many groups a server can grow this window's data to.
constexpr std::size_t kMaxGroups = 20;
constexpr float kPercent = 100.0f;
// The font the server buttons are drawn in (server_select.rcss).
constexpr const char* kLabelFontToken = "font-body";
// Languages whose glyphs come from the Chinese and Japanese fonts, which have no italic faces.
constexpr std::array<std::string_view, 3> kLocalesWithoutItalic = {"zh-CN", "zh-TW", "ja"};

// Whether italic text can be drawn as such; where not, a load text is slanted instead.
bool CanDrawItalic()
{
    const char* locale = I18N::GetCurrentLocale();
    const std::string_view current = locale != nullptr ? locale : "";
    if (std::find(kLocalesWithoutItalic.begin(), kLocalesWithoutItalic.end(), current) != kLocalesWithoutItalic.end())
        return false;
    return UI::RmlBridge::ActiveThemeFontHasItalic(kLabelFontToken);
}

// The segments of a server row's bar its load text covers as laid out; none while the row isn't laid out yet.
std::optional<Data::ServerList::CoveredSegments> MeasureCoveredSegments(Rml::Element& row, Rml::Element& text)
{
    Rml::ElementList segments;
    row.QuerySelectorAll(segments, ".server-gauge-segment");
    std::vector<Data::ServerList::SegmentSpan> spans;
    for (Rml::Element* segment : segments)
        spans.push_back(
            {segment->GetAbsoluteOffset(Rml::BoxArea::Border).x, segment->GetBox().GetSize(Rml::BoxArea::Border).x});
    const float left = text.GetAbsoluteOffset(Rml::BoxArea::Border).x;
    const float width = text.GetBox().GetSize(Rml::BoxArea::Border).x;
    if (spans.empty() || spans.front().width <= 0.0f || width <= 0.0f)
        return std::nullopt;
    return Data::ServerList::GetCoveredSegments(spans, left, left + width);
}
bool IsVietnameseLocale()
{
    const char* locale = I18N::GetCurrentLocale();
    return locale != nullptr && (locale[0] == 'v' || locale[0] == 'V') && (locale[1] == 'i' || locale[1] == 'I');
}

const char* RealmSwitchingStatusText(GameLogic::SeasonNine::RealmKey realm)
{
    using GameLogic::SeasonNine::RealmKey;
    const bool vi = IsVietnameseLocale();
    switch (realm)
    {
    case RealmKey::SeasonNine:
        return vi ? "Đang chuyển Season 9..." : "Switching to Season 9...";
    case RealmKey::Arena:
        return vi ? "Đang chuyển Arena..." : "Switching to Arena...";
    case RealmKey::Classic:
        return vi ? "Đang chuyển Classic 0.97d..." : "Switching to Classic 0.97d...";
    case RealmKey::SeasonSix:
    default:
        return vi ? "Đang chuyển Season 6.3..." : "Switching to Season 6.3...";
    }
}

const char* RealmLoadingStageText()
{
    return IsVietnameseLocale() ? "Đang tải bối cảnh..." : "Loading scene...";
}
} // namespace

struct CServerSelWin::RealmSwitchJob
{
    uint64_t seq = 0;
    std::string realmKey;
    GameLogic::SeasonNine::RealmKey targetRealm = GameLogic::SeasonNine::RealmKey::SeasonSix;
    uint16_t fallbackPort = 44406;
    GameLogic::SeasonNine::MetadataEndpoint endpoint;
    std::filesystem::path localS9Dir;

    std::atomic<bool> done{false};
    bool initialDiscoveryOnly = false;
    bool metaOk = false;
    GameLogic::SeasonNine::RealmFailureKind failureKind = GameLogic::SeasonNine::RealmFailureKind::None;
    bool canDial = false;
    uint16_t connectPort = 0;
    GameLogic::SeasonNine::SeasonsDiscoveryResult discovery;
    std::optional<GameLogic::SeasonNine::WebsiteDataSnapshot> snapshot;
    bool s9BundleChecked = false;
    GameLogic::SeasonNine::S9ImportResult s9Import;
    double networkMetaMs = 0.0;
    double packEnsureMs = 0.0;
};

CServerSelWin g_ServerSelWin;

struct CServerSelWin::LauncherInfoFetchState
{
    std::mutex mutex;
    std::condition_variable cv;
    std::atomic<bool> cancelled{false};
    bool done = false;
    bool ready = false;
    std::optional<std::string> hostName;
    uint64_t generation = 0;
};

CServerSelWin::CServerSelWin()
    : m_applyWindowTitle(&Core::Platform::ApplyGameWindowTitle)
{
}

CServerSelWin::~CServerSelWin()
{
    ++m_realmSwitchSeq;
    for (auto& [job, worker] : m_switchWorkers)
    {
        (void)job;
        if (worker.joinable())
            worker.join();
    }
    m_switchWorkers.clear();
    Release();
    CancelLauncherInfoTitleFetch(WorkerCancelMode::WaitBoundedOrDetach);
}

void CServerSelWin::ReapFinishedWorkers()
{
    for (auto it = m_switchWorkers.begin(); it != m_switchWorkers.end();)
    {
        if (it->first && it->first->done.load(std::memory_order_acquire))
        {
            if (it->first->seq != m_realmSwitchSeq)
            {
                mu::log::Get("data")->info(
                    "[AL-11] Generation guard dropped stale {} worker '{}' seq={} (active seq={})",
                    it->first->initialDiscoveryOnly ? "initialDiscoveryOnly" : "switch",
                    it->first->realmKey, it->first->seq, m_realmSwitchSeq);
            }
            if (it->second.joinable())
                it->second.join();
            it = m_switchWorkers.erase(it);
        }
        else
        {
            ++it;
        }
    }
}

void CServerSelWin::StartRealmWorker(std::shared_ptr<RealmSwitchJob> job)
{
    if (m_pendingSwitchJob && !m_pendingSwitchJob->done.load(std::memory_order_acquire) &&
        !m_pendingSwitchJob->initialDiscoveryOnly)
    {
        mu::log::Get("data")->info(
            "[AL-11] SwitchRealm('{}') seq={} supersedes in-flight '{}' seq={}",
            job->realmKey, job->seq, m_pendingSwitchJob->realmKey, m_pendingSwitchJob->seq);
    }
    ReapFinishedWorkers();
    m_pendingSwitchJob = job;
    m_switchWorkers.emplace_back(
        job,
        std::thread(
            [job]()
            {
            const auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
            if (job->initialDiscoveryOnly)
            {
                const auto initialActiveRealm = cache.ActiveRealm();
                const auto fetch = GameLogic::SeasonNine::MakeMetadataFetcher(job->endpoint);
                const long seasonsTimeoutMs = (job->endpoint.scheme == GameLogic::SeasonNine::WebScheme::Https) ? 2500 : 500;
                const auto resp = fetch(job->endpoint.BaseUrl() + "/data/seasons.json", seasonsTimeoutMs);
                if (resp.ok)
                {
                    const auto discovery = GameLogic::SeasonNine::ParseSeasonsJson(resp.body);
                    if (discovery.ok)
                    {
                        job->discovery = discovery;
                        const auto portRealm = GameLogic::SeasonNine::FindRealmOfConnectPort(
                            discovery, job->fallbackPort);
                        job->targetRealm = portRealm ? *portRealm : initialActiveRealm;
                        job->connectPort = job->fallbackPort;
                        job->canDial = portRealm.has_value();

                        if (GameLogic::SeasonNine::IsRealmSupportedOnDesktop(job->targetRealm) &&
                            GameLogic::SeasonNine::CanDialRealm(discovery, job->targetRealm))
                        {
                            const std::string dataPath(GameLogic::SeasonNine::WebsiteDataPathForRealm(job->targetRealm));
                            const auto dataResp = fetch(job->endpoint.BaseUrl() + dataPath, 2500);
                            if (!dataResp.ok)
                            {
                                job->failureKind = dataResp.failureKind != GameLogic::SeasonNine::RealmFailureKind::None
                                                       ? dataResp.failureKind
                                                       : GameLogic::SeasonNine::RealmFailureKind::Network;
                            }
                            else
                            {
                                auto snap = GameLogic::SeasonNine::ParseWebsiteDataJson(dataResp.body);
                                const std::string_view expectedSeason =
                                    GameLogic::SeasonNine::SeasonKeyForRealm(job->targetRealm);
                                bool seasonMatches = snap.ok;
                                if (seasonMatches)
                                {
                                    for (const auto& w : snap.worlds)
                                    {
                                        if (w.season != expectedSeason)
                                        {
                                            seasonMatches = false;
                                            break;
                                        }
                                    }
                                }
                                if (seasonMatches)
                                {
                                    job->snapshot = std::move(snap);
                                    job->metaOk = true;
                                }
                                else
                                {
                                    job->failureKind = snap.ok
                                                           ? GameLogic::SeasonNine::RealmFailureKind::WrongTarget
                                                           : (snap.errorKind != GameLogic::SeasonNine::RealmFailureKind::None
                                                                  ? snap.errorKind
                                                                  : GameLogic::SeasonNine::RealmFailureKind::BadSchema);
                                }
                            }
                        }

                        if (job->targetRealm == GameLogic::SeasonNine::RealmKey::SeasonNine)
                        {
                            const auto tS9Start = std::chrono::steady_clock::now();
                            job->s9BundleChecked = true;
                            job->s9Import = GameLogic::SeasonNine::EnsureS9BundleFromLocalOrHost(
                                job->endpoint.ok ? &job->endpoint : nullptr, job->localS9Dir);
                            job->packEnsureMs =
                                std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - tS9Start)
                                    .count();
                        }
                        job->done.store(true, std::memory_order_release);
                        return;
                    }
                }
                else
                {
                    job->failureKind = resp.failureKind;
                }
                job->metaOk = false;
                job->done.store(true, std::memory_order_release);
                return;
            }

            const auto tMetaStart = std::chrono::steady_clock::now();
            job->metaOk =
                GameLogic::SeasonNine::RefreshRealmMetadata(job->endpoint, job->targetRealm, &job->failureKind);
            job->networkMetaMs =
                std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - tMetaStart).count();
            if (!job->metaOk)
            {
                job->done.store(true, std::memory_order_release);
                return;
            }

            job->discovery = cache.Discovery();
            job->canDial = GameLogic::SeasonNine::CanDialRealm(job->discovery, job->targetRealm);
            if (!job->canDial)
            {
                job->done.store(true, std::memory_order_release);
                return;
            }

            const auto& obs = job->discovery.For(job->targetRealm);
            job->connectPort = (obs.port != 0) ? obs.port : job->fallbackPort;
            job->snapshot = cache.GetWebsiteData(job->targetRealm);

            if (job->targetRealm == GameLogic::SeasonNine::RealmKey::SeasonNine)
            {
                const auto tS9Start = std::chrono::steady_clock::now();
                job->s9BundleChecked = true;
                job->s9Import = GameLogic::SeasonNine::EnsureS9BundleFromLocalOrHost(
                    job->endpoint.ok ? &job->endpoint : nullptr, job->localS9Dir);
                job->packEnsureMs =
                    std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - tS9Start).count();
            }

                job->done.store(true, std::memory_order_release);
            }));
}

void CServerSelWin::Create()
{
    Release();

    // Create() runs on every entry to the login scene: start with no group chosen, so the list
    // does not reopen on the group an earlier visit picked.
    m_iSelectServerBtnIndex = -1;

    // A button in a color of the server list's own has the shade of the theme it was built
    // in (CServerListManager::GetServerButtonColor): a theme switch builds the buttons again.
    m_RmlView.SetAfterReload([this] { UpdateDisplay(); });
    m_RmlView.Ensure();

    CSceneUICoordinator::Instance().GetNewStyleMng().AddUIObj(mu::ui::window::INTERFACE_SERVER_SELECT, this);

    Show(false);

    UpdateDisplay();
}

void CServerSelWin::BindRmlModel(Rml::DataModelConstructor& c, ServerSelRmlModel& model)
{
    auto realmTab = c.RegisterStruct<RealmTabEntry>();
    realmTab.RegisterMember("key", &RealmTabEntry::key);
    realmTab.RegisterMember("label", &RealmTabEntry::label);
    realmTab.RegisterMember("active", &RealmTabEntry::active);
    realmTab.RegisterMember("disabled", &RealmTabEntry::disabled);
    c.RegisterArray<std::vector<RealmTabEntry>>();

    auto group = c.RegisterStruct<GroupEntry>();
    group.RegisterMember("label", &GroupEntry::label);
    group.RegisterMember("btn_pos", &GroupEntry::btnPos);
    group.RegisterMember("checked", &GroupEntry::checked);
    c.RegisterArray<std::vector<GroupEntry>>();

    auto segment = c.RegisterStruct<SegmentEntry>();
    segment.RegisterMember("lit", &SegmentEntry::lit);
    segment.RegisterMember("color", &SegmentEntry::color);
    c.RegisterArray<std::vector<SegmentEntry>>();

    auto color = c.RegisterStruct<ColorEntry>();
    color.RegisterMember("gray", &ColorEntry::gray);
    color.RegisterMember("orange", &ColorEntry::orange);
    color.RegisterMember("silver", &ColorEntry::silver);
    color.RegisterMember("style", &ColorEntry::style);

    auto server = c.RegisterStruct<ServerEntry>();
    server.RegisterMember("label", &ServerEntry::label);
    server.RegisterMember("load_text", &ServerEntry::loadText);
    server.RegisterMember("index", &ServerEntry::index);
    server.RegisterMember("color", &ServerEntry::color);
    server.RegisterMember("load_color", &ServerEntry::loadColor);
    server.RegisterMember("load_bold", &ServerEntry::loadBold);
    server.RegisterMember("load_italic", &ServerEntry::loadItalic);
    server.RegisterMember("load_slant", &ServerEntry::loadSlant);
    server.RegisterMember("segments", &ServerEntry::segments);
    server.RegisterMember("empty_style", &ServerEntry::emptyStyle);
    server.RegisterMember("text_from", &ServerEntry::textFrom);
    server.RegisterMember("text_to", &ServerEntry::textTo);
    c.RegisterArray<std::vector<ServerEntry>>();

    auto loadSizer = c.RegisterStruct<LoadSizerEntry>();
    loadSizer.RegisterMember("text", &LoadSizerEntry::text);
    loadSizer.RegisterMember("bold", &LoadSizerEntry::bold);
    loadSizer.RegisterMember("italic", &LoadSizerEntry::italic);
    c.RegisterArray<std::vector<LoadSizerEntry>>();
    c.RegisterArray<std::vector<Rml::String>>();

    c.Bind("realms", &model.realms);
    c.Bind("realm_status_text", &model.realmStatusText);
    c.Bind("groups", &model.groups);
    c.Bind("servers", &model.servers);
    c.Bind("sizer_names", &model.sizerNames);
    c.Bind("sizer_loads", &model.sizerLoads);
    c.Bind("server_list_visible", &model.serverListVisible);

    c.Bind("pvp_notice", &model.pvpNotice);
    c.Bind("pvp_notice_line0", &model.pvpNoticeLine0);
    c.Bind("pvp_notice_line1", &model.pvpNoticeLine1);
    c.Bind("pvp_notice_line2", &model.pvpNoticeLine2);

    c.Bind("description_text", &model.descriptionText);
    c.Bind("developer_credit", &model.developerCredit);

    c.BindEventCallback("serversel_select_group",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& arguments)
        {
            if (arguments.size() == 1)
                RmlClickSelectGroup(arguments[0].Get<int>(-1));
        });
    c.BindEventCallback("serversel_select_server",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& arguments)
        {
            if (arguments.size() == 1)
                RmlClickSelectServer(arguments[0].Get<int>(-1));
        });
    c.BindEventCallback("serversel_select_realm",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& arguments)
        {
            if (arguments.size() == 1)
                RmlClickSelectRealm(arguments[0].Get<Rml::String>());
        });
    model.pvpNoticeLine0 = StringUtils::WideToNarrow(I18N::Game::SinceHelheimServer);
    model.pvpNoticeLine1 = StringUtils::WideToNarrow(I18N::Game::TendsToBeCrowded);
    model.pvpNoticeLine2 = StringUtils::WideToNarrow(I18N::Game::WeRecommendThatYouUseOtherServers);
}

void CServerSelWin::Release()
{
    CancelLauncherInfoTitleFetch(WorkerCancelMode::NonBlocking);
    Show(false);
}

void CServerSelWin::ShutdownLauncherInfoFetch()
{
    CancelLauncherInfoTitleFetch(WorkerCancelMode::JoinAll);
}

void CServerSelWin::SetLauncherInfoHooksForTesting(GameLogic::SeasonNine::HttpGetFn fetcher,
                                                   std::function<void(std::string_view)> onHostTitle)
{
    m_launcherInfoFetcherOverride = std::move(fetcher);
    m_applyWindowTitle = onHostTitle ? std::move(onHostTitle) : std::function<void(std::string_view)>(&Core::Platform::ApplyGameWindowTitle);
}

void CServerSelWin::StartLauncherInfoTitleFetch(const GameLogic::SeasonNine::MetadataEndpoint& endpoint,
                                                uint64_t generation)
{
    CancelLauncherInfoTitleFetch(WorkerCancelMode::NonBlocking);
    if (!endpoint.ok && !m_launcherInfoFetcherOverride)
        return;

    auto state = std::make_shared<LauncherInfoFetchState>();
    state->generation = generation;
    m_launcherInfoState = state;

    GameLogic::SeasonNine::HttpGetFn fetch = m_launcherInfoFetcherOverride
        ? m_launcherInfoFetcherOverride
        : GameLogic::SeasonNine::MakeCancelableMetadataFetcher(
              endpoint, std::shared_ptr<const std::atomic<bool>>(state, &state->cancelled));

    // Capture only value copies and shared state so closing/destroying CServerSelWin mid-fetch
    // cannot use-after-free UI objects or block the UI thread.
    std::thread worker([endpoint, fetch = std::move(fetch), state]() mutable {
        std::optional<std::string> resolved;
        if (!state->cancelled.load(std::memory_order_acquire))
        {
            resolved = GameLogic::SeasonNine::FetchHostNameFromLauncherInfoWithFetcher(endpoint, fetch);
        }
        {
            std::lock_guard<std::mutex> lock(state->mutex);
            if (!state->cancelled.load(std::memory_order_acquire) && resolved.has_value())
            {
                state->hostName = std::move(resolved);
                state->ready = true;
            }
            state->done = true;
        }
        state->cv.notify_all();
    });

    m_launcherInfoWorkers.push_back(LauncherInfoWorker{std::move(state), std::move(worker)});
}

void CServerSelWin::ReapFinishedLauncherInfoWorkers()
{
    for (auto it = m_launcherInfoWorkers.begin(); it != m_launcherInfoWorkers.end();)
    {
        bool isDone = false;
        {
            std::lock_guard<std::mutex> lock(it->state->mutex);
            isDone = it->state->done;
        }
        if (isDone)
        {
            if (it->thread.joinable())
                it->thread.join();
            it = m_launcherInfoWorkers.erase(it);
        }
        else
        {
            ++it;
        }
    }
}

void CServerSelWin::CancelLauncherInfoTitleFetch(WorkerCancelMode mode)
{
    if (m_launcherInfoState)
    {
        m_launcherInfoState->cancelled.store(true, std::memory_order_release);
        m_launcherInfoState.reset();
    }
    for (auto& worker : m_launcherInfoWorkers)
    {
        worker.state->cancelled.store(true, std::memory_order_release);
    }
    if (mode == WorkerCancelMode::NonBlocking)
    {
        ReapFinishedLauncherInfoWorkers();
        return;
    }

    constexpr auto kBoundedShutdownWait = std::chrono::milliseconds(150);
    for (auto& worker : m_launcherInfoWorkers)
    {
        bool isDone = false;
        {
            std::unique_lock<std::mutex> lock(worker.state->mutex);
            if (mode == WorkerCancelMode::JoinAll)
            {
                worker.state->cv.wait(lock, [&] { return worker.state->done; });
                isDone = true;
            }
            else
            {
                isDone = worker.state->cv.wait_for(lock, kBoundedShutdownWait, [&] { return worker.state->done; });
            }
        }
        if (worker.thread.joinable())
        {
            if (isDone)
                worker.thread.join();
            else
                worker.thread.detach();
        }
    }
    m_launcherInfoWorkers.clear();
}

void CServerSelWin::PollLauncherInfoTitleFetch()
{
    ReapFinishedLauncherInfoWorkers();
    if (!m_launcherInfoState)
        return;

    std::optional<std::string> pendingTitle;
    uint64_t fetchGeneration = 0;
    bool isDone = false;
    {
        std::lock_guard<std::mutex> lock(m_launcherInfoState->mutex);
        isDone = m_launcherInfoState->done;
        if (m_launcherInfoState->ready && !m_launcherInfoState->cancelled.load(std::memory_order_acquire))
        {
            pendingTitle = std::move(m_launcherInfoState->hostName);
            fetchGeneration = m_launcherInfoState->generation;
            m_launcherInfoState->ready = false;
        }
    }

    if (pendingTitle.has_value() &&
        GameLogic::SeasonNine::RealmSessionCache::Instance().IsCurrentGeneration(fetchGeneration) &&
        m_applyWindowTitle)
    {
        m_applyWindowTitle(*pendingTitle);
    }

    if (isDone)
    {
        m_launcherInfoState.reset();
        ReapFinishedLauncherInfoWorkers();
    }
}

void CServerSelWin::Show(bool bShow)
{
    mu::ui::window::CObject::Show(bShow);

    if (!bShow)
    {
        CancelLauncherInfoTitleFetch(WorkerCancelMode::NonBlocking);
    }
    else
    {
        auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
        const auto endpoint = CurrentMetadataEndpoint();
        // A client started on Season 9's port knows its realm already, but not the season's interface yet. Tried once
        // per realm session: the server list shows this window again and again, and without the interface pack (or
        // with another theme chosen by the player) every one of them would load the interface anew.
        const bool needsSeasonNineTheme = cache.ActiveRealm() == GameLogic::SeasonNine::RealmKey::SeasonNine &&
                                          UI::RmlBridge::GetActiveThemeName() != "s9" &&
                                          m_seasonNineThemeTriedGeneration != cache.Generation();
        const bool needsInitialDiscovery = !cache.Discovery().ok && m_initialDiscoveryTriedGeneration != cache.Generation();
        if ((needsInitialDiscovery || needsSeasonNineTheme) && szServerIpAddress[0] != L'\0' && !m_pendingSwitchJob)
        {
            if (endpoint.ok)
            {
                auto job = std::make_shared<RealmSwitchJob>();
                job->seq = ++m_realmSwitchSeq;
                job->initialDiscoveryOnly = true;
                // A click on another realm's tab while this runs has to find the realm it is for.
                job->targetRealm = cache.ActiveRealm();
                m_initialDiscoveryTriedGeneration = cache.Generation();
                if (needsSeasonNineTheme)
                {
                    m_seasonNineThemeTriedGeneration = cache.Generation();
                }
                job->fallbackPort = static_cast<uint16_t>(g_ServerPort);
                job->endpoint = endpoint;
                job->localS9Dir = std::filesystem::current_path() / "Data_S9";
                StartRealmWorker(std::move(job));
            }
        }
        if (szServerIpAddress[0] != L'\0' || m_launcherInfoFetcherOverride)
        {
            StartLauncherInfoTitleFetch(endpoint, cache.Generation());
        }
    }

    if (m_RmlView.Document())
    {
        if (bShow) { SyncRmlModel(); m_RmlView.Document()->Show(); }
        else if (m_RmlView.Document()->IsVisible())
            m_RmlView.Document()->Hide();
    }
    if (bShow)
        m_fitPending = true;
}

void CServerSelWin::SyncHostWorldNamesFromCache()
{
    if (g_ServerListManager == nullptr)
        return;
    const auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    const GameLogic::SeasonNine::RealmKey realm = cache.ActiveRealm();
    const auto snapshot = cache.GetWebsiteData(realm);
    if (!snapshot.has_value() || !snapshot->ok)
    {
        g_ServerListManager->ClearHostWorldNames();
        g_ServerListManager->ClearHostChannels();
        return;
    }
    const char* localeRaw = I18N::GetCurrentLocale();
    const std::string_view locale = localeRaw != nullptr ? std::string_view(localeRaw) : std::string_view("en");
    g_ServerListManager->SetHostWorldNames(GameLogic::SeasonNine::BuildHostWorldGroupNames(
        *snapshot, locale, GameLogic::SeasonNine::SeasonKeyForRealm(realm)));
    std::map<int, CServerListManager::HostChannel> channels;
    for (const GameLogic::SeasonNine::WebsiteServerInfo& server : snapshot->servers)
    {
        channels.insert_or_assign(server.id, CServerListManager::HostChannel{server.vipOnly, server.pvpEnabled});
    }
    g_ServerListManager->SetHostChannels(std::move(channels));
}

void CServerSelWin::UpdateDisplay()
{
    SyncHostWorldNamesFromCache();
    auto& model = m_RmlView.GetModel();

    model.realms.clear();
    const auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    if (cache.Discovery().ok)
    {
        struct RealmMeta { GameLogic::SeasonNine::RealmKey realm; const char* key; const char* label; };
        const std::array<RealmMeta, 4> kRealms{{
            {GameLogic::SeasonNine::RealmKey::SeasonSix, "s6", "Season 6.3"},
            {GameLogic::SeasonNine::RealmKey::SeasonNine, "s9", "Season 9"},
            {GameLogic::SeasonNine::RealmKey::Arena, "arena", "Arena"},
            {GameLogic::SeasonNine::RealmKey::Classic, "classic", IsVietnameseLocale() ? "Classic 0.97d" : "Classic 0.97d"},
        }};
        // Only the realms this client can enter (Arena and Classic appear only when active).
        const auto shownRealms = GameLogic::SeasonNine::RealmTabsToShow(cache.Discovery());
        for (const auto& meta : kRealms)
        {
            if (std::find(shownRealms.begin(), shownRealms.end(), meta.realm) == shownRealms.end())
                continue;
            const auto& obs = cache.Discovery().For(meta.realm);
            RealmTabEntry tab;
            tab.key = meta.key;
            tab.label = meta.label;
            tab.active = (meta.realm == cache.ActiveRealm());
            tab.disabled = (obs.state != GameLogic::SeasonNine::RealmState::Active);
            model.realms.push_back(std::move(tab));
        }
    }

    model.groups.clear();
    std::vector<const CServerGroup*> shownGroups;

    const int nGroupCount = g_ServerListManager->GetServerGroupSize();
    if (nGroupCount >= 1)
    {
        CServerGroup* pServerGroup = nullptr;
        g_ServerListManager->SetFirst();

        bool bTestServerFound = false;
        int nNextBtnPos = 1;
        while (g_ServerListManager->GetNext(pServerGroup))
        {
            if (model.groups.size() >= kMaxGroups)
                continue;

            const std::string label = StringUtils::WideToNarrow(pServerGroup->m_szName);

            // SBP_CENTER is the rare "test/staff server" group; only the first sent is ever shown.
            if (pServerGroup->m_iWidthPos == CServerGroup::SBP_CENTER)
            {
                if (bTestServerFound)
                    continue;
                bTestServerFound = true;

                GroupEntry entry;
                entry.label = label;
                entry.btnPos = 0;
                pServerGroup->m_iBtnPos = 0;
                model.groups.push_back(entry);
                shownGroups.push_back(pServerGroup);
                continue;
            }

            GroupEntry entry;
            entry.label = label;
            entry.btnPos = nNextBtnPos++;
            pServerGroup->m_iBtnPos = entry.btnPos;
            model.groups.push_back(entry);
            shownGroups.push_back(pServerGroup);
        }
    }
    FillSizers(model, shownGroups);

    model.servers.clear();
    model.descriptionText.clear();
    model.pvpNotice = false;

    if (m_iSelectServerBtnIndex != -1)
        m_pSelectServerGroup = g_ServerListManager->GetServerGroupByBtnPos(m_iSelectServerBtnIndex);
    else
        m_pSelectServerGroup = nullptr;

    if (m_pSelectServerGroup != nullptr)
    {
        model.descriptionText = StringUtils::WideToNarrow(m_pSelectServerGroup->m_szDescription);
        model.pvpNotice = m_pSelectServerGroup->m_bPvPServer;

        CServerInfo* pServerInfo = nullptr;
        m_pSelectServerGroup->SetFirst();

        int nServerIndex = 0;
        while (m_pSelectServerGroup->GetNext(pServerInfo))
        {
            model.servers.push_back(MakeServerEntry(*pServerInfo, nServerIndex));
            ++nServerIndex;
        }
    }

    // Unconditional: this is a genuine rebuild (clear + repopulate), not a per-frame poll.
    m_RmlView.MarkDirty("realms");
    m_RmlView.MarkDirty("realm_status_text");
    m_RmlView.MarkDirty("groups");
    m_RmlView.MarkDirty("servers");
    m_RmlView.MarkDirty("sizer_names");
    m_RmlView.MarkDirty("sizer_loads");
    m_RmlView.MarkDirty("pvp_notice");
    m_RmlView.MarkDirty("description_text");
    m_fitPending = true;

    SyncRmlModel();
}

void CServerSelWin::FillSizers(ServerSelRmlModel& model, const std::vector<const CServerGroup*>& groups)
{
    model.sizerNames.clear();
    // Each name once, in the order first met: up to 20 channels of 20 groups.
    std::set<std::string, std::less<>> seen;
    for (const CServerGroup* group : groups)
    {
        // Every channel the group can have, not only those the connect server sent.
        for (int index = 1; index <= MAX_SERVER_PER_GROUP; ++index)
        {
            std::string name = g_ServerListManager->GetServerButtonName(*group, index);
            if (seen.insert(name).second)
                model.sizerNames.push_back(std::move(name));
        }
    }
    model.sizerLoads.clear();
    for (CServerListManager::ButtonLoadText& text : g_ServerListManager->GetButtonLoadTexts())
    {
        // A slanted text (SetLoadTextLook) is as wide as the upright one.
        model.sizerLoads.push_back({std::move(text.text), text.bold, text.italic && CanDrawItalic()});
    }
}

CServerSelWin::ColorEntry CServerSelWin::MakeColorEntry(const Data::ServerList::ButtonColor& color)
{
    ColorEntry entry;
    entry.gray = color.theme == Data::ServerList::ThemeColor::Gray;
    entry.orange = color.theme == Data::ServerList::ThemeColor::Orange;
    entry.silver = color.theme == Data::ServerList::ThemeColor::Silver;
    entry.style = color.shade;
    return entry;
}

void CServerSelWin::SetLoadTextLook(ServerEntry& entry, int percent)
{
    const Data::ServerList::ServerListData& list = g_ServerListManager->GetServerList();
    const Data::ServerList::LoadText* look = list.load.Text(Data::ServerList::GetLoadState(percent));
    if (look == nullptr)
        return;
    entry.loadColor =
        MakeColorEntry(Data::ServerList::ResolveButtonColor(list, look->color, UI::RmlBridge::GetActiveThemeName()));
    entry.loadBold = look->bold;
    entry.loadSlant = look->italic && !CanDrawItalic();
    entry.loadItalic = look->italic && !entry.loadSlant;
}

void CServerSelWin::SetLoadBar(ServerEntry& entry, int percent)
{
    using Data::ServerList::LoadBarPart;
    const Data::ServerList::ServerListData& list = g_ServerListManager->GetServerList();
    const std::string& theme = UI::RmlBridge::GetActiveThemeName();
    const Data::ServerList::ThemeTokenReader readToken = [](const char* token)
    { return UI::RmlBridge::GetActiveThemeToken(token); };

    const auto base = Data::ServerList::ResolveLoadBarColor(list, LoadBarPart::Base, theme, readToken);
    const auto full = Data::ServerList::ResolveLoadBarColor(list, LoadBarPart::Full, theme, readToken);
    const Data::ServerList::LoadBarSegments segments = Data::ServerList::GetLoadBarSegments(
        base.value_or(Core::Color::Rgb{}), full.value_or(Core::Color::Rgb{}), percent);
    for (const Data::ServerList::LoadBarSegment& segment : segments)
    {
        const long litPercent = std::lround(segment.lit * kPercent);
        entry.segments.push_back({std::to_string(litPercent) + "%", Core::Color::FormatRgb(segment.color)});
    }
    if (Data::ServerList::IsThemeLoadBarColor(list, LoadBarPart::Empty, theme))
        return;
    if (const auto empty = Data::ServerList::ResolveLoadBarColor(list, LoadBarPart::Empty, theme, readToken))
        entry.emptyStyle = Core::Color::FormatRgb(*empty);
}

CServerSelWin::ServerEntry CServerSelWin::MakeServerEntry(const CServerInfo& serverInfo, int index) const
{
    ServerEntry entry;
    entry.label = g_ServerListManager->GetServerButtonName(*m_pSelectServerGroup, serverInfo.m_iIndex);
    entry.loadText = g_ServerListManager->GetServerLoadText(serverInfo);
    if (const auto covered = m_coveredByLoadText.find(entry.loadText); covered != m_coveredByLoadText.end())
    {
        entry.textFrom = covered->second.first;
        entry.textTo = covered->second.end;
    }
    entry.index = index;
    entry.color =
        MakeColorEntry(g_ServerListManager->GetServerButtonColor(serverInfo, UI::RmlBridge::GetActiveThemeName()));
    SetLoadTextLook(entry, serverInfo.m_iPercent);
    SetLoadBar(entry, serverInfo.m_iPercent);
    return entry;
}

void CServerSelWin::SelectGroup(int nBtnPos)
{
    if (m_iSelectServerBtnIndex != -1)
    {
        for (auto& entry : m_RmlView.GetModel().groups)
            if (entry.btnPos == m_iSelectServerBtnIndex) entry.checked = false;
    }

    m_iSelectServerBtnIndex = nBtnPos;

    SyncRmlModel();

    LoginSceneReconnect::Instance().RequestServerList();
}

void CServerSelWin::RmlClickSelectGroup(int nBtnPos)
{
    SelectGroup(nBtnPos);
}

namespace
{
// A server that only MuEditor's preview shows (CServerListManager::SetOfflinePreview): nothing to join, which
// the system messages say.
bool RefuseOfflinePreview(const CServerInfo& server)
{
    if (!server.m_offline)
        return false;
#ifdef _EDITOR
    g_pSystemLogBox->AddText(
        Core::Text::FromUtf8(I18N::Editor::OnlyTheEditorShowsThisServerTheConnectServerDidNotSendIt),
        mu::ui::window::TYPE_SYSTEM_MESSAGE);
#endif
    return true;
}
} // namespace

void CServerSelWin::RmlClickSelectServer(int nServerIndex)
{
    if (m_pSelectServerGroup == nullptr)
        return;

    CServerInfo* pServerInfo = m_pSelectServerGroup->GetServerInfo(nServerIndex);
    if (pServerInfo == nullptr || RefuseOfflinePreview(*pServerInfo))
        return;

    PickServer(pServerInfo);
}

void CServerSelWin::PickServer(CServerInfo* pServerInfo)
{
    // A full and an overloaded server say so alike; the original client did nothing for an
    // overloaded one (then "Now preparing").
    if (Data::ServerList::GetLoadState(pServerInfo->m_iPercent) == Data::ServerList::LoadState::Open)
    {
        ConnectToServer(pServerInfo);
    }
    else
    {
        CSceneUICoordinator::Instance().PopUpMsgWin(MESSAGE_SERVER_BUSY);
    }
}

void CServerSelWin::ShowGroup(CServerGroup* pServerGroup)
{
    m_iSelectServerBtnIndex = pServerGroup->m_iBtnPos;
    UpdateDisplay();

    // UpdateDisplay() re-derives m_pSelectServerGroup from the button index,
    // which only agrees with pServerGroup while the list and the index agree
    // -- the group the caller chose is the one it must connect to regardless.
    m_pSelectServerGroup = pServerGroup;
}

bool CServerSelWin::ConnectToServer(CServerInfo* pServerInfo)
{
    if (pServerInfo == nullptr || m_pSelectServerGroup == nullptr || RefuseOfflinePreview(*pServerInfo))
        return false;

    auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    if (!cache.CanDialConnectEndpoint(cache.ActiveRealm()) || !cache.BeginServerConnectRequest(pServerInfo->m_iConnectIndex))
    {
        if (g_pSystemLogBox != nullptr)
        {
            g_pSystemLogBox->AddText(IsVietnameseLocale() ? L"Server đã chọn chưa được xác thực cho cụm server này."
                                                          : L"Selected server is not validated for the active realm.",
                                     mu::ui::window::TYPE_SYSTEM_MESSAGE);
        }
        return false;
    }

    Show(false);

    // The connect server drops a list left open too long; pick the same server
    // again from the fresh list the reconnect brings. By its ID: a server that
    // went down meanwhile moves the ones after it up in the list.
    const int connectIndex = pServerInfo->m_iConnectIndex;
    const auto pickAgain = [connectIndex] { g_ServerSelWin.ResumeServerPick(connectIndex); };
    if (!LoginSceneReconnect::Instance().EnsureConnected(LoginServer::Connect, pickAgain))
        return true;

    SocketClient->ToConnectServer()->SendConnectionInfoRequest(static_cast<uint16_t>(pServerInfo->m_iConnectIndex));
    if (g_pSystemLogBox != nullptr)
    {
        g_pSystemLogBox->AddText(I18N::Game::ConnectingToTheServer, mu::ui::window::TYPE_SYSTEM_MESSAGE);
        g_pSystemLogBox->AddText(I18N::Game::PleaseWait, mu::ui::window::TYPE_SYSTEM_MESSAGE);
    }

    g_ServerListManager->SetSelectServerInfo(m_pSelectServerGroup->m_iServerIndex, m_pSelectServerGroup->m_szName,
                                             pServerInfo->m_iIndex, pServerInfo->m_channel);

    return true;
}

void CServerSelWin::RmlClickSelectRealm(const Rml::String& realmKey)
{
    SwitchRealmByKey(realmKey);
}

bool CServerSelWin::SwitchRealmByKey(std::string_view realmKey)
{
    using GameLogic::SeasonNine::RealmKey;
    const auto clickStart = std::chrono::steady_clock::now();
    RealmKey targetRealm = RealmKey::SeasonSix;
    uint16_t fallbackPort = 44406;
    if (realmKey == "s6")
    {
        targetRealm = RealmKey::SeasonSix;
        fallbackPort = 44406;
    }
    else if (realmKey == "s9")
    {
        targetRealm = RealmKey::SeasonNine;
        fallbackPort = 44506;
    }
    else if (realmKey == "classic")
    {
        targetRealm = RealmKey::Classic;
        fallbackPort = 44706;
    }
    else if (realmKey == "arena")
    {
        targetRealm = RealmKey::Arena;
        fallbackPort = 44606;
    }
    else
    {
        return false;
    }

    auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    if (m_pendingSwitchJob && m_pendingSwitchJob->targetRealm == targetRealm)
    {
        return true;
    }

    if (targetRealm == cache.ActiveRealm())
    {
        if (m_pendingSwitchJob)
        {
            ++m_realmSwitchSeq;
            m_pendingSwitchJob.reset();
            m_pendingThemeName.clear();
            m_pendingThemeGeneration = 0;
            m_realmSwitchVisualActive = false;
            m_RmlView.GetModel().realmStatusText.clear();
            UpdateDisplay();
        }
        return true;
    }

    if (!GameLogic::SeasonNine::IsRealmSupportedOnDesktop(targetRealm))
    {
        // No request and no reconnect: the realm stays as it is.
        mu::log::Get("data")->info("[AL-11] SwitchRealm('{}') rejected in 0.0 ms (unsupported on desktop)", realmKey);
        m_RmlView.GetModel().realmStatusText =
            IsVietnameseLocale() ? "Cụm server này chưa khả dụng trên bản desktop."
                                 : "This realm is not available in this client.";
        UpdateDisplay();
        return false;
    }

    const auto endpoint = CurrentMetadataEndpoint();
    if (!endpoint.ok)
    {
        // Refused settings: no request at all (no HTTPS attempt, and never plain HTTP).
        m_RmlView.GetModel().realmStatusText = GameLogic::SeasonNine::DescribeMetadataEndpointError(endpoint.error);
        UpdateDisplay();
        return false;
    }

    auto job = std::make_shared<RealmSwitchJob>();
    job->seq = ++m_realmSwitchSeq;
    job->realmKey = std::string(realmKey);
    job->targetRealm = targetRealm;
    job->fallbackPort = fallbackPort;
    job->endpoint = endpoint;
    job->localS9Dir = std::filesystem::current_path() / "Data_S9";

    BeginRealmSwitchTelemetry(job->realmKey.c_str());
    m_realmSwitchVisualActive = false;
    m_RmlView.GetModel().realmStatusText = RealmSwitchingStatusText(targetRealm);
    m_RmlView.MarkDirty("realm_status_text");
    StartRealmWorker(std::move(job));

    const double clickDispatchMs =
        std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - clickStart).count();
    mu::log::Get("data")->info(
        "[AL-11] SwitchRealm('{}') click dispatched async worker on render thread in {:.1f} ms",
        std::string(realmKey), clickDispatchMs);
    return true;
}

void CServerSelWin::QueueThemeForRealm(GameLogic::SeasonNine::RealmKey realm)
{
    using GameLogic::SeasonNine::RealmKey;
    const auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    // Defer theme reload to Update() outside RmlUi click dispatch, bound to this generation.
    if (realm == RealmKey::SeasonNine)
    {
        if (UI::RmlBridge::GetActiveThemeName() != "s9")
        {
            m_pendingThemeName = "s9";
            m_pendingThemeGeneration = cache.Generation();
        }
    }
    else if (UI::RmlBridge::GetActiveThemeName() == "s9")
    {
        m_pendingThemeName = UI::RmlBridge::ResolveSavedPlayerThemeName();
        m_pendingThemeGeneration = cache.Generation();
    }
}

void CServerSelWin::ResumeServerPick(int connectIndex)
{
    // The fresh list is up already (UI::LoginScene::ServerListReceived). A server
    // that left it meanwhile leaves the next pick to the player.
    CServerGroup* pServerGroup = nullptr;
    CServerInfo* pServerInfo = g_ServerListManager->FindServer(connectIndex, pServerGroup);
    if (pServerInfo == nullptr || pServerGroup->m_iBtnPos < 0)
        return;

    // A server that filled up meanwhile gets the answer a click on it gets.
    ShowGroup(pServerGroup);
    PickServer(pServerInfo);
}

bool CServerSelWin::SelectServer(const wchar_t* groupName, int serverIndex)
{
    CServerGroup* pChosenGroup = nullptr;
    CServerGroup* pServerGroup = nullptr;

    g_ServerListManager->SetFirst();
    while (g_ServerListManager->GetNext(pServerGroup))
    {
        const bool bWanted = (groupName == nullptr || groupName[0] == L'\0')
                                 ? (pChosenGroup == nullptr)
                                 : (wcscmp(pServerGroup->m_szName, groupName) == 0);
        if (bWanted)
        {
            pChosenGroup = pServerGroup;
            break;
        }
    }

    if (pChosenGroup == nullptr)
        return false;

    // A group the display never placed (never sent this session) has no
    // button position to select.
    const int iBtnPos = pChosenGroup->m_iBtnPos;
    if (iBtnPos < 0)
        return false;

    // Same two steps the click path takes: mark the group, rebuild the
    // server list against it, then connect to the chosen server. The group
    // has to be marked before the server can be looked up, so a failure
    // after this point puts the previous selection back rather than leaving
    // the screen on a group the caller never reached.
    const int iPreviousBtnIndex = m_iSelectServerBtnIndex;
    ShowGroup(pChosenGroup);

    CServerInfo* pServerInfo = m_pSelectServerGroup->GetServerInfo(serverIndex);
    if (pServerInfo == nullptr ||
        Data::ServerList::GetLoadState(pServerInfo->m_iPercent) != Data::ServerList::LoadState::Open)
    {
        m_iSelectServerBtnIndex = iPreviousBtnIndex;
        UpdateDisplay();
        return false;
    }

    return ConnectToServer(pServerInfo);
}

bool CServerSelWin::UpdateMouseEvent()
{
    if (!IsVisible())
        return true;

    // server_select.rcss is in px, or in the legacy theme's scene-window rem (RmlNativeText.h).
    const float scale =
        UI::RmlBridge::SceneWindowPixelRatio(static_cast<int>(WindowWidth), static_cast<int>(WindowHeight));
    const int panelWidth = static_cast<int>(std::lround(kPanelWidth * scale));
    const int panelHeight = static_cast<int>(std::lround(kPanelHeight * scale));
    const int nLeft = (static_cast<int>(WindowWidth) - panelWidth) / 2;
    const int nTop = (static_cast<int>(WindowHeight) - panelHeight) / 2;

    RECT rc;
    ::SetRect(&rc, nLeft, nTop, nLeft + panelWidth, nTop + panelHeight);
    if (::PtInRect(&rc, CInput::Instance().GetCursorPos()))
        return false;

    return true;
}

bool CServerSelWin::Update()
{
    PollLauncherInfoTitleFetch();
    if (IsVisible() && m_RmlView.Document())
        SyncRmlModel();

    if (m_pendingSwitchJob && m_pendingSwitchJob->done.load(std::memory_order_acquire))
    {
        const std::shared_ptr<RealmSwitchJob> job = std::move(m_pendingSwitchJob);
        if (job->seq == m_realmSwitchSeq)
        {
            auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
            if (job->initialDiscoveryOnly)
            {
                if (job->discovery.ok)
                {
                    cache.SetDiscovery(job->discovery);
                    if (job->canDial && job->targetRealm != cache.ActiveRealm())
                    {
                        cache.SwitchRealm(job->targetRealm, job->connectPort);
                        cache.SetDiscovery(job->discovery);
                        g_ServerListManager->ClearHostWorldNames();
                        g_ServerListManager->ClearHostChannels();
                        StartLauncherInfoTitleFetch(job->endpoint, cache.Generation());
                    }
                    else if (!GameLogic::SeasonNine::CanDialRealm(job->discovery, cache.ActiveRealm()))
                    {
                        if (const auto preferred = GameLogic::SeasonNine::PreferredDesktopRealm(job->discovery))
                        {
                            const uint16_t preferredPort = job->discovery.For(*preferred).port;
                            const bool portChanged = g_ServerPort != preferredPort;
                            g_ServerPort = preferredPort;
                            cache.SwitchRealm(*preferred, preferredPort);
                            cache.SetDiscovery(job->discovery);
                            g_ServerListManager->ClearHostWorldNames();
                            g_ServerListManager->ClearHostChannels();
                            QueueThemeForRealm(*preferred);
                            if (portChanged && SocketClient != nullptr &&
                                CurrentProtocolState < REQUEST_JOIN_SERVER)
                            {
                                DeleteSocket();
                                g_ServerListManager->Release();
                                ConnectForLogin(szServerIpAddress, preferredPort, ConnectionKind::ConnectServer);
                            }
                        }
                    }
                }
                if (job->snapshot.has_value() && job->snapshot->ok)
                {
                    cache.ApplyWebsiteDataIfCurrent(cache.Generation(), job->targetRealm, *job->snapshot);
                }
                if (!job->metaOk && job->failureKind != GameLogic::SeasonNine::RealmFailureKind::None)
                {
                    LogMetadataFailure(job->failureKind, job->endpoint.BaseUrl());
                }
                if (job->s9BundleChecked && job->s9Import.ok)
                {
                    UI::RmlBridge::SetValidatedS9BundleDir(job->s9Import.bundleDir);
                    m_validatedS9ThisSwitch = true;
                }
                if (job->canDial && job->targetRealm == GameLogic::SeasonNine::RealmKey::SeasonNine)
                {
                    QueueThemeForRealm(job->targetRealm);
                }
                UpdateDisplay();
            }
            else if (!job->metaOk)
            {
                mu::log::Get("data")->info("[AL-11] SwitchRealm('{}') worker aborted at network metadata ({:.1f} ms)",
                                           job->realmKey, job->networkMetaMs);
                LogMetadataFailure(job->failureKind, job->endpoint.BaseUrl());
                m_RmlView.GetModel().realmStatusText = GameLogic::SeasonNine::DescribeMetadataFailure(job->failureKind);
                UpdateDisplay();
                EndRealmSwitchTelemetry(true);
            }
            else if (!job->canDial)
            {
                m_RmlView.GetModel().realmStatusText =
                    IsVietnameseLocale() ? "Cụm server hiện không khả dụng." : "Realm is unavailable or disabled.";
                UpdateDisplay();
                EndRealmSwitchTelemetry(true);
            }
            else
            {
                if (job->targetRealm != cache.ActiveRealm())
                {
                    Core::Platform::ClearOneTimeLoginTicket();
                }
                cache.SwitchRealm(job->targetRealm, job->connectPort);
                cache.SetDiscovery(job->discovery);
                if (job->snapshot.has_value() && job->snapshot->ok)
                {
                    cache.ApplyWebsiteDataIfCurrent(cache.Generation(), job->targetRealm, *job->snapshot);
                }
                if (!cache.CanDialConnectEndpoint(job->targetRealm))
                {
                    m_RmlView.GetModel().realmStatusText =
                        IsVietnameseLocale() ? "Xác thực cụm server thất bại." : "Realm validation failed.";
                    UpdateDisplay();
                    EndRealmSwitchTelemetry(true);
                }
                else
                {
                    g_ServerPort = job->connectPort;
                    if (SocketClient != nullptr)
                    {
                        DeleteSocket();
                    }
                    g_ServerListManager->Release();
                    g_ServerListManager->ClearHostWorldNames();
                    g_ServerListManager->ClearHostChannels();
                    m_iSelectServerBtnIndex = -1;
                    m_pSelectServerGroup = nullptr;

                    if (job->s9BundleChecked)
                    {
                        if (job->s9Import.ok)
                        {
                            UI::RmlBridge::SetValidatedS9BundleDir(job->s9Import.bundleDir);
                            m_validatedS9ThisSwitch = true;
                        }
                        else
                        {
                            m_validatedS9ThisSwitch = false;
                            if (!job->s9Import.errorCode.empty())
                            {
                                g_ErrorReport.Write(L"> S9 interface pack import failed: %hs\r\n",
                                                    job->s9Import.errorCode.c_str());
                            }
                            if (g_pSystemLogBox != nullptr)
                            {
                                g_pSystemLogBox->AddText(
                                    IsVietnameseLocale()
                                        ? L"Không thể tải giao diện Season 9; tạm dùng giao diện mặc định."
                                        : L"Could not load Season 9 interface pictures; using default interface.",
                                    mu::ui::window::TYPE_SYSTEM_MESSAGE);
                            }
                        }
                    }

                    const auto tSockStart = std::chrono::steady_clock::now();
                    if (ConnectForLogin(szServerIpAddress, job->connectPort, ConnectionKind::ConnectServer) == FALSE)
                    {
                        m_RmlView.GetModel().realmStatusText =
                            IsVietnameseLocale() ? "Không thể kết nối tới cụm server đã chọn."
                                                 : "Failed to connect to the selected realm.";
                        UpdateDisplay();
                        EndRealmSwitchTelemetry(true);
                    }
                    else
                    {
                        const double sockMs =
                            std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - tSockStart)
                                .count();
                        mu::log::Get("data")->info(
                            "[AL-11] SwitchRealm('{}') worker ready: network_meta={:.1f} ms (worker), pack_ensure={:.1f} ms (worker, cacheHit={}), connect_socket={:.1f} ms (render)",
                            job->realmKey, job->networkMetaMs, job->packEnsureMs, job->s9Import.cacheHit, sockMs);
                        m_RmlView.GetModel().realmStatusText = RealmLoadingStageText();
                        m_realmSwitchVisualActive = true;
                        UpdateDisplay();
                        QueueThemeForRealm(job->targetRealm);
                    }
                }
            }
        }
    }

    if (!m_pendingThemeName.empty())
    {
        const std::string targetTheme = std::move(m_pendingThemeName);
        const uint64_t targetGen = m_pendingThemeGeneration;
        m_pendingThemeName.clear();
        m_pendingThemeGeneration = 0;

        if (GameLogic::SeasonNine::RealmSessionCache::Instance().IsCurrentGeneration(targetGen) &&
            UI::RmlBridge::GetActiveThemeName() != targetTheme)
        {
            const auto tThemeStart = std::chrono::steady_clock::now();
            const bool revalidate = (targetTheme != "s9") || !m_validatedS9ThisSwitch;
            m_validatedS9ThisSwitch = false;
            UI::RmlBridge::SetActiveThemeName(targetTheme, revalidate);
            const double setThemeMs =
                std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - tThemeStart).count();
            UI::RmlBridge::BeginAsyncThemeReload();
            mu::log::Get("data")->info(
                "[AL-11] Theme swap queued ('{}'): set_theme={:.1f} ms, docs_queued=async",
                targetTheme, setThemeMs);
        }
    }

    if (m_realmSwitchVisualActive && !m_pendingSwitchJob && m_pendingThemeName.empty() &&
        !UI::RmlBridge::HasPendingVisibleThemeReload() && !IsLoginSceneRealmReloadPending())
    {
        m_realmSwitchVisualActive = false;
        ReapFinishedWorkers();
        if (m_RmlView.GetModel().realmStatusText == RealmLoadingStageText())
        {
            m_RmlView.GetModel().realmStatusText.clear();
            UpdateDisplay();
        }
        EndRealmSwitchTelemetry(false);
    }

    if (m_fitPending || WindowWidth != m_fitWindowWidth || WindowHeight != m_fitWindowHeight)
        FitLoadTexts();
    return true;
}

void CServerSelWin::FitLoadTexts()
{
    Rml::ElementDocument* document = m_RmlView.Document();
    if (document == nullptr || !IsVisible())
        return;
    // The rows are built from `servers` by RmlUi's next update, at the end of the frame: until then
    // the document has the rows of the last list, or none, and they say nothing about the new ones.
    if (m_RmlView.IsDirty("servers"))
    {
        m_fitPending = true;
        return;
    }
    m_fitWindowWidth = WindowWidth;
    m_fitWindowHeight = WindowHeight;

    std::vector<ServerEntry>& servers = m_RmlView.GetModel().servers;
    Rml::ElementList rows;
    document->QuerySelectorAll(rows, ".server-option-btn.server-row");
    bool changed = false;
    bool unmeasured = false;
    size_t index = 0;
    for (Rml::Element* row : rows)
    {
        // The sizer row comes after the servers' rows.
        if (row->IsClassSet("server-row-sizer") || index >= servers.size())
            break;
        ServerEntry& entry = servers[index++];
        Rml::Element* text = row->QuerySelector(".server-load");
        if (entry.loadText.empty() || text == nullptr)
            continue;
        const std::optional<Data::ServerList::CoveredSegments> covered = MeasureCoveredSegments(*row, *text);
        // Not laid out yet (a row just built): the next frame has it.
        if (!covered)
        {
            unmeasured = true;
            continue;
        }
        m_coveredByLoadText[entry.loadText] = *covered;
        if (entry.textFrom != covered->first || entry.textTo != covered->end)
        {
            entry.textFrom = covered->first;
            entry.textTo = covered->end;
            changed = true;
        }
    }
    // The hidden segments can lay the row out anew: the next pass checks it.
    m_fitPending = changed || unmeasured;
    if (changed)
        m_RmlView.MarkDirty("servers");
}

bool CServerSelWin::Render()
{
    return true;
}

#ifdef _EDITOR
int CServerSelWin::GetOpenGroupId() const
{
    if (m_iSelectServerBtnIndex == -1)
        return -1;

    // By its button, not m_pSelectServerGroup: that can be left on a deleted group.
    const CServerGroup* pServerGroup = g_ServerListManager->GetServerGroupByBtnPos(m_iSelectServerBtnIndex);
    return pServerGroup != nullptr ? pServerGroup->m_iServerIndex : -1;
}

void CServerSelWin::ShowRebuiltGroups(int openGroupId)
{
    // The first pass gives the rebuilt groups their buttons.
    m_iSelectServerBtnIndex = -1;
    UpdateDisplay();
    if (openGroupId < 0)
        return;

    CServerGroup* pServerGroup = nullptr;
    g_ServerListManager->SetFirst();
    while (g_ServerListManager->GetNext(pServerGroup))
    {
        if (pServerGroup->m_iServerIndex == openGroupId && pServerGroup->m_iBtnPos >= 0)
        {
            m_iSelectServerBtnIndex = pServerGroup->m_iBtnPos;
            UpdateDisplay();
            return;
        }
    }
}
#endif

// Called only at the point of an actual state change, not polled from Render() every frame --
// this window's state only changes from its own click handlers and, in editor builds, from
// ShowRebuiltGroups after the Server List window built the groups again.
void CServerSelWin::SyncRmlModel()
{
    if (!m_RmlView.Document()) return;

    auto& model = m_RmlView.GetModel();

    bool groupsChanged = false;
    for (auto& entry : model.groups)
    {
        const bool checked = (entry.btnPos == m_iSelectServerBtnIndex);
        if (entry.checked != checked) { entry.checked = checked; groupsChanged = true; }
    }
    if (groupsChanged)
        m_RmlView.MarkDirty("groups");

    // Derived from m_pSelectServerGroup rather than stored separately, so it can't drift out of sync.
    const bool serverListVisible = (m_pSelectServerGroup != nullptr);
    if (model.serverListVisible != serverListVisible)
    {
        model.serverListVisible = serverListVisible;
        m_RmlView.MarkDirty("server_list_visible");
    }

    const wchar_t* creditWide = I18N::Game::DeveloperCredit;
    if (creditWide != m_cachedDeveloperCreditPtr)
    {
        m_cachedDeveloperCreditPtr = creditWide;
        m_cachedDeveloperCreditUtf8 = StringUtils::WideToNarrow(creditWide);
    }
    if (model.developerCredit != m_cachedDeveloperCreditUtf8)
    {
        model.developerCredit = m_cachedDeveloperCreditUtf8;
        m_RmlView.MarkDirty("developer_credit");
    }
}
