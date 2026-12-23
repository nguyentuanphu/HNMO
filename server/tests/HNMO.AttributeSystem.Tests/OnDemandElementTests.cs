// <copyright file="OnDemandElementTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem.Tests;

/// <summary>
/// Elements which are made for one skill cast must not stay attached to the attributes of the player.
/// </summary>
[TestFixture]
public class OnDemandElementTests
{
    /// <summary>
    /// A combined element listens to its elements only as long as somebody listens to it.
    /// </summary>
    [Test]
    public void CombinedElementLetsGo()
    {
        var first = new CountingElement { Current = 1 };
        var second = new CountingElement { Current = 2 };
        var combined = new CombinedElement(first, second);
        Assert.That(combined.Value, Is.EqualTo(3));
        Assert.That((first.Listeners, second.Listeners), Is.EqualTo((0, 0)), "nobody listens yet");

        var target = new ComposableAttribute(new AttributeDefinition(Guid.NewGuid(), "Target", string.Empty));
        target.AddElement(combined);
        Assert.That(target.Value, Is.EqualTo(3));
        Assert.That((first.Listeners, second.Listeners), Is.EqualTo((1, 1)));

        first.Current = 10;
        Assert.That(target.Value, Is.EqualTo(12), "it follows its elements");

        target.RemoveElement(combined);
        Assert.That((first.Listeners, second.Listeners), Is.EqualTo((0, 0)), "nobody listens any more");
        first.Current = 20;
        Assert.That(combined.Value, Is.EqualTo(22), "the value is still right");
    }

    /// <summary>
    /// With two listeners it holds on until the second one is gone.
    /// </summary>
    [Test]
    public void TwoListenersShareOneSubscription()
    {
        var first = new CountingElement { Current = 1 };
        var combined = new CombinedElement(first, new ConstantElement(2));
        var a = new ComposableAttribute(new AttributeDefinition(Guid.NewGuid(), "A", string.Empty));
        var b = new ComposableAttribute(new AttributeDefinition(Guid.NewGuid(), "B", string.Empty));
        a.AddElement(combined);
        b.AddElement(combined);
        Assert.That(first.Listeners, Is.EqualTo(1));

        a.RemoveElement(combined);
        first.Current = 5;
        Assert.That(b.Value, Is.EqualTo(7));

        b.RemoveElement(combined);
        Assert.That(first.Listeners, Is.EqualTo(0));

        a.AddElement(combined);
        first.Current = 6;
        Assert.That(a.Value, Is.EqualTo(8), "it can be used again");
    }

    /// <summary>
    /// The caster of a buff leaves the game: the buff of the other player keeps its strength and holds nothing any more.
    /// </summary>
    [Test]
    public void ADisposedElementKeepsItsLastValue()
    {
        var energy = new CountingElement { Current = 100 };
        var buff = new CombinedElement(
            new ComposedElement(
                new AttributeDefinition(Guid.NewGuid(), "Buff", string.Empty),
                AggregateType.AddRaw,
                null,
                new ConstantElement(5),
                [(energy, new ConstantElement(0.1f), InputOperator.Multiply)]),
            new ConstantElement(1));
        var defense = new ComposableAttribute(new AttributeDefinition(Guid.NewGuid(), "Defense", string.Empty));
        defense.AddElement(buff);
        Assert.That(defense.Value, Is.EqualTo(16));
        Assert.That(energy.Listeners, Is.EqualTo(1));

        buff.Dispose();
        energy.Current = 0;
        Assert.That(defense.Value, Is.EqualTo(16));
        Assert.That(energy.Listeners, Is.EqualTo(0));

        defense.RemoveElement(buff);
        Assert.That(defense.Value, Is.EqualTo(0));
        buff.Dispose();
    }

    private sealed class CountingElement : IElement
    {
        private EventHandler? _valueChanged;
        private float _current;

        public event EventHandler? ValueChanged
        {
            add => this._valueChanged += value;
            remove => this._valueChanged -= value;
        }

        public int Listeners => this._valueChanged?.GetInvocationList().Length ?? 0;

        public float Current
        {
            get => this._current;
            set
            {
                this._current = value;
                this._valueChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public float Value => this._current;

        public AggregateType AggregateType => AggregateType.AddRaw;
    }
}
