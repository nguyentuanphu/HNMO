// <copyright file="I304ReviewFollowUpsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Security.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Regression tests for 1.0.9 i304 review follow-ups (#699 and #708).
/// </summary>
[TestFixture]
public class I304ReviewFollowUpsTests
{
    /// <summary>Verifies <see cref="NativeSecurityBridge.ProbeLibraryWithRequiredExports"/> skips stale candidates missing exports and loads the next valid candidate.</summary>
    [Test]
    public void NativeSecurityBridgeProbeSkipsStaleLibraryAndAcceptsValidNextCandidate()
    {
        var candidates = new[] { "stale.dll", "missing.dll", "valid.dll", "never-reached.dll" };
        var loadedHandles = new Dictionary<string, nint>
        {
            ["stale.dll"] = new nint(101),
            ["valid.dll"] = new nint(202),
            ["never-reached.dll"] = new nint(303),
        };
        var freed = new List<nint>();
        var probed = new List<string>();

        var handle = NativeSecurityBridge.ProbeLibraryWithRequiredExports(
            candidates,
            exists: p => p != "missing.dll",
            tryLoad: p =>
            {
                probed.Add(p);
                return loadedHandles.TryGetValue(p, out var h) ? h : 0;
            },
            free: freed.Add,
            hasRequiredExports: h => h == new nint(202),
            out var sawInvalid);

        Assert.Multiple(() =>
        {
            Assert.That(handle, Is.EqualTo(new nint(202)));
            Assert.That(sawInvalid, Is.True);
            Assert.That(freed, Is.EqualTo(new[] { new nint(101) }));
            Assert.That(probed, Is.EqualTo(new[] { "stale.dll", "valid.dll" }));
        });
    }

    /// <summary>Negative control: when all candidates are stale, probe frees each handle and flags <c>sawInvalidCandidate</c>.</summary>
    [Test]
    public void NativeSecurityBridgeProbeReturnsZeroWhenAllCandidatesMissingExports()
    {
        var freed = new List<nint>();
        var handle = NativeSecurityBridge.ProbeLibraryWithRequiredExports(
            ["old1.dll", "old2.dll"],
            exists: _ => true,
            tryLoad: p => p == "old1.dll" ? new nint(11) : new nint(22),
            free: freed.Add,
            hasRequiredExports: _ => false,
            out var sawInvalid);

        Assert.Multiple(() =>
        {
            Assert.That(handle, Is.EqualTo(nint.Zero));
            Assert.That(sawInvalid, Is.True);
            Assert.That(freed, Is.EqualTo(new[] { new nint(11), new nint(22) }));
        });
    }

    /// <summary>Verifies <see cref="NativeSecurityBridge.ProbeLibraryWithRequiredExports"/> frees the handle when <c>hasRequiredExports</c> throws.</summary>
    [Test]
    public void NativeSecurityBridgeProbeFreesHandleWhenExportCheckThrows()
    {
        var freed = new List<nint>();

        Assert.Throws<InvalidOperationException>(() =>
            NativeSecurityBridge.ProbeLibraryWithRequiredExports(
                ["broken.dll"],
                exists: _ => true,
                tryLoad: _ => new nint(77),
                free: freed.Add,
                hasRequiredExports: _ => throw new InvalidOperationException("export probe fault"),
                out _));

        Assert.That(freed, Is.EqualTo(new[] { new nint(77) }));
    }

