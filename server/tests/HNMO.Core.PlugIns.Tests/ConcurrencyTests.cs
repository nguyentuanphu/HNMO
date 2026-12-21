// <copyright file="ConcurrencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns.Tests
{
    using System;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Text.Json.Serialization;
    using System.Threading;
    using System.Threading.Tasks;

    [TestFixture]
    public class ConcurrencyTests
    {
        [PlugInPoint("Concurrent Broadcast", "Stress test point.")]
        [Guid("50000000-0000-0000-0000-000000000001")]
        public interface IConcurrentBroadcast
        {
            void Tick();
        }

        [Test]
        public void JsonConverterRegistry_SupportsConcurrentReadWriteAndClear()
        {
            JsonConverterRegistry.ClearConverters();
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));

            var writers = Enumerable.Range(0, 2).Select(writerIndex => Task.Run(() =>
            {
                _ = writerIndex;
                while (!cts.IsCancellationRequested)
                {
                    JsonConverterRegistry.RegisterConverter(new JsonStringEnumConverter());
                    if (JsonConverterRegistry.Converters.Count > 16)
                    {
                        JsonConverterRegistry.ClearConverters();
                    }
                }
            }));

            var readers = Enumerable.Range(0, 4).Select(readerIndex => Task.Run(() =>
            {
                _ = readerIndex;
                while (!cts.IsCancellationRequested)
                {
                    var snapshot = JsonConverterRegistry.Converters;
                    for (var i = 0; i < snapshot.Count; i++)
                    {
                        _ = snapshot[i];
                    }

                    _ = JsonConverterRegistry.Version;
                }
            }));

            Assert.DoesNotThrow(() => Task.WaitAll(writers.Concat(readers).ToArray()));
            JsonConverterRegistry.ClearConverters();
        }

        [Test]
        public void PlugInManager_SupportsConcurrentLifecycleLookupAndBroadcast()
        {
            var manager = new PlugInManager(null, new RecordingLoggerFactory(), EmptyServiceProvider.Instance, null);
            manager.RegisterPlugInAtPlugInPoint<IConcurrentBroadcast>(new ConcurrentPlugInA());
            manager.RegisterPlugInAtPlugInPoint<IConcurrentBroadcast>(new ConcurrentPlugInB());
            var proxy = manager.GetPlugInPoint<IConcurrentBroadcast>()!;

            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
            var tasks = new[]
            {
                Task.Run(() =>
                {
                    while (!cts.IsCancellationRequested)
                    {
                        manager.DeactivatePlugIn<ConcurrentPlugInA>();
                        manager.ActivatePlugIn<ConcurrentPlugInA>();
                    }
                }),
                Task.Run(() =>
                {
                    while (!cts.IsCancellationRequested)
                    {
                        proxy.Tick();
                        _ = manager.GetActivePlugInsOf<IConcurrentBroadcast>().Count();
                        _ = manager.GetPlugInPoint<IConcurrentBroadcast>();
                    }
                }),
                Task.Run(() =>
                {
                    while (!cts.IsCancellationRequested)
                    {
                        _ = manager.IsPlugInActive(typeof(ConcurrentPlugInA));
                        _ = manager.GetKnownPlugInsOf<IConcurrentBroadcast>().Count();
                        manager.ConfigurePlugIn(typeof(ConcurrentPlugInA), new PlugInConfiguration { TypeId = typeof(ConcurrentPlugInA).GUID });
                    }
                }),
            };

            Assert.DoesNotThrow(() => Task.WaitAll(tasks));
        }

        [Test]
        public void PlugInManager_Q7_EventSubscriberCanReenterSameThreadWithoutDeadlock()
        {
            var manager = new PlugInManager(null, new RecordingLoggerFactory(), EmptyServiceProvider.Instance, null);
            manager.RegisterPlugInAtPlugInPoint<IConcurrentBroadcast>(new ConcurrentPlugInA());
            manager.DeactivatePlugIn<ConcurrentPlugInA>();

            var observedActiveInsideEvent = false;
            manager.PlugInActivated += (_, e) =>
            {
                observedActiveInsideEvent = manager.IsPlugInActive(e.PlugInType);
            };

            manager.ActivatePlugIn<ConcurrentPlugInA>();
            Assert.That(observedActiveInsideEvent, Is.True);
        }

        [Guid("51000000-0000-0000-0000-000000000001")]
        private sealed class ConcurrentPlugInA : IConcurrentBroadcast
        {
            public void Tick()
            {
            }
        }

        [Guid("51000000-0000-0000-0000-000000000002")]
        private sealed class ConcurrentPlugInB : IConcurrentBroadcast
        {
            public void Tick()
            {
            }
        }
    }
}
