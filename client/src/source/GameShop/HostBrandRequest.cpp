#include "GameShop/HostBrandRequest.h"

#include <chrono>
#include <condition_variable>
#include <mutex>
#include <thread>
#include <utility>

namespace GameShop
{
namespace
{
constexpr std::chrono::milliseconds kExitWait{150};
} // namespace

struct HostBrandRequest::Job
{
    std::atomic<bool> cancelled{false};
    std::mutex mutex;
    std::condition_variable answered;
    std::optional<HostBrandAnswer> answer;
};

HostBrandRequest::~HostBrandRequest()
{
    const auto job = m_job;
    Cancel();
    if (!job)
        return;
    std::unique_lock lock(job->mutex);
    job->answered.wait_for(lock, kExitWait, [&job] { return job->answer.has_value(); });
}

void HostBrandRequest::Start(std::string server, std::string heldLogoUrl, std::string heldLogoSha256,
                             const MakeFetcher& makeFetcher)
{
    Cancel();
    auto job = std::make_shared<Job>();
    auto fetch = makeFetcher(std::shared_ptr<const std::atomic<bool>>(job, &job->cancelled));
    m_job = job;

    std::thread(
        [job = std::move(job), fetch = std::move(fetch), server = std::move(server), heldLogoUrl = std::move(heldLogoUrl),
         heldLogoSha256 = std::move(heldLogoSha256)]
        {
            HostBrandAnswer answer;
            try
            {
                answer = FetchHostBrand(server, heldLogoUrl, heldLogoSha256, fetch);
            }
            catch (...)
            {
                answer = HostBrandAnswer{};
            }
            {
                const std::lock_guard lock(job->mutex);
                job->answer = std::move(answer);
            }
            job->answered.notify_all();
        })
        .detach();
}

std::optional<HostBrandAnswer> HostBrandRequest::Poll()
{
    if (!m_job)
        return std::nullopt;

    std::optional<HostBrandAnswer> answer;
    {
        const std::lock_guard lock(m_job->mutex);
        answer = std::exchange(m_job->answer, std::nullopt);
    }
    if (answer)
        m_job.reset();
    return answer;
}

void HostBrandRequest::Cancel()
{
    if (m_job)
    {
        m_job->cancelled.store(true, std::memory_order_relaxed);
        m_job.reset();
    }
}
} // namespace GameShop
