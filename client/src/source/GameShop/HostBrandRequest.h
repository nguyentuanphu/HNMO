#pragma once

#include "GameShop/HostBrand.h"

#include <atomic>
#include <functional>
#include <memory>
#include <optional>
#include <string>

namespace GameShop
{
// Runs FetchHostBrand off the main thread; one request at a time, newest wins.
class HostBrandRequest
{
public:
    using MakeFetcher = std::function<GameLogic::SeasonNine::HttpGetFn(std::shared_ptr<const std::atomic<bool>>)>;

    HostBrandRequest() = default;
    ~HostBrandRequest();
    HostBrandRequest(const HostBrandRequest&) = delete;
    HostBrandRequest& operator=(const HostBrandRequest&) = delete;

    void Start(std::string server, std::string heldLogoUrl, std::string heldLogoSha256, const MakeFetcher& makeFetcher);
    [[nodiscard]] std::optional<HostBrandAnswer> Poll();
    void Cancel();

private:
    struct Job;
    std::shared_ptr<Job> m_job;
};
} // namespace GameShop
