// <copyright file="StrategyAndDispatchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns.Tests
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Runtime.InteropServices;
    using System.Threading.Tasks;

    [TestFixture]
    public class StrategyAndDispatchTests
    {
        [PlugInPoint("Broadcast Test", "Test broadcast point.")]
        [Guid("30000000-0000-0000-0000-000000000001")]
        public interface IBroadcastPoint
        {
            void Notify(List<string> log, CancelEventArgs cancel);
        }

        [PlugInPoint("Async Broadcast Test", "Test async broadcast point.")]
        [Guid("30000000-0000-0000-0000-000000000002")]
        public interface IAsyncBroadcastPoint
        {
            Task NotifyAsync(List<string> log);

            ValueTask NotifyValueTaskAsync(List<string> log);
        }

        [PlugInPoint("Two Cancel Params", "Only first CancelEventArgs is honored.")]
        [Guid("30000000-0000-0000-0000-000000000003")]
        public interface ITwoCancelPoint
        {
            void Check(CancelEventArgs first, CancelEventArgs second, List<string> log);
        }

        [PlugInPoint("Strategy Test", "Test strategy point.")]
        [Guid("30000000-0000-0000-0000-000000000004")]
        public interface ITestStrategy : IStrategyPlugIn<string>
        {
        }

        [PlugInPoint("Multi A", "Multi-interface point A.")]
        [Guid("30000000-0000-0000-0000-000000000005")]
        public interface IPointA
        {
            void Ping();
        }

        [PlugInPoint("Multi B", "Multi-interface point B.")]
        [Guid("30000000-0000-0000-0000-000000000006")]
        public interface IPointB
        {
            void Pong();
        }

        public interface INoPlugInPointAttribute
        {
            void Run();
        }

        [PlugInPoint("Bad Return", "Unsupported return type.")]
        public interface IBadReturnPoint
        {
            bool UnsupportedMethod();
        }

        [PlugInPoint("Generic Method", "Unsupported generic method.")]
        public interface IGenericMethodPoint
        {
            void Run<T>(T value);
        }

        [PlugInPoint("ByRef Param", "Unsupported by-ref parameter.")]
        public interface IByRefParamPoint
        {
            void Run(ref int value);
        }

        [Test]
        public void BD001_BroadcastDispatch_InvokesActivePlugInsInOrderAndSkipsInactive()
        {
            var manager = CreateManager(out _);
            var p0 = new RecordingBroadcastPlugIn0();
            var p1 = new RecordingBroadcastPlugIn1();
            var p2 = new RecordingBroadcastPlugIn2();
            manager.RegisterPlugInAtPlugInPoint<IBroadcastPoint>(p0);
            manager.RegisterPlugInAtPlugInPoint<IBroadcastPoint>(p1);
            manager.RegisterPlugInAtPlugInPoint<IBroadcastPoint>(p2);
            manager.DeactivatePlugIn(p0.GetType());

            var log = new List<string>();
            var proxy = manager.GetPlugInPoint<IBroadcastPoint>()!;
            Assert.That(proxy.GetType().Name, Does.EndWith(typeof(IBroadcastPoint).GUID.ToString("N")));

            proxy.Notify(log, new CancelEventArgs());

            Assert.That(log, Is.EqualTo(new[] { "P1", "P2" }));
        }

        [Test]
        public void BD002_BroadcastDispatch_HonorsFirstCancelEventArgsOnly()
        {
            var manager = CreateManager(out _);
            manager.RegisterPlugInAtPlugInPoint<IBroadcastPoint>(new CancellingBroadcastPlugIn());
            manager.RegisterPlugInAtPlugInPoint<IBroadcastPoint>(new RecordingBroadcastPlugIn2());

            var log = new List<string>();
            var cancel = new CancelEventArgs();
            manager.GetPlugInPoint<IBroadcastPoint>()!.Notify(log, cancel);

            Assert.That(cancel.Cancel, Is.True);
            Assert.That(log, Is.EqualTo(new[] { "CANCEL" }));

            var twoCancelManager = CreateManager(out _);
            twoCancelManager.RegisterPlugInAtPlugInPoint<ITwoCancelPoint>(new SecondCancelSetter());
            twoCancelManager.RegisterPlugInAtPlugInPoint<ITwoCancelPoint>(new SecondCancelObserver());

            var secondLog = new List<string>();
            twoCancelManager.GetPlugInPoint<ITwoCancelPoint>()!.Check(new CancelEventArgs(), new CancelEventArgs(), secondLog);
            Assert.That(secondLog, Is.EqualTo(new[] { "FIRST", "SECOND" }));
        }

        [Test]
        public void BD003_BroadcastDispatch_IsolatesSyncExceptionsAndLogsUnwrappedError()
        {
            var manager = CreateManager(out var loggerFactory);
            manager.RegisterPlugInAtPlugInPoint<IBroadcastPoint>(new ThrowingSyncPlugIn());
            manager.RegisterPlugInAtPlugInPoint<IBroadcastPoint>(new RecordingBroadcastPlugIn2());

            var log = new List<string>();
            Assert.DoesNotThrow(() => manager.GetPlugInPoint<IBroadcastPoint>()!.Notify(log, new CancelEventArgs()));

            Assert.That(log, Is.EqualTo(new[] { "THROW", "P2" }));
            Assert.That(loggerFactory.Provider.HasErrorContaining(nameof(ThrowingSyncPlugIn)), Is.True);
            Assert.That(loggerFactory.Provider.Entries, Has.Some.Matches<RecordingLoggerProvider.LogEntry>(
                e => e.Exception is InvalidOperationException));
        }

        [Test]
        public async Task BD004_BroadcastDispatch_IsolatesTaskAndValueTaskExceptionsAsync()
        {
            var manager = CreateManager(out var loggerFactory);
            manager.RegisterPlugInAtPlugInPoint<IAsyncBroadcastPoint>(new FaultingAsyncPlugIn());
            manager.RegisterPlugInAtPlugInPoint<IAsyncBroadcastPoint>(new HealthyAsyncPlugIn());

            var taskLog = new List<string>();
            await manager.GetPlugInPoint<IAsyncBroadcastPoint>()!.NotifyAsync(taskLog);
            Assert.That(taskLog, Is.EqualTo(new[] { "FAULT_TASK", "HEALTHY_TASK" }));

            var valueTaskLog = new List<string>();
            await manager.GetPlugInPoint<IAsyncBroadcastPoint>()!.NotifyValueTaskAsync(valueTaskLog);
            Assert.That(valueTaskLog, Is.EqualTo(new[] { "FAULT_VT", "HEALTHY_VT" }));

            Assert.That(loggerFactory.Provider.HasErrorContaining(nameof(FaultingAsyncPlugIn)), Is.True);
        }

        [Test]
        public void BD005_BroadcastDispatch_SnapshotsActivePlugInsForSafeReentrancy()
        {
            var manager = CreateManager(out _);
            var reentrant = new DeactivatingBroadcastPlugIn(manager, typeof(RecordingBroadcastPlugIn2));
            var sibling = new RecordingBroadcastPlugIn2();
            manager.RegisterPlugInAtPlugInPoint<IBroadcastPoint>(reentrant);
            manager.RegisterPlugInAtPlugInPoint<IBroadcastPoint>(sibling);

            var firstPass = new List<string>();
            manager.GetPlugInPoint<IBroadcastPoint>()!.Notify(firstPass, new CancelEventArgs());
            Assert.That(firstPass, Is.EqualTo(new[] { "REENTRANT", "P2" }));

            var secondPass = new List<string>();
            manager.GetPlugInPoint<IBroadcastPoint>()!.Notify(secondPass, new CancelEventArgs());
            Assert.That(secondPass, Is.EqualTo(new[] { "REENTRANT" }));
        }

        [Test]
        public void BD006_BroadcastProxyEmitter_RejectsUnsupportedInterfaces()
        {
            Assert.Throws<ArgumentException>(() => BroadcastProxyEmitter.GetOrCreateProxyType(typeof(RecordingBroadcastPlugIn1)));
            Assert.Throws<ArgumentException>(() => BroadcastProxyEmitter.GetOrCreateProxyType(typeof(INoPlugInPointAttribute)));
            Assert.Throws<ArgumentException>(() => BroadcastProxyEmitter.GetOrCreateProxyType(typeof(IBadReturnPoint)));
            Assert.Throws<ArgumentException>(() => BroadcastProxyEmitter.GetOrCreateProxyType(typeof(IGenericMethodPoint)));
            Assert.Throws<ArgumentException>(() => BroadcastProxyEmitter.GetOrCreateProxyType(typeof(IByRefParamPoint)));
        }

        [Test]
        public void ST001_To_ST004_StrategyProvider_MatchesFirstActiveWinsAndNoFallback()
        {
            var manager = CreateManager(out var loggerFactory);
            Assert.That(manager.GetStrategyProvider<string, ITestStrategy>(), Is.Null);

            var first = new StrategyOne();
            var dup = new StrategyDup();
            manager.RegisterPlugInAtPlugInPoint<ITestStrategy>(first);

            Assert.That(manager.GetPlugInPoint<ITestStrategy>(), Is.Null);
            Assert.That(manager.GetStrategy<ITestStrategy>("/dup"), Is.SameAs(first));

            manager.RegisterPlugInAtPlugInPoint<ITestStrategy>(dup);
            Assert.That(manager.GetStrategy<string, ITestStrategy>("/dup"), Is.SameAs(first));
            Assert.That(loggerFactory.Provider.HasWarningContaining("/dup"), Is.True);

            manager.DeactivatePlugIn<StrategyOne>();
            Assert.That(manager.GetStrategy<ITestStrategy>("/dup"), Is.Null);
            Assert.That(manager.GetStrategyProvider<string, ITestStrategy>()!.AvailableStrategies, Is.Empty);
        }

        [Test]
        public async Task EV001_EventExtensions_SafeInvokeAsync_RunsSequentiallyAsync()
        {
            var order = new List<int>();
            AsyncEventHandler? handler = null;
            await handler.SafeInvokeAsync();

            handler += async () =>
            {
                await Task.Delay(30);
                order.Add(1);
            };
            handler += () =>
            {
                order.Add(10);
                return ValueTask.CompletedTask;
            };

            await handler.SafeInvokeAsync();
            Assert.That(order, Is.EqualTo(new[] { 1, 10 }));
        }

        [Test]
        public void EV002_EventExtensions_SafeInvokeAsync_RethrowsSingleExceptionAfterAllRun()
        {
            var secondRan = false;
            AsyncEventHandler handler = () => throw new InvalidOperationException("first");
            handler += () =>
            {
                secondRan = true;
                return ValueTask.CompletedTask;
            };

            var ex = Assert.ThrowsAsync<InvalidOperationException>(async () => await handler.SafeInvokeAsync());
            Assert.That(secondRan, Is.True);
            Assert.That(ex!.Message, Is.EqualTo("first"));
        }

        [Test]
        public void EV003_EventExtensions_SafeInvokeAsync_AggregatesMultipleExceptionsInOrder()
        {
            AsyncEventHandler<int> handler = _ => throw new InvalidOperationException("first");
            handler += async _ =>
            {
                await Task.Yield();
                throw new ArgumentException("second");
            };

            var ex = Assert.ThrowsAsync<AggregateException>(async () => await handler.SafeInvokeAsync(7));
            Assert.That(ex!.InnerExceptions, Has.Count.EqualTo(2));
            Assert.That(ex.InnerExceptions[0].Message, Is.EqualTo("first"));
            Assert.That(ex.InnerExceptions[1].Message, Is.EqualTo("second"));
        }

        [Test]
        public void MI001_MultiInterfaceRegistration_SharesSingleInstanceAcrossPlugInPoints()
        {
            var manager = CreateManager(out _);
            var registration = new PlugInRegistration(
                typeof(DualPointPlugIn),
                m =>
                {
                    m.RegisterPlugIn<IPointA, DualPointPlugIn>();
                    m.RegisterPlugIn<IPointB, DualPointPlugIn>();
                });

            var method = typeof(PlugInManager).GetMethod("RegisterPlugIns", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            method.Invoke(manager, new object[] { new[] { registration } });

            var a = System.Linq.Enumerable.Single(manager.GetActivePlugInsOf<IPointA>());
            var b = System.Linq.Enumerable.Single(manager.GetActivePlugInsOf<IPointB>());
            Assert.That(a, Is.SameAs(b));
        }

        [Test]
        public void PlugInProxyRegistry_And_InvalidPlugInProxyException_WorkAsContracted()
        {
            var manager = CreateManager(out _);
            var customContainer = new ManualBroadcastContainer(manager, new RecordingLoggerFactory());
            PlugInProxyRegistry.Register<IPointA>(_ => customContainer);

            manager.RegisterPlugInAtPlugInPoint<IPointA>(new DualPointPlugIn());
            Assert.That(customContainer.ActivePlugIns, Has.Exactly(1).Items);

            var field = typeof(PlugInManager).GetField("_plugInPoints", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var points = (Dictionary<Type, object>)field.GetValue(manager)!;
            points[typeof(IPointB)] = new object();

            var ex = Assert.Throws<PlugInManager.InvalidPlugInProxyException>(() =>
                manager.RegisterPlugInAtPlugInPoint<IPointB>(new DualPointPlugIn()));
            Assert.That(ex!.Type, Is.EqualTo(typeof(object)));
            Assert.That(ex.ExpectedType, Is.EqualTo(typeof(IPlugInContainer<IPointB>)));
        }

        private static PlugInManager CreateManager(out RecordingLoggerFactory loggerFactory)
        {
            loggerFactory = new RecordingLoggerFactory();
            return new PlugInManager(null, loggerFactory, EmptyServiceProvider.Instance, null);
        }

        private sealed class ManualBroadcastContainer : PlugInContainerBase<IPointA>
        {
            public ManualBroadcastContainer(PlugInManager manager, Microsoft.Extensions.Logging.ILoggerFactory loggerFactory)
                : base(manager, loggerFactory)
            {
            }
        }

        [Guid("31000000-0000-0000-0000-000000000000")]
        private sealed class RecordingBroadcastPlugIn0 : IBroadcastPoint
        {
            public void Notify(List<string> log, CancelEventArgs cancel) => log.Add("P0");
        }

        [Guid("31000000-0000-0000-0000-000000000001")]
        private sealed class RecordingBroadcastPlugIn1 : IBroadcastPoint
        {
            public void Notify(List<string> log, CancelEventArgs cancel) => log.Add("P1");
        }

        [Guid("31000000-0000-0000-0000-000000000002")]
        private sealed class RecordingBroadcastPlugIn2 : IBroadcastPoint
        {
            public void Notify(List<string> log, CancelEventArgs cancel) => log.Add("P2");
        }

        [Guid("31000000-0000-0000-0000-000000000003")]
        private sealed class CancellingBroadcastPlugIn : IBroadcastPoint
        {
            public void Notify(List<string> log, CancelEventArgs cancel)
            {
                log.Add("CANCEL");
                cancel.Cancel = true;
            }
        }

        [Guid("31000000-0000-0000-0000-000000000004")]
        private sealed class ThrowingSyncPlugIn : IBroadcastPoint
        {
            public void Notify(List<string> log, CancelEventArgs cancel)
            {
                log.Add("THROW");
                throw new InvalidOperationException("boom");
            }
        }

        [Guid("31000000-0000-0000-0000-000000000005")]
        private sealed class DeactivatingBroadcastPlugIn : IBroadcastPoint
        {
            private readonly PlugInManager _manager;
            private readonly Type _target;

            public DeactivatingBroadcastPlugIn(PlugInManager manager, Type target)
            {
                this._manager = manager;
                this._target = target;
            }

            public void Notify(List<string> log, CancelEventArgs cancel)
            {
                log.Add("REENTRANT");
                this._manager.DeactivatePlugIn(this._target);
            }
        }

        [Guid("31000000-0000-0000-0000-000000000006")]
        private sealed class FaultingAsyncPlugIn : IAsyncBroadcastPoint
        {
            public async Task NotifyAsync(List<string> log)
            {
                log.Add("FAULT_TASK");
                await Task.Yield();
                throw new InvalidOperationException("task fault");
            }

            public async ValueTask NotifyValueTaskAsync(List<string> log)
            {
                log.Add("FAULT_VT");
                await Task.Yield();
                throw new InvalidOperationException("valuetask fault");
            }
        }

        [Guid("31000000-0000-0000-0000-000000000007")]
        private sealed class HealthyAsyncPlugIn : IAsyncBroadcastPoint
        {
            public Task NotifyAsync(List<string> log)
            {
                log.Add("HEALTHY_TASK");
                return Task.CompletedTask;
            }

            public ValueTask NotifyValueTaskAsync(List<string> log)
            {
                log.Add("HEALTHY_VT");
                return ValueTask.CompletedTask;
            }
        }

        [Guid("31000000-0000-0000-0000-000000000008")]
        private sealed class SecondCancelSetter : ITwoCancelPoint
        {
            public void Check(CancelEventArgs first, CancelEventArgs second, List<string> log)
            {
                log.Add("FIRST");
                second.Cancel = true;
            }
        }

        [Guid("31000000-0000-0000-0000-000000000009")]
        private sealed class SecondCancelObserver : ITwoCancelPoint
        {
            public void Check(CancelEventArgs first, CancelEventArgs second, List<string> log) => log.Add("SECOND");
        }

        [Guid("31000000-0000-0000-0000-000000000010")]
        private sealed class StrategyOne : ITestStrategy
        {
            public string Key => "/dup";
        }

        [Guid("31000000-0000-0000-0000-000000000011")]
        private sealed class StrategyDup : ITestStrategy
        {
            public string Key => "/dup";
        }

        [Guid("31000000-0000-0000-0000-000000000012")]
        private sealed class DualPointPlugIn : IPointA, IPointB
        {
            public void Ping()
            {
            }

            public void Pong()
            {
            }
        }
    }
}
