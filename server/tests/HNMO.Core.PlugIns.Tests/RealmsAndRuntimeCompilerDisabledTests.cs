// <copyright file="RealmsAndRuntimeCompilerDisabledTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns.Tests
{
    using System;
    using System.Linq;

    [TestFixture]
    public class RealmsAndRuntimeCompilerDisabledTests
    {
        [Test]
        public void RM001_RM002_RM003_RM004_AllFourRealmClientVersionTuples_FilterSuitabilityCorrectly()
        {
            var s6Tuples = new[]
            {
                new ClientVersion(6, 3, ClientLanguage.English),
                new ClientVersion(106, 3, ClientLanguage.English),
            };
            var s9Tuples = new[]
            {
                new ClientVersion(6, 3, ClientLanguage.English),
                new ClientVersion(106, 3, ClientLanguage.English),
            };
            var arenaTuples = new[]
            {
                new ClientVersion(6, 3, ClientLanguage.English),
                new ClientVersion(106, 3, ClientLanguage.English),
            };
            var classicTuples = new[]
            {
                new ClientVersion(0, 97, ClientLanguage.English),
                new ClientVersion(106, 3, ClientLanguage.English),
            };

            Assert.That(s9Tuples, Is.EqualTo(s6Tuples));
            Assert.That(arenaTuples, Is.EqualTo(s6Tuples));

            foreach (var realmTuple in s6Tuples.Concat(s9Tuples).Concat(arenaTuples))
            {
                Assert.That(realmTuple.IsPlugInSuitable(typeof(ClassicOnlyPlugIn)), Is.False);
                Assert.That(realmTuple.IsPlugInSuitable(typeof(SeasonSixOrHigherPlugIn)), Is.True);
            }

            Assert.That(classicTuples[0].IsPlugInSuitable(typeof(ClassicOnlyPlugIn)), Is.True);
            Assert.That(classicTuples[0].IsPlugInSuitable(typeof(SeasonSixOrHigherPlugIn)), Is.False);
            Assert.That(classicTuples[0].IsPlugInSuitable(typeof(Extended106PlugIn)), Is.False);

            Assert.That(classicTuples[1].IsPlugInSuitable(typeof(ClassicOnlyPlugIn)), Is.False);
            Assert.That(classicTuples[1].IsPlugInSuitable(typeof(Extended106PlugIn)), Is.True);

            Assert.That(typeof(IDisabledByDefault).IsAssignableFrom(typeof(DisabledSamplePlugIn)), Is.True);
        }

        [Test]
        public void RC001_RC002_RC003_RoslynRuntimeCompilerAndProxyGenerator_AreNotPortedInCoreV1()
        {
            var coreAssembly = typeof(PlugInManager).Assembly;
            var referencedNames = coreAssembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();

            Assert.That(referencedNames, Has.None.StartsWith("Microsoft.CodeAnalysis"));
            Assert.That(coreAssembly.GetTypes().Select(t => t.Name), Has.None.EqualTo("SyntaxTreeExtensions"));
            Assert.That(coreAssembly.GetTypes().Select(t => t.Name), Has.None.EqualTo("PlugInProxyTypeGenerator"));

            // RC-003 runtime equivalent: unsupported return type is rejected by the IL emitter.
            Assert.Throws<ArgumentException>(() =>
                BroadcastProxyEmitter.GetOrCreateProxyType(typeof(StrategyAndDispatchTests.IBadReturnPoint)));
        }

        [MinimumClient(0, 97, ClientLanguage.Invariant)]
        [MaximumClient(0, 99, ClientLanguage.Invariant)]
        private sealed class ClassicOnlyPlugIn
        {
        }

        [MinimumClient(6, 0, ClientLanguage.Invariant)]
        private sealed class SeasonSixOrHigherPlugIn
        {
        }

        [MinimumClient(106, 3, ClientLanguage.Invariant)]
        private sealed class Extended106PlugIn
        {
        }

        private sealed class DisabledSamplePlugIn : IDisabledByDefault
        {
        }
    }
}