    /// <summary>Verifies <see cref="NativeSecurityBridge.ProbeLibraryWithRequiredExports"/> validates all delegate and sequence arguments.</summary>
    [Test]
    public void NativeSecurityBridgeProbeValidatesArguments()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentNullException>(() => NativeSecurityBridge.ProbeLibraryWithRequiredExports(null!, _ => true, _ => 0, _ => { }, _ => true, out _));
            Assert.Throws<ArgumentNullException>(() => NativeSecurityBridge.ProbeLibraryWithRequiredExports([], null!, _ => 0, _ => { }, _ => true, out _));
            Assert.Throws<ArgumentNullException>(() => NativeSecurityBridge.ProbeLibraryWithRequiredExports([], _ => true, null!, _ => { }, _ => true, out _));
            Assert.Throws<ArgumentNullException>(() => NativeSecurityBridge.ProbeLibraryWithRequiredExports([], _ => true, _ => 0, null!, _ => true, out _));
            Assert.Throws<ArgumentNullException>(() => NativeSecurityBridge.ProbeLibraryWithRequiredExports([], _ => true, _ => 0, _ => { }, null!, out _));
        });
    }

    /// <summary>Verifies <see cref="NativeSecurityBridge"/> omits only the root base-directory probe when requested.</summary>
    [Test]
    public void NativeSecurityBridgeGetDefaultCandidatePathsCanExcludeBaseDirectory()
    {
        var method = typeof(NativeSecurityBridge).GetMethod(
            "GetDefaultCandidatePaths",
            BindingFlags.Static | BindingFlags.NonPublic,
            binder: null,
            types: [typeof(bool)],
            modifiers: null);
        Assert.That(method, Is.Not.Null);

        var all = (IReadOnlyList<string>)method!.Invoke(null, [true])!;
        var withoutBase = (IReadOnlyList<string>)method.Invoke(null, [false])!;

        Assert.Multiple(() =>
        {
            Assert.That(all.Count, Is.EqualTo(4));
            Assert.That(withoutBase.Count, Is.EqualTo(3));
            Assert.That(withoutBase, Does.Not.Contain(all[0]));
            Assert.That(withoutBase, Is.EqualTo(all.Skip(1)));
        });
    }

    /// <summary>Verifies <see cref="JewelBankPlugIn.IsAmbiguousCommitException"/> flags transport/timeout failures and not deterministic validation errors.</summary>
    [Test]
    public void JewelBankClassifiesAmbiguousCommitExceptionsAccurately()
    {
        Assert.Multiple(() =>
        {
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new TimeoutException()), Is.True);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new IOException("reset")), Is.True);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new InvalidOperationException("wrapped", new SocketException())), Is.True);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new OperationCanceledException("db command timeout")), Is.True);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new AggregateException(new InvalidOperationException("other"), new IOException("eof"))), Is.True);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new TestDbException("08006", isTransient: false)), Is.True);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new TestDbException("57P01", isTransient: false)), Is.True);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new TestDbException("57P02", isTransient: false)), Is.True);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new TestDbException("57P03", isTransient: false)), Is.True);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new TestDbException("57014", isTransient: false)), Is.True);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new TestDbException(null, isTransient: true)), Is.True);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new TestDbException("23505", isTransient: false)), Is.False);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new TestDbException("40001", isTransient: true)), Is.False);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new TestDbException("40P01", isTransient: true)), Is.False);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new TestDbException(null, isTransient: false)), Is.False);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new AggregateException(new InvalidOperationException("validation"))), Is.False);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(new InvalidOperationException("constraint violation")), Is.False);
            Assert.That(JewelBankPlugIn.IsAmbiguousCommitException(null), Is.False);
        });
    }

    /// <summary>Verifies <see cref="GameContext.ResumePeriodicTasks"/> clears <see cref="GameContext.ArePeriodicTasksStopped"/> after <see cref="GameContext.StopPeriodicTasks"/>.</summary>
    [Test]
    public void GameContextResumePeriodicTasksResetsStoppedFlagAfterStop()
    {
        var config = new GameConfiguration { RecoveryInterval = 60_000 };
        var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        using var context = new GameContext(
            config,
            new InMemoryPersistenceContextProvider(),
            Mock.Of<IMapInitializer>(),
            NullLoggerFactory.Instance,
            plugIns,
            Mock.Of<IDropGenerator>(),
            Mock.Of<IConfigurationChangeMediator>());

        Assert.That(context.ArePeriodicTasksStopped, Is.False);
        context.StopPeriodicTasks();
        Assert.That(context.ArePeriodicTasksStopped, Is.True);
        Assert.That(context.ShouldExecutePeriodicTasks, Is.False);

        context.ResumePeriodicTasks();
        Assert.Multiple(() =>
        {
            Assert.That(context.ArePeriodicTasksStopped, Is.False);
            Assert.That(context.ShouldExecutePeriodicTasks, Is.True);
        });

        context.StopPeriodicTasks();
        context.Dispose();
        Assert.DoesNotThrow(() => context.ResumePeriodicTasks());
        Assert.That(context.ArePeriodicTasksStopped, Is.True);
    }

    /// <summary>Verifies concurrent stop/resume calls racing disposal never clear <see cref="GameContext.ArePeriodicTasksStopped"/>.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task GameContextPeriodicTasksStayStoppedUnderConcurrentStopResumeAndDisposeAsync()
    {
        for (var iteration = 0; iteration < 25; iteration++)
        {
            var config = new GameConfiguration { RecoveryInterval = 60_000 };
            var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
            var context = new GameContext(
                config,
                new InMemoryPersistenceContextProvider(),
                Mock.Of<IMapInitializer>(),
                NullLoggerFactory.Instance,
                plugIns,
                Mock.Of<IDropGenerator>(),
                Mock.Of<IConfigurationChangeMediator>());

            using var start = new System.Threading.ManualResetEventSlim(false);
            var workers = new[]
            {
                Task.Run(() =>
                {
                    start.Wait();
                    for (var i = 0; i < 200; i++)
                    {
                        context.StopPeriodicTasks();
                    }
                }),
                Task.Run(() =>
                {
                    start.Wait();
                    for (var i = 0; i < 200; i++)
                    {
                        context.ResumePeriodicTasks();
                    }
                }),
                Task.Run(() =>
                {
                    start.Wait();
                    context.Dispose();
                }),
            };

            start.Set();
            await Task.WhenAll(workers).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(context.ArePeriodicTasksStopped, Is.True);
                Assert.That(context.ShouldExecutePeriodicTasks, Is.False);
            });
        }
    }

    private sealed class TestDbException(string? sqlState, bool isTransient) : DbException("simulated")
    {
        public override string? SqlState => sqlState;

        public override bool IsTransient => isTransient;
    }
}
