// <copyright file="GracefulShutdownDrainPlanner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>Ordered shutdown phase (<c>HVR-110-SHUTDOWN-DRAIN</c>).</summary>
public enum ShutdownDrainPhase
{
    /// <summary>Block new player logins while existing players save.</summary>
    BlockNewLogins = 0,

    /// <summary>Broadcast EN/VI countdown notices (5m / 1m / 30s / 10s).</summary>
    BroadcastCountdown = 1,

    /// <summary>Wait for character/vault save-flush completion up to bounded timeout.</summary>
    WaitSaveFlush = 2,

    /// <summary>Stop GameServer processes (or force-terminate on hung-realm timeout).</summary>
    StopGameServers = 3,

    /// <summary>Stop ConnectServer processes.</summary>
    StopConnectServers = 4,

    /// <summary>Stop PostgreSQL cleanly last.</summary>
    StopPostgreSql = 5,
}

/// <summary>Localized countdown notice emitted during graceful drain.</summary>
public sealed record ShutdownCountdownNotice(
    int SecondsRemaining,
    string MessageEn,
    string MessageVi);

/// <summary>Single ordered step in a shutdown drain execution plan.</summary>
public sealed record ShutdownDrainStep(
    ShutdownDrainPhase Phase,
    bool ForceTerminateOnTimeout,
    TimeSpan Timeout,
    string DescriptionEn,
    string DescriptionVi);

/// <summary>Complete deterministic shutdown drain plan.</summary>
public sealed record GracefulShutdownDrainPlan(
    bool IsEmergencyStop,
    IReadOnlyList<ShutdownCountdownNotice> Notices,
    IReadOnlyList<ShutdownDrainStep> Steps);

/// <summary>
/// Deterministic multi-realm shutdown &amp; save-flush ordering planner:
/// <c>Block new logins -&gt; EN/VI countdown notices (5m/1m/30s/10s) -&gt; Save-flush wait -&gt; Stop GameServers -&gt; Stop ConnectServers -&gt; Stop PostgreSQL</c>,
/// with bounded force-timeout fallback so a hung realm never blocks host shutdown indefinitely.
/// </summary>
public static class GracefulShutdownDrainPlanner
{
    private static readonly int[] DefaultCountdownSeconds = [300, 60, 30, 10];

    /// <summary>Builds a deterministic shutdown drain plan for <paramref name="runningRealms"/>.</summary>
    public static GracefulShutdownDrainPlan BuildPlan(
        IReadOnlyList<string> runningRealms,
        bool emergencyStop = false,
        TimeSpan? saveFlushTimeout = null,
        TimeSpan? realmStopTimeout = null,
        bool simulateHungRealm = false)
    {
        ArgumentNullException.ThrowIfNull(runningRealms);

        var flushWait = saveFlushTimeout ?? TimeSpan.FromSeconds(15);
        var stopWait = realmStopTimeout ?? TimeSpan.FromSeconds(20);
        if (flushWait <= TimeSpan.Zero)
        {
            flushWait = TimeSpan.FromSeconds(1);
        }

        if (stopWait <= TimeSpan.Zero)
        {
            stopWait = TimeSpan.FromSeconds(1);
        }

        var notices = new List<ShutdownCountdownNotice>();
        if (!emergencyStop && runningRealms.Count > 0)
        {
            foreach (var sec in DefaultCountdownSeconds)
            {
                var labelEn = sec >= 60 ? $"{sec / 60}m" : $"{sec}s";
                var labelVi = sec >= 60 ? $"{sec / 60} phút" : $"{sec} giây";
                notices.Add(new ShutdownCountdownNotice(
                    sec,
                    string.Create(CultureInfo.InvariantCulture, $"Server maintenance shutdown in {labelEn}. Please move to a safe zone."),
                    string.Create(CultureInfo.InvariantCulture, $"Máy chủ sẽ bảo trì sau {labelVi}. Vui lòng di chuyển về khu vực an toàn.")));
            }
        }

        var steps = new List<ShutdownDrainStep>
        {
            new(
                ShutdownDrainPhase.BlockNewLogins,
                ForceTerminateOnTimeout: false,
                Timeout: TimeSpan.FromSeconds(2),
                "Block new logins across all realms.",
                "Chặn đăng nhập mới trên tất cả các season."),
        };

        if (!emergencyStop)
        {
            steps.Add(new ShutdownDrainStep(
                ShutdownDrainPhase.BroadcastCountdown,
                ForceTerminateOnTimeout: false,
                Timeout: TimeSpan.FromSeconds(5),
                "Broadcast EN/VI countdown notices (5m/1m/30s/10s).",
                "Gửi thông báo đếm ngược EN/VI (5 phút/1 phút/30 giây/10 giây)."));

            steps.Add(new ShutdownDrainStep(
                ShutdownDrainPhase.WaitSaveFlush,
                ForceTerminateOnTimeout: false,
                Timeout: flushWait,
                "Wait for character and vault save-flush completion.",
                "Chờ hoàn tất lưu dữ liệu nhân vật và rương đồ."));
        }

        steps.Add(new ShutdownDrainStep(
            ShutdownDrainPhase.StopGameServers,
            ForceTerminateOnTimeout: true,
            Timeout: stopWait,
            simulateHungRealm
                ? "Stop GameServers; hung realm exceeded timeout and will be force-terminated."
                : "Stop all GameServer processes gracefully (with force-timeout fallback).",
            simulateHungRealm
                ? "Dừng GameServer; season bị treo quá thời gian chờ sẽ bị buộc dừng."
                : "Dừng các tiến trình GameServer (có tự động buộc dừng nếu bị treo)."));

        steps.Add(new ShutdownDrainStep(
            ShutdownDrainPhase.StopConnectServers,
            ForceTerminateOnTimeout: true,
            Timeout: TimeSpan.FromSeconds(10),
            "Stop ConnectServer processes.",
            "Dừng các tiến trình ConnectServer."));

        steps.Add(new ShutdownDrainStep(
            ShutdownDrainPhase.StopPostgreSql,
            ForceTerminateOnTimeout: false,
            Timeout: TimeSpan.FromSeconds(20),
            "Stop PostgreSQL cleanly after all game processes exit.",
            "Dừng PostgreSQL an toàn sau khi các tiến trình game đã thoát."));

        return new GracefulShutdownDrainPlan(emergencyStop, notices, steps);
    }
}
