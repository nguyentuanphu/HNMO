// <copyright file="MacGpuSupport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using System.Runtime.InteropServices;

/// <summary>
/// Result of checking whether this Mac's graphics chip satisfies SDL_GPU Metal requirements.
/// </summary>
public enum MacGpuCheckResult
{
    /// <summary>The system GPU supports the Metal family required by the installed game.</summary>
    Supported,

    /// <summary>The system GPU is too old for SDL_GPU Metal (neither Apple2 nor Mac2 family).</summary>
    TooOld,

    /// <summary>The capability check itself failed; callers should proceed and let the game start as usual.</summary>
    CheckFailed,
}

/// <summary>
/// Queries macOS Metal GPU family support directly (<c>MTLGPUFamilyApple2</c> / <c>MTLGPUFamilyMac2</c>),
/// matching SDL3's <c>SDL_GPU Metal</c> requirement without maintaining a hardcoded Mac model list.
/// </summary>
public static class MacGpuSupport
{
    private const long MtlGpuFamilyApple2 = 1002;
    private const long MtlGpuFamilyMac2 = 2002;

    /// <summary>
    /// Checks whether the default Metal device meets the game's requirement.
    /// Returns <see cref="MacGpuCheckResult.CheckFailed"/> if the query cannot run or throws.
    /// </summary>
    /// <param name="probeOverride">
    /// Optional test seam returning <see langword="true"/> (supported), <see langword="false"/> (too old),
    /// or <see langword="null"/> (check failed).
    /// </param>
    /// <returns>The <see cref="MacGpuCheckResult"/> classification.</returns>
    public static MacGpuCheckResult Check(Func<bool?>? probeOverride = null)
    {
        try
        {
            var result = probeOverride is not null ? probeOverride() : ProbeMetalNative();
            return result switch
            {
                true => MacGpuCheckResult.Supported,
                false => MacGpuCheckResult.TooOld,
                null => MacGpuCheckResult.CheckFailed,
            };
        }
        catch (Exception)
        {
            return MacGpuCheckResult.CheckFailed;
        }
    }

    private static bool? ProbeMetalNative()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }

        var device = MTLCreateSystemDefaultDevice();
        if (device == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var respondsSel = sel_registerName("respondsToSelector:");
            var supportsFamilySel = sel_registerName("supportsFamily:");
            if (!objc_msgSend_bool_IntPtr(device, respondsSel, supportsFamilySel))
            {
                return null;
            }

            var hasMac2 = objc_msgSend_bool_Long(device, supportsFamilySel, MtlGpuFamilyMac2);
            var hasApple2 = objc_msgSend_bool_Long(device, supportsFamilySel, MtlGpuFamilyApple2);
            return hasMac2 || hasApple2;
        }
        finally
        {
            objc_msgSend_void(device, sel_registerName("release"));
        }
    }

    [DllImport("/System/Library/Frameworks/Metal.framework/Metal")]
    private static extern IntPtr MTLCreateSystemDefaultDevice();

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern IntPtr sel_registerName(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool objc_msgSend_bool_IntPtr(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool objc_msgSend_bool_Long(IntPtr receiver, IntPtr selector, long arg);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_void(IntPtr receiver, IntPtr selector);
}
