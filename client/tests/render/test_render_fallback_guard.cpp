#include <doctest/doctest.h>

#include "Render/Renderer/RenderFallbackGuard.h"

using Render::Renderer::GenerateFallbackRgba1x1;
using Render::Renderer::ResolveShaderPipelineFallback;
using Render::Renderer::SanitizeTextureBindId;
using Render::Renderer::ValidateTextureUploadDimensions;

TEST_CASE("RenderFallbackGuard sanitizes negative and zero texture bind IDs")
{
    CHECK(SanitizeTextureBindId(-1, 7u) == 7u);
    CHECK(SanitizeTextureBindId(0, 7u) == 7u);
    CHECK(SanitizeTextureBindId(42, 7u) == 42u);
}

TEST_CASE("RenderFallbackGuard validates texture upload dimensions against zero, negative, and max extent")
{
    CHECK_FALSE(ValidateTextureUploadDimensions(0, 64));
    CHECK_FALSE(ValidateTextureUploadDimensions(64, 0));
    CHECK_FALSE(ValidateTextureUploadDimensions(-16, 64));
    CHECK_FALSE(ValidateTextureUploadDimensions(16384, 64, 8192));
    CHECK(ValidateTextureUploadDimensions(1024, 1024, 8192));
}

TEST_CASE("RenderFallbackGuard resolves shader/pipeline fallback cleanly")
{
    const auto primary = ResolveShaderPipelineFallback(true, true, true);
    CHECK_FALSE(primary.useFallback);
    CHECK(primary.canDraw);

    const auto fallback = ResolveShaderPipelineFallback(false, false, true);
    CHECK(fallback.useFallback);
    CHECK(fallback.canDraw);

    const auto skip = ResolveShaderPipelineFallback(true, false, false);
    CHECK_FALSE(skip.useFallback);
    CHECK_FALSE(skip.canDraw);
}

TEST_CASE("RenderFallbackGuard provides non-null 1x1 RGBA fallback pixels")
{
    const auto white = GenerateFallbackRgba1x1();
    CHECK(white[0] == 255);
    CHECK(white[1] == 255);
    CHECK(white[2] == 255);
    CHECK(white[3] == 255);
}
