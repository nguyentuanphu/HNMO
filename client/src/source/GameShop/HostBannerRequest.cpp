#include "GameShop/HostBannerRequest.h"

#include <chrono>
#include <condition_variable>
#include <mutex>
#include <thread>
#include <utility>

namespace GameShop
{
namespace
{
// When the game ends, long enough for a cancelled request to give up, without holding up the exit.
constexpr std::chrono::milliseconds kExitWait{150};
} // namespace

struct HostBannerRequest::Job
{
    std::atomic<bool> cancelled{false};
    std::mutex mutex;
    std::condition_variable answered;
    std::optional<HostBannerAnswer> answer;
};

HostBannerRequest::~HostBannerRequest()
{
    const auto job = m_job;
    Cancel();
    if (!job)
        return;
    std::unique_lock lock(job->mutex);
    job->answered.wait_for(lock, kExitWait, [&job] { return job->answer.has_value(); });
}

void HostBannerRequest::Start(std::string server, std::string heldVersion, const MakeFetcher& makeFetcher)
{
    Cancel();
    auto job = std::make_shared<Job>();
    auto fetch = makeFetcher(std::shared_ptr<const std::atomic<bool>>(job, &job->cancelled));
    m_job = job;

    std::thread(
        [job = std::move(job), fetch = std::move(fetch), server = std::move(server), heldVersion = std::move(heldVersion)]
        {
            HostBannerAnswer answer;
            try
            {
                answer = FetchHostBanner(server, heldVersion, fetch);
            }
            catch (...)
            {
                answer = HostBannerAnswer{};
            }
            {
                const std::lock_guard lock(job->mutex);
                job->answer = std::move(answer);
            }
            job->answered.notify_all();
        })
        .detach();
}

std::optional<HostBannerAnswer> HostBannerRequest::Poll()
{
    if (!m_job)
        return std::nullopt;

    std::optional<HostBannerAnswer> answer;
    {
        const std::lock_guard lock(m_job->mutex);
        answer = std::exchange(m_job->answer, std::nullopt);
    }
    if (answer)
        m_job.reset();
    return answer;
}

void HostBannerRequest::Cancel()
{
    if (m_job)
        m_job->cancelled = true;
    m_job.reset();
}
} // namespace GameShop
