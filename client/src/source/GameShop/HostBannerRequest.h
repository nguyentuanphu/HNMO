#pragma once

#include "GameShop/HostBanner.h"

#include <atomic>
#include <functional>
#include <memory>
#include <optional>
#include <string>

namespace GameShop
{
// Asks a host's website for its banner without holding up the game: the requests run on their own thread, and the main
// thread takes the answer with Poll(). The thread holds nothing of this object, so either may end first.
class HostBannerRequest
{
public:
    // The fetcher for one request; it gives up when the flag becomes true.
    using MakeFetcher =
        std::function<GameLogic::SeasonNine::HttpGetFn(std::shared_ptr<const std::atomic<bool>> cancelled)>;

    HostBannerRequest() = default;
    ~HostBannerRequest();
    HostBannerRequest(const HostBannerRequest&) = delete;
    HostBannerRequest& operator=(const HostBannerRequest&) = delete;

    // Replaces a request still running: its answer is dropped.
    void Start(std::string server, std::string heldVersion, const MakeFetcher& makeFetcher);
    // The answer, once, when it is there.
    std::optional<HostBannerAnswer> Poll();
    void Cancel();

private:
    struct Job;
    std::shared_ptr<Job> m_job;
};
} // namespace GameShop
