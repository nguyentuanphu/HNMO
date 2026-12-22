// <copyright file="SelectionAndFilteringTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns.Tests
{
    using System;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using System.Threading.Tasks;
    using Microsoft.Extensions.Logging;

    [TestFixture]
    public class SelectionAndFilteringTests
    {
        [Test]
        public void CV001_CompareTo_SpecificLanguageAgainstInvariant_ReturnsPlusOne()
        {
            var left = new ClientVersion(6, 3, ClientLanguage.English);
            var right = new ClientVersion(6, 3, ClientLanguage.Invariant);

            Assert.That(ClientVersion.Compare(left, right), Is.EqualTo(1));
        }

        [Test]
        public void CV002_CompareTo_ExactVersionAndLanguage_ReturnsZero()
        {
            var left = new ClientVersion(6, 3, ClientLanguage.English);
            var right = new ClientVersion(6, 3, ClientLanguage.English);

            Assert.That(ClientVersion.Compare(left, right), Is.EqualTo(0));
        }

        [Test]
        public void CV003_CompareTo_IncompatibleNonInvariantLanguages_ReturnsIntMinValue()
        {
            var left = new ClientVersion(6, 3, ClientLanguage.English);
            var right = new ClientVersion(6, 3, ClientLanguage.Chinese);

            Assert.That(ClientVersion.Compare(left, right), Is.EqualTo(int.MinValue));
        }

        [Test]
        public void CV004_CV005_ClientVersionOperators_PreserveLegacyStrictnessOnEquality()
        {
            var left = new ClientVersion(6, 3, ClientLanguage.English);
            var right = new ClientVersion(6, 3, ClientLanguage.English);

            Assert.That(left >= right, Is.False);
            Assert.That(left <= right, Is.False);
            Assert.That(left.ToString(), Is.EqualTo("Season 6 Episode 3 English"));
            Assert.That(new ClientVersion(0, 97, ClientLanguage.English).ToString(), Is.EqualTo("0.97 English"));
        }

        [Test]
        public void ClientAttributeOperators_AreInclusiveOnEquality()
        {
            ClientAttribute left = new MinimumClientAttribute(6, 3, ClientLanguage.English);
            ClientAttribute right = new MaximumClientAttribute(6, 3, ClientLanguage.English);

            Assert.That(left >= right, Is.True);
            Assert.That(left <= right, Is.True);
        }

        [Test]
        public void CF001_To_CF008_IsPlugInSuitable_MatchesAllSpecVectors()
        {
            Assert.That(new ClientVersion(1, 0, ClientLanguage.English).IsPlugInSuitable(typeof(Max10InvPlugIn)), Is.True);
            Assert.That(new ClientVersion(1, 1, ClientLanguage.English).IsPlugInSuitable(typeof(Max10InvPlugIn)), Is.False);
            Assert.That(new ClientVersion(1, 255, ClientLanguage.English).IsPlugInSuitable(typeof(Min20InvPlugIn)), Is.False);
            Assert.That(new ClientVersion(1, 0, ClientLanguage.English).IsPlugInSuitable(typeof(Exact10InvPlugIn)), Is.True);
            Assert.That(new ClientVersion(1, 1, ClientLanguage.English).IsPlugInSuitable(typeof(DerivedNoBoundsPlugIn)), Is.True);
            Assert.That(new ClientVersion(6, 3, ClientLanguage.Japanese).IsPlugInSuitable(typeof(Max10EngPlugIn)), Is.True);
            Assert.That(new ClientVersion(6, 3, ClientLanguage.English).IsPlugInSuitable(typeof(Min1063InvPlugIn)), Is.False);
            Assert.That(new ClientVersion(106, 3, ClientLanguage.English).IsPlugInSuitable(typeof(Min1063InvPlugIn)), Is.True);
        }

        [Test]
        public void CustomContainerContracts_MatchGuidAndAttributeRules()
        {
            Assert.That(typeof(IViewPlugIn).GetCustomAttribute<GuidAttribute>(), Is.Null);
            Assert.That(typeof(IPacketHandlerPlugIn).GUID, Is.EqualTo(Guid.Parse("DB9741B7-D4D7-4AB6-8179-E770C5EE38CE")));
            Assert.That(typeof(ISubPacketHandlerPlugIn).GUID, Is.EqualTo(Guid.Parse("FE1F03E3-5214-4C99-B537-FCC0555EAB06")));

            var manager = CreateManager();
            var loggerFactory = new RecordingLoggerFactory();
            Assert.Throws<ArgumentException>(() => _ = new InvalidRootContainer(manager, loggerFactory));
        }

        [Test]
        public void VP001_ViewPlugInContainer_SelectsExactMatchingVersion()
        {
            var manager = CreateManager();
            RegisterViews(manager, typeof(ViewS1), typeof(ViewS6), typeof(ViewS9));

            using var container = new ViewPlugInContainer(manager, new ClientVersion(6, 3, ClientLanguage.English), new RecordingLoggerFactory());

            Assert.That(container.GetPlugIn<ITestView>(), Is.InstanceOf<ViewS6>());
        }

        [Test]
        public void VP002_ViewPlugInContainer_FallsBackToHighestLowerVersion()
        {
            var manager = CreateManager();
            RegisterViews(manager, typeof(ViewInvariant), typeof(ViewS1), typeof(ViewS6));

            using var container = new ViewPlugInContainer(manager, new ClientVersion(9, 2, ClientLanguage.English), new RecordingLoggerFactory());

            Assert.That(container.GetPlugIn<ITestView>(), Is.InstanceOf<ViewS6>());
        }

        [Test]
        public void VP003_ViewPlugInContainer_PrefersLanguageSpecificOverInvariant()
        {
            var manager = CreateManager();
            RegisterViews(manager, typeof(ViewS6Invariant), typeof(ViewS6));

            using var container = new ViewPlugInContainer(manager, new ClientVersion(9, 2, ClientLanguage.English), new RecordingLoggerFactory());

            Assert.That(container.GetPlugIn<ITestView>(), Is.InstanceOf<ViewS6>());
        }

        [Test]
        public void VP004_ViewPlugInContainer_FallsBackOnDeactivation()
        {
            var manager = CreateManager();
            RegisterViews(manager, typeof(ViewInvariant), typeof(ViewS1), typeof(ViewS6));

            using var container = new ViewPlugInContainer(manager, new ClientVersion(9, 2, ClientLanguage.English), new RecordingLoggerFactory());
            Assert.That(container.GetPlugIn<ITestView>(), Is.InstanceOf<ViewS6>());

            manager.DeactivatePlugIn<ViewS6>();

            Assert.That(container.GetPlugIn<ITestView>(), Is.InstanceOf<ViewS1>());
        }

        [Test]
        public void VP005_ViewPlugInContainer_ExcludesWrongLanguage()
        {
            var manager = CreateManager();
            RegisterViews(manager, typeof(ViewS6UnknownLang), typeof(ViewS6));

            using var container = new ViewPlugInContainer(manager, new ClientVersion(6, 3, ClientLanguage.English), new RecordingLoggerFactory());

            Assert.That(container.GetPlugIn<ITestView>(), Is.InstanceOf<ViewS6>());
            Assert.That(container.ActivePlugIns, Has.Exactly(1).Items);
        }

        [Test]
        public void VP006_ViewPlugInContainer_ReconcilesOnClientVersionChangedAndDisposesKnownViews()
        {
            var manager = CreateManager();
            RegisterViews(manager, typeof(ViewClassic), typeof(ViewS6Ext));

            var provider = new MutableClientVersionProvider(new ClientVersion(106, 3, ClientLanguage.English));
            ViewClassic.DisposeCount = 0;
            ViewS6Ext.DisposeCount = 0;

            using (var container = new ViewPlugInContainer(manager, provider, new RecordingLoggerFactory()))
            {
                Assert.That(container.GetPlugIn<ITestView>(), Is.InstanceOf<ViewS6Ext>());

                provider.ClientVersion = new ClientVersion(0, 97, ClientLanguage.English);

                Assert.That(container.GetPlugIn<ITestView>(), Is.InstanceOf<ViewClassic>());
                Assert.That(ViewS6Ext.DisposeCount, Is.EqualTo(1));
            }

            Assert.That(ViewClassic.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void PH001_PacketHandlerPlugInContainer_PrefersLanguageSpecificOverInvariant()
        {
            var manager = CreateManager();
            manager.RegisterPlugIn<IPacketHandlerPlugIn, PacketS6Invariant>();
            manager.RegisterPlugIn<IPacketHandlerPlugIn, PacketS6Chinese>();
            manager.RegisterPlugIn<IPacketHandlerPlugIn, PacketS6English>();

            var provider = new MutableClientVersionProvider(new ClientVersion(6, 3, ClientLanguage.English));
            using var container = new PacketHandlerPlugInContainer<IPacketHandlerPlugIn>(provider, manager, new RecordingLoggerFactory());
            container.Initialize();

            Assert.That(container[0xF1], Is.InstanceOf<PacketS6English>());
        }

        [Test]
        public void PH002_PacketHandlerPlugInContainer_FallsBackOnDeactivation()
        {
            var manager = CreateManager();
            manager.RegisterPlugIn<IPacketHandlerPlugIn, PacketS1Invariant>();
            manager.RegisterPlugIn<IPacketHandlerPlugIn, PacketS6Invariant>();

            var provider = new MutableClientVersionProvider(new ClientVersion(6, 3, ClientLanguage.English));
            using var container = new PacketHandlerPlugInContainer<IPacketHandlerPlugIn>(provider, manager, new RecordingLoggerFactory());
            container.Initialize();

            Assert.That(container[0xF1], Is.InstanceOf<PacketS6Invariant>());

            manager.DeactivatePlugIn<PacketS6Invariant>();

            Assert.That(container[0xF1], Is.InstanceOf<PacketS1Invariant>());
        }

        [Test]
        public async Task PH003_PacketHandlerPlugInContainer_RejectsUnencryptedPacketWhenEncryptionExpectedAsync()
        {
            EncryptedPacketHandler.CallCount = 0;
            var manager = CreateManager();
            manager.RegisterPlugIn<IPacketHandlerPlugIn, EncryptedPacketHandler>();

            var loggerFactory = new RecordingLoggerFactory();
            var provider = new MutableClientVersionProvider(new ClientVersion(6, 3, ClientLanguage.English));
            using var container = new PacketHandlerPlugInContainer<IPacketHandlerPlugIn>(provider, manager, loggerFactory);
            container.Initialize();

            await container.HandlePacketAsync(new object(), new byte[] { 0xC1, 0x04, 0xF2, 0x00 });
            Assert.That(EncryptedPacketHandler.CallCount, Is.EqualTo(0));
            Assert.That(loggerFactory.Provider.HasWarningContaining("unencrypted"), Is.True);

            await container.HandlePacketAsync(new object(), new byte[] { 0xC3, 0x04, 0xF2, 0x00 });
            Assert.That(EncryptedPacketHandler.CallCount, Is.EqualTo(1));
        }

        [Test]
        public async Task PH004_PH005_GroupPacketHandlerPlugIn_FiltersBelongsToGroupAndHandlesShortPacketAsync()
        {
            var manager = CreateManager();
            manager.RegisterPlugIn<ISubPacketHandlerPlugIn, SubHandlerNoGroup>();
            manager.RegisterPlugIn<ISubPacketHandlerPlugIn, SubHandlerWrongGroup>();
            manager.RegisterPlugIn<ISubPacketHandlerPlugIn, SubHandlerMatchingGroup>();

            var provider = new MutableClientVersionProvider(new ClientVersion(6, 3, ClientLanguage.English));
            using var group = new TestGroupPacketHandler(provider, manager, new RecordingLoggerFactory());

            Assert.That(group.SubHandlers[0x01], Is.Null);
            Assert.That(group.SubHandlers[0x02], Is.Null);
            Assert.That(group.SubHandlers[0x03], Is.InstanceOf<SubHandlerMatchingGroup>());

            SubHandlerMatchingGroup.CallCount = 0;
            Assert.DoesNotThrowAsync(async () => await group.HandlePacketAsync(new object(), new byte[] { 0xC1, 0x03, 0xF5 }));
            Assert.That(SubHandlerMatchingGroup.CallCount, Is.EqualTo(0));

            await group.HandlePacketAsync(new object(), new byte[] { 0xC1, 0x04, 0xF5, 0x03 });
            Assert.That(SubHandlerMatchingGroup.CallCount, Is.EqualTo(1));

            await group.HandlePacketAsync(new object(), new byte[] { 0xC2, 0x00, 0x05, 0xF5, 0x03 });
            Assert.That(SubHandlerMatchingGroup.CallCount, Is.EqualTo(2));
        }

        [Test]
        public void PH006_PacketHandlerPlugInContainer_CachesStatelessAndDisposesOwnedHandlers()
        {
            OwnedPacketHandler.DisposeCount = 0;
            StatelessDisposablePacketHandler.DisposeCount = 0;

            var manager = CreateManager();
            manager.RegisterPlugIn<IPacketHandlerPlugIn, OwnedPacketHandler>();
            manager.RegisterPlugIn<IPacketHandlerPlugIn, StatelessDisposablePacketHandler>();

            var provider1 = new MutableClientVersionProvider(new ClientVersion(6, 3, ClientLanguage.English));
            var provider2 = new MutableClientVersionProvider(new ClientVersion(6, 3, ClientLanguage.English));

            var container1 = new PacketHandlerPlugInContainer<IPacketHandlerPlugIn>(provider1, manager, new RecordingLoggerFactory());
            var container2 = new PacketHandlerPlugInContainer<IPacketHandlerPlugIn>(provider2, manager, new RecordingLoggerFactory());
            container1.Initialize();
            container2.Initialize();

            var owned1 = container1[0xE1];
            var owned2 = container2[0xE1];
            var shared1 = container1[0xE2];
            var shared2 = container2[0xE2];

            Assert.That(owned1, Is.Not.Null);
            Assert.That(owned1, Is.Not.SameAs(owned2));
            Assert.That(shared1, Is.Not.Null);
            Assert.That(shared1, Is.SameAs(shared2));

            container1.Dispose();
            Assert.That(OwnedPacketHandler.DisposeCount, Is.EqualTo(1));
            Assert.That(StatelessDisposablePacketHandler.DisposeCount, Is.EqualTo(0));

            container2.Dispose();
            Assert.That(OwnedPacketHandler.DisposeCount, Is.EqualTo(2));
            Assert.That(StatelessDisposablePacketHandler.DisposeCount, Is.EqualTo(0));
        }

        private static PlugInManager CreateManager() =>
            new(null, new RecordingLoggerFactory(), EmptyServiceProvider.Instance, null);

        private static void RegisterViews(PlugInManager manager, params Type[] types)
        {
            var method = typeof(PlugInManager).GetMethod(nameof(PlugInManager.RegisterPlugIn))!;
            foreach (var type in types)
            {
                method.MakeGenericMethod(typeof(IViewPlugIn), type).Invoke(manager, null);
            }
        }

        private interface INoContainerAttribute
        {
        }

        private sealed class InvalidRootContainer : CustomPlugInContainerBase<INoContainerAttribute>
        {
            public InvalidRootContainer(PlugInManager manager, ILoggerFactory loggerFactory)
                : base(manager, loggerFactory)
            {
            }

            protected override void CreatePlugInIfSuitable(Type plugInType)
            {
            }
        }

        [MaximumClient(1, 0, ClientLanguage.Invariant)]
        private sealed class Max10InvPlugIn
        {
        }

        [MinimumClient(2, 0, ClientLanguage.Invariant)]
        private sealed class Min20InvPlugIn
        {
        }

        [MinimumClient(1, 0, ClientLanguage.Invariant)]
        [MaximumClient(1, 0, ClientLanguage.Invariant)]
        private class Exact10InvPlugIn
        {
        }

        private sealed class DerivedNoBoundsPlugIn : Exact10InvPlugIn
        {
        }

        [MaximumClient(1, 0, ClientLanguage.English)]
        private sealed class Max10EngPlugIn
        {
        }

        [MinimumClient(106, 3, ClientLanguage.Invariant)]
        private sealed class Min1063InvPlugIn
        {
        }

        private interface ITestView : IViewPlugIn
        {
        }

        [Guid("10000000-0000-0000-0000-000000000001")]
        private sealed class ViewInvariant : ITestView
        {
        }

        [Guid("10000000-0000-0000-0000-000000000002")]
        [MinimumClient(1, 0, ClientLanguage.English)]
        private sealed class ViewS1 : ITestView
        {
        }

        [Guid("10000000-0000-0000-0000-000000000003")]
        [MinimumClient(6, 3, ClientLanguage.English)]
        private sealed class ViewS6 : ITestView
        {
        }

        [Guid("10000000-0000-0000-0000-000000000004")]
        [MinimumClient(6, 3, ClientLanguage.Invariant)]
        private sealed class ViewS6Invariant : ITestView
        {
        }

        [Guid("10000000-0000-0000-0000-000000000005")]
        [MinimumClient(9, 2, ClientLanguage.English)]
        private sealed class ViewS9 : ITestView
        {
        }

        [Guid("10000000-0000-0000-0000-000000000006")]
        [MinimumClient(6, 3, (ClientLanguage)42)]
        private sealed class ViewS6UnknownLang : ITestView
        {
        }

        [Guid("10000000-0000-0000-0000-000000000007")]
        [MinimumClient(0, 97, ClientLanguage.Invariant)]
        [MaximumClient(0, 99, ClientLanguage.Invariant)]
        private sealed class ViewClassic : ITestView, IDisposable
        {
            public static int DisposeCount { get; set; }

            public void Dispose() => DisposeCount++;
        }

        [Guid("10000000-0000-0000-0000-000000000008")]
        [MinimumClient(106, 3, ClientLanguage.Invariant)]
        private sealed class ViewS6Ext : ITestView, IDisposable
        {
            public static int DisposeCount { get; set; }

            public void Dispose() => DisposeCount++;
        }

        [Guid("20000000-0000-0000-0000-000000000001")]
        [MinimumClient(1, 0, ClientLanguage.Invariant)]
        private sealed class PacketS1Invariant : IPacketHandlerPlugIn
        {
            public byte Key => 0xF1;

            public bool IsEncryptionExpected => false;

            public ValueTask HandlePacketAsync(object player, Memory<byte> packet) => ValueTask.CompletedTask;
        }

        [Guid("20000000-0000-0000-0000-000000000002")]
        [MinimumClient(6, 3, ClientLanguage.Invariant)]
        private sealed class PacketS6Invariant : IPacketHandlerPlugIn
        {
            public byte Key => 0xF1;

            public bool IsEncryptionExpected => false;

            public ValueTask HandlePacketAsync(object player, Memory<byte> packet) => ValueTask.CompletedTask;
        }

        [Guid("20000000-0000-0000-0000-000000000003")]
        [MinimumClient(6, 3, ClientLanguage.Chinese)]
        private sealed class PacketS6Chinese : IPacketHandlerPlugIn
        {
            public byte Key => 0xF1;

            public bool IsEncryptionExpected => false;

            public ValueTask HandlePacketAsync(object player, Memory<byte> packet) => ValueTask.CompletedTask;
        }

        [Guid("20000000-0000-0000-0000-000000000004")]
        [MinimumClient(6, 3, ClientLanguage.English)]
        private sealed class PacketS6English : IPacketHandlerPlugIn
        {
            public byte Key => 0xF1;

            public bool IsEncryptionExpected => false;

            public ValueTask HandlePacketAsync(object player, Memory<byte> packet) => ValueTask.CompletedTask;
        }

        [Guid("20000000-0000-0000-0000-000000000005")]
        private sealed class EncryptedPacketHandler : IPacketHandlerPlugIn
        {
            public static int CallCount { get; set; }

            public byte Key => 0xF2;

            public bool IsEncryptionExpected => true;

            public ValueTask HandlePacketAsync(object player, Memory<byte> packet)
            {
                CallCount++;
                return ValueTask.CompletedTask;
            }
        }

        private sealed class TestGroupPacketHandler : GroupPacketHandlerPlugIn
        {
            public TestGroupPacketHandler(
                IClientVersionProvider clientVersionProvider,
                PlugInManager manager,
                Microsoft.Extensions.Logging.ILoggerFactory loggerFactory)
                : base(clientVersionProvider, manager, loggerFactory)
            {
            }

            public override byte Key => 0xF5;
        }

        [Guid("20000000-0000-0000-0000-000000000011")]
        private sealed class SubHandlerNoGroup : ISubPacketHandlerPlugIn
        {
            public byte Key => 0x01;

            public bool IsEncryptionExpected => false;

            public ValueTask HandlePacketAsync(object player, Memory<byte> packet) => ValueTask.CompletedTask;
        }

        [Guid("20000000-0000-0000-0000-000000000012")]
        [BelongsToGroup(0xF6)]
        private sealed class SubHandlerWrongGroup : ISubPacketHandlerPlugIn
        {
            public byte Key => 0x02;

            public bool IsEncryptionExpected => false;

            public ValueTask HandlePacketAsync(object player, Memory<byte> packet) => ValueTask.CompletedTask;
        }

        [Guid("20000000-0000-0000-0000-000000000013")]
        [BelongsToGroup(0xF5)]
        private sealed class SubHandlerMatchingGroup : ISubPacketHandlerPlugIn
        {
            public static int CallCount { get; set; }

            public byte Key => 0x03;

            public bool IsEncryptionExpected => false;

            public ValueTask HandlePacketAsync(object player, Memory<byte> packet)
            {
                CallCount++;
                return ValueTask.CompletedTask;
            }
        }

        [Guid("20000000-0000-0000-0000-000000000021")]
        private sealed class OwnedPacketHandler : IPacketHandlerPlugIn, IDisposable
        {
            public OwnedPacketHandler(IClientVersionProvider provider)
            {
                _ = provider;
            }

            public static int DisposeCount { get; set; }

            public byte Key => 0xE1;

            public bool IsEncryptionExpected => false;

            public ValueTask HandlePacketAsync(object player, Memory<byte> packet) => ValueTask.CompletedTask;

            public void Dispose() => DisposeCount++;
        }

        [Guid("20000000-0000-0000-0000-000000000022")]
        private sealed class StatelessDisposablePacketHandler : IPacketHandlerPlugIn, IDisposable
        {
            public static int DisposeCount { get; set; }

            public byte Key => 0xE2;

            public bool IsEncryptionExpected => false;

            public ValueTask HandlePacketAsync(object player, Memory<byte> packet) => ValueTask.CompletedTask;

            public void Dispose() => DisposeCount++;
        }
    }
}
