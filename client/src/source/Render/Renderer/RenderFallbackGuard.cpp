#include "Render/Renderer/RenderFallbackGuard.h"

namespace Render::Renderer
{
std::uint32_t SanitizeTextureBindId(int textureId, std::uint32_t fallbackTextureId) noexcept
{
    if (textureId <= 0)
    {
        return fallbackTextureId;
    }
    return static_cast<std::uint32_t>(textureId);
}

bool ValidateTextureUploadDimensions(int width, int height, int maxExtent) noexcept
{
    return maxExtent > 0 && width > 0 && height > 0 && width <= maxExtent && height <= maxExtent;
}

ShaderFallbackDecision ResolveShaderPipelineFallback(bool shaderCompileOk, bool pipelineCreateOk,
                                                     bool hasFallbackPipeline) noexcept
{
    if (shaderCompileOk && pipelineCreateOk)
    {
        return {false, true};
    }

    if (hasFallbackPipeline)
    {
        return {true, true};
    }

    return {false, false};
}

std::array<std::uint8_t, 4> GenerateFallbackRgba1x1(std::uint8_t r, std::uint8_t g, std::uint8_t b,
                                                    std::uint8_t a) noexcept
{
    return {r, g, b, a};
}
} // namespace Render::Renderer
