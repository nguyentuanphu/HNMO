#include <doctest.h>

#include "Render/Renderer/MuRenderer.h"
#include "Render/Renderer/SdlGpuDeviceHealth.h"

TEST_CASE("SdlGpuDeviceHealth clamps threshold and latches lost state after consecutive failures [render][sdl_gpu_device_health]")
{
    Render::SdlGpuDeviceHealth zeroThreshold(0u);
    CHECK(zeroThreshold.Threshold() == 1u);
    const Render::DeviceFailureOutcome firstZero = zeroThreshold.RecordFailure();
    CHECK(firstZero.deviceLost);
    CHECK(firstZero.newlyLost);
    CHECK(firstZero.shouldLog);
    CHECK(firstZero.consecutiveFailures == 1u);

    Render::SdlGpuDeviceHealth health;
    CHECK(health.Threshold() == Render::SdlGpuDeviceHealth::kDefaultLostThreshold);
    CHECK_FALSE(health.IsDeviceLost());
    CHECK(health.ConsecutiveFailures() == 0u);

    const Render::DeviceFailureOutcome f1 = health.RecordFailure();
    CHECK_FALSE(f1.deviceLost);
    CHECK_FALSE(f1.newlyLost);
    CHECK(f1.shouldLog);
    CHECK(f1.consecutiveFailures == 1u);

    const Render::DeviceFailureOutcome f2 = health.RecordFailure();
    CHECK_FALSE(f2.deviceLost);
    CHECK_FALSE(f2.newlyLost);
    CHECK(f2.shouldLog);
    CHECK(f2.consecutiveFailures == 2u);

    health.RecordSuccess();
    CHECK_FALSE(health.IsDeviceLost());
    CHECK(health.ConsecutiveFailures() == 0u);

    CHECK_FALSE(health.RecordFailure().deviceLost);
    CHECK_FALSE(health.RecordFailure().deviceLost);
    const Render::DeviceFailureOutcome f3 = health.RecordFailure();
    CHECK(f3.deviceLost);
    CHECK(f3.newlyLost);
    CHECK(f3.shouldLog);
    CHECK(f3.consecutiveFailures == 3u);
    CHECK(health.IsDeviceLost());

    const Render::DeviceFailureOutcome f4 = health.RecordFailure();
    CHECK(f4.deviceLost);
    CHECK_FALSE(f4.newlyLost);
    CHECK_FALSE(f4.shouldLog);
    CHECK(f4.consecutiveFailures == 4u);

    health.RecordSuccess();
    CHECK(health.IsDeviceLost());
    CHECK(health.ConsecutiveFailures() == 4u);

    health.Reset();
    CHECK_FALSE(health.IsDeviceLost());
    CHECK(health.ConsecutiveFailures() == 0u);
}

TEST_CASE("SdlGpuDeviceHealth rate-limits repeated logs before high threshold [render][sdl_gpu_device_health]")
{
    Render::SdlGpuDeviceHealth health(10u);

    for (std::uint32_t i = 1u; i <= 11u; ++i)
    {
        const Render::DeviceFailureOutcome outcome = health.RecordFailure();
        CHECK(outcome.consecutiveFailures == i);
        if (i < 10u)
        {
            CHECK_FALSE(outcome.deviceLost);
            CHECK_FALSE(outcome.newlyLost);
            const bool expectedLog = (i <= 3u || (i & (i - 1u)) == 0u);
            CHECK(outcome.shouldLog == expectedLog);
        }
        else if (i == 10u)
        {
            CHECK(outcome.deviceLost);
            CHECK(outcome.newlyLost);
            CHECK(outcome.shouldLog);
        }
        else
        {
            CHECK(outcome.deviceLost);
            CHECK_FALSE(outcome.newlyLost);
            CHECK_FALSE(outcome.shouldLog);
        }
    }
}

TEST_CASE("ShutdownSDLGpuRenderer clears queued render target releases when headless [render][sdl_gpu_device_health]")
{
    mu::ShutdownSDLGpuRenderer();
    CHECK(mu::PendingRenderTargetReleaseCount() == 0u);
    CHECK_FALSE(mu::GetRenderer().IsDeviceLost());

    mu::GetRenderer().ReleaseRenderTarget(0u);
    CHECK(mu::PendingRenderTargetReleaseCount() == 0u);

    mu::GetRenderer().ReleaseRenderTarget(101u);
    mu::GetRenderer().ReleaseRenderTarget(102u);
    CHECK(mu::PendingRenderTargetReleaseCount() == 2u);

    mu::GetRenderer().WaitForSwapchain();
    mu::GetRenderer().BeginFrame();
    mu::GetRenderer().EndFrame();
    CHECK_FALSE(mu::GetRenderer().IsDeviceLost());

    mu::ShutdownSDLGpuRenderer();
    CHECK(mu::PendingRenderTargetReleaseCount() == 0u);
    CHECK_FALSE(mu::GetRenderer().IsDeviceLost());
}
