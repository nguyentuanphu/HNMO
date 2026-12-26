// <copyright file="HelperProcessResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Result of running a short-lived helper process with concurrent stdout/stderr capture and a bounded timeout.
/// </summary>
/// <param name="TimedOut"><c>true</c> if the process exceeded its timeout and was terminated.</param>
/// <param name="ExitCode">Process exit code when it exited before timeout; otherwise <c>null</c>.</param>
/// <param name="StandardOutput">Captured standard output text.</param>
/// <param name="StandardError">Captured standard error text.</param>
public sealed record HelperProcessResult(
    bool TimedOut,
    int? ExitCode,
    string StandardOutput,
    string StandardError);
