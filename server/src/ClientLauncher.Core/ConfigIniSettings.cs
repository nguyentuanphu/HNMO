// <copyright file="ConfigIniSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Player graphics, audio, and locale preferences synchronized with C++ <c>config.ini</c>.
/// </summary>
public sealed class ConfigIniSettings
{
    /// <summary>Gets or sets the client window width in pixels.</summary>
    public int Width { get; set; } = 1280;

    /// <summary>Gets or sets the client window height in pixels.</summary>
    public int Height { get; set; } = 720;

    /// <summary>Gets or sets a value indicating whether the game launches in windowed mode.</summary>
    public bool Windowed { get; set; } = true;

    /// <summary>Gets or sets the color depth in bits per pixel (<c>16</c> or <c>32</c>).</summary>
    public int ColorDepth { get; set; } = 32;

    /// <summary>Gets or sets sound effects volume (<c>0..10</c> matching C++ <c>SoundVolume</c>).</summary>
    public int SoundVolume { get; set; } = 10;

    /// <summary>Gets or sets background music volume (<c>0..10</c> matching C++ <c>MusicVolume</c>).</summary>
    public int MusicVolume { get; set; } = 10;

    /// <summary>Gets or sets the UI locale (<c>en</c> or <c>vi</c>).</summary>
    public string Locale { get; set; } = "en";

    /// <summary>Gets or sets a value indicating whether enhanced lighting is enabled.</summary>
    public bool EnhancedLighting { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether dynamic point lights are enabled.</summary>
    public bool DynamicLights { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether post-processing shaders are enabled.</summary>
    public bool PostProcessing { get; set; } = true;

    /// <summary>
    /// Computes the matching <see cref="GraphicsQualityPreset"/> from the current <c>[Render]</c> toggles.
    /// </summary>
    /// <returns>The derived quality preset.</returns>
    public GraphicsQualityPreset GetQualityPreset()
    {
        if (this.EnhancedLighting && this.DynamicLights && this.PostProcessing)
        {
            return GraphicsQualityPreset.High;
        }

        if (!this.EnhancedLighting && !this.DynamicLights && !this.PostProcessing)
        {
            return GraphicsQualityPreset.Low;
        }

        return GraphicsQualityPreset.Medium;
    }

    /// <summary>
    /// Applies a <see cref="GraphicsQualityPreset"/> to the <c>[Render]</c> toggles.
    /// </summary>
    /// <param name="preset">Target preset.</param>
    public void ApplyQualityPreset(GraphicsQualityPreset preset)
    {
        switch (preset)
        {
            case GraphicsQualityPreset.Low:
                this.EnhancedLighting = false;
                this.DynamicLights = false;
                this.PostProcessing = false;
                break;
            case GraphicsQualityPreset.Medium:
                this.EnhancedLighting = true;
                this.DynamicLights = true;
                this.PostProcessing = false;
                break;
            default:
                this.EnhancedLighting = true;
                this.DynamicLights = true;
                this.PostProcessing = true;
                break;
        }
    }
}
