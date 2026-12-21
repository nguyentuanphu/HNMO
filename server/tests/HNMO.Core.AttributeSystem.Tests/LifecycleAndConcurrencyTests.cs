// <copyright file="LifecycleAndConcurrencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.AttributeSystem;
using NUnit.Framework;

namespace HNMO.Core.AttributeSystem.Tests;

/// <summary>
/// Covers formatting, relationship mutation quirks, disposal, re-entrancy, and concurrent access guarantees.
/// </summary>
[TestFixture]
public class LifecycleAndConcurrencyTests
{
    /// <summary>
    /// Verifies double-precision summation differs from naive float32 accumulation.
    /// </summary>
    [Test]
    public void DoublePrecisionSum_MatchesBclSemantics()
    {
        var def = new AttributeDefinition(Guid.NewGuid(), "BigSum", null);
        using var composable = new ComposableAttribute(def);
        composable.AddElement(new ConstantElement(16777216f));
        composable.AddElement(new ConstantElement(1f));
        composable.AddElement(new ConstantElement(1f));

        Assert.That(BitConverter.SingleToInt32Bits(composable.Value), Is.EqualTo(BitConverter.SingleToInt32Bits(16777218f)));
    }

    /// <summary>
    /// Verifies NaN initialized via constructor cannot be overwritten via deadband setter, and AggregateType changes raise ValueChanged.
    /// </summary>
    [Test]
    public void SimpleElement_ConstructorAndAggregateTypeSemantics()
    {
        var elem = new SimpleElement(float.NaN, AggregateType.AddRaw);
        Assert.That(float.IsNaN(elem.Value), Is.True);
        var events = 0;
        elem.ValueChanged += (_, _) => events++;

        elem.Value = 42f;
        Assert.That(float.IsNaN(elem.Value), Is.True);
        Assert.That(events, Is.EqualTo(0));

        elem.AggregateType = AggregateType.AddFinal;
        Assert.That(events, Is.EqualTo(1));
        elem.AggregateType = AggregateType.AddFinal;
        Assert.That(events, Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies AttributeRelationship formatting, constructors, and extension exceptions.
    /// </summary>
    [Test]
    public void AttributeRelationship_ConstructorsToStringAndExtensions()
    {
        var target = new AttributeDefinition(Guid.NewGuid(), "Target", null);
        var input = new AttributeDefinition(Guid.NewGuid(), "Input", null);
        var operand = new AttributeDefinition(Guid.NewGuid(), "Operand", null);

        var r1 = new AttributeRelationship(target, 2.5f, input);
        Assert.That(r1.ToString(), Is.EqualTo("Target += Input * 2.5"));

        var r2 = new AttributeRelationship(target, operand, input, InputOperator.ExponentiateByAttribute, AggregateType.Multiplicate);
        Assert.That(r2.InputOperand, Is.EqualTo(1f));
        Assert.That(r2.ToString(), Is.EqualTo("Target *= Operand ^ Input"));

        var r3 = new AttributeRelationship(input, 3f, InputOperator.Add);
        Assert.That(r3.ToString(), Is.EqualTo("Input + 3"));
        Assert.Throws<InvalidOperationException>(() => r3.GetTargetAttribute());

        var r4 = new AttributeRelationship();
        Assert.Throws<InvalidOperationException>(() => r4.GetInputAttribute());
    }

    /// <summary>
    /// Verifies ConstValueAttribute null Definition throws in ToString while BaseAttribute is null-safe.
    /// </summary>
    [Test]
    public void ToString_NullDefinitionBehavior()
    {
        var ctor = typeof(ConstValueAttribute).GetConstructor(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            Type.EmptyTypes)!;
        var constAttr = (ConstValueAttribute)ctor.Invoke(null);
        Assert.Throws<NullReferenceException>(() => constAttr.ToString());

        var stat = new StatAttribute();
        Assert.That(stat.ToString(), Is.EqualTo(": 0"));
    }

    /// <summary>
    /// Verifies duplicate stat definitions throw ArgumentException and wrong-type operations match spec.
    /// </summary>
    [Test]
    public void AttributeSystem_DuplicateAndWrongTargetBehaviors()
    {
        var def = new AttributeDefinition(Guid.NewGuid(), "Dup", null);
        Assert.Throws<ArgumentException>(() =>
        {
            using var _ = new global::HNMO.AttributeSystem.AttributeSystem(
                new[] { new StatAttribute(def, 1f), new StatAttribute(def, 2f) },
                Array.Empty<IAttribute>(),
                Array.Empty<AttributeRelationship>());
        });

        var target = new AttributeDefinition(Guid.NewGuid(), "Stat", null);
        var input = new AttributeDefinition(Guid.NewGuid(), "In", null);
        using var system = new global::HNMO.AttributeSystem.AttributeSystem(
            new[] { new StatAttribute(target, 5f) },
            Array.Empty<IAttribute>(),
            Array.Empty<AttributeRelationship>());

        Assert.Throws<ArgumentException>(() => system.RemoveElement(new ConstantElement(1f), target));
        system.AddAttributeRelationship(new AttributeRelationship(target, 2f, input), system, AggregateType.AddRaw);
        Assert.That(system[target], Is.EqualTo(5f));
        Assert.That(system.ToString(), Does.Contain("Stat Attributes:"));
        Assert.That(system.ToString(), Does.Contain("Others:"));
    }

    /// <summary>
    /// Verifies post-construction mutation of AttributeRelationshipElement does not re-subscribe or clear cache.
    /// </summary>
    [Test]
    public void AttributeRelationshipElement_PostConstructionMutationQuirk()
    {
        var input = new SimpleElement(10f);
        var op1 = new SimpleElement(2f);
        var op2 = new SimpleElement(5f);
        using var rel = new AttributeRelationshipElement(new[] { input }, op1, InputOperator.Multiply);

        Assert.That(rel.Value, Is.EqualTo(20f));
        rel.InputOperand = op2;
        Assert.That(rel.Value, Is.EqualTo(20f), "Cached value stays stale when InputOperand is mutated.");

        op2.Value = 10f;
        Assert.That(rel.Value, Is.EqualTo(20f), "New operand is not subscribed.");

        input.Value = 3f;
        Assert.That(rel.Value, Is.EqualTo(30f), "Original input change invalidates cache and reads live InputOperand.");
    }

    /// <summary>
    /// Verifies AddElement after Dispose skips subscribing to the new element while still raising ValueChanged.
    /// </summary>
    [Test]
    public void ComposableAttribute_AddAfterDispose_DoesNotSubscribe()
    {
        var def = new AttributeDefinition(Guid.NewGuid(), "AfterDispose", null);
        var composable = new ComposableAttribute(def);
        var raised = 0;
        composable.ValueChanged += (_, _) => raised++;

        composable.Dispose();
        var lateChild = new SimpleElement(5f);
        composable.AddElement(lateChild);
        Assert.That(raised, Is.EqualTo(1));
        Assert.That(composable.Value, Is.EqualTo(5f));

        lateChild.Value = 99f;
        Assert.That(raised, Is.EqualTo(1));
        Assert.That(composable.Value, Is.EqualTo(5f), "Warm cache stays unchanged because late child was not subscribed.");
    }

    /// <summary>
    /// Verifies re-entrant mutation during evaluation returns computed result without latching stale cache.
    /// </summary>
    [Test]
    public void ComposableAttribute_ReentrantMutation_DoesNotLatchStaleCache()
    {
        var def = new AttributeDefinition(Guid.NewGuid(), "Reentrant", null);
        using var composable = new ComposableAttribute(def);
        var triggered = false;
        var reentrant = new MutatingElement(() =>
        {
            if (!triggered)
            {
                triggered = true;
                composable.AddElement(new ConstantElement(100f));
            }

            return 10f;
        });

        composable.AddElement(reentrant);
        var firstRead = composable.Value;
        var secondRead = composable.Value;
        Assert.That(firstRead, Is.EqualTo(10f));
        Assert.That(secondRead, Is.EqualTo(110f));
    }

    /// <summary>
    /// Verifies CombinedElement forwards change events from both inputs.
    /// </summary>
    [Test]
    public void CombinedElement_ForwardsValueChanged()
    {
        var first = new SimpleElement(3f, AggregateType.AddFinal);
        var second = new SimpleElement(4f, AggregateType.AddFinal);
        var combined = new CombinedElement(first, second);
        var events = 0;
        combined.ValueChanged += (_, _) => events++;

        first.Value = 10f;
        second.Value = 20f;
        Assert.That(events, Is.EqualTo(2));
        Assert.That(combined.Value, Is.EqualTo(30f));
    }

    /// <summary>
    /// Stress-tests concurrent reads, adds, removals, and disposal without exceptions or deadlocks.
    /// </summary>
    [Test]
    public async Task Concurrency_AddRemoveReadDispose_DoesNotThrowOrDeadlock()
    {
        var target = new AttributeDefinition(Guid.NewGuid(), "Stress", null);
        var statDef = new AttributeDefinition(Guid.NewGuid(), "Base", null);
        var stat = new StatAttribute(statDef, 10f);
        using var system = new global::HNMO.AttributeSystem.AttributeSystem(
            new[] { stat },
            Array.Empty<IAttribute>(),
            new[] { new AttributeRelationship(target, 1f, statDef) });

        var tasks = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < 200; i++)
            {
                var elem = new ConstantElement(1f);
                system.AddElement(elem, target);
                _ = system[target];
                system.RemoveElement(elem, target);
                if (worker == 0 && i % 20 == 0)
                {
                    stat.Value = 10f + i;
                }
            }
        })).ToArray();

        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(15));
        system.Dispose();
        system.Dispose(); // Idempotent
        Assert.Pass();
    }

    private sealed class MutatingElement : IElement
    {
        private readonly Func<float> _factory;

        public MutatingElement(Func<float> factory)
        {
            this._factory = factory;
        }

        public event EventHandler? ValueChanged
        {
            add { }
            remove { }
        }

        public float Value => this._factory();

        public AggregateType AggregateType => AggregateType.AddRaw;
    }
}
