// <copyright file="PropertyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.Reflection;
using System.Runtime.CompilerServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>
/// Tests that the properties of all types only keep what they get, and that none changes another one.
/// </summary>
[TestFixture]
internal class PropertyTests
{
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static IEnumerable<Type> TypesWithSetters => typeof(Item).Assembly.GetExportedTypes().Where(x => x.IsClass && !x.IsAssignableTo(typeof(Attribute)) && Writable(x).Any());

    [Test]
    public void EntitiesAreIncluded()
    {
        Assert.That(TypesWithSetters, Has.Member(typeof(Account)).And.Member(typeof(CashShopCoinGrant)).And.Member(typeof(Configuration.CastleSiegeConfiguration)));
        Assert.That(TypesWithSetters.Count(), Is.EqualTo(113));
    }

    /// <summary>
    /// Sets each property alone to each of its values, once with all others empty and once with all others filled.
    /// Only the id of the configuration of a connect server follows another property.
    /// </summary>
    /// <param name="type">The type.</param>
    [TestCaseSource(nameof(TypesWithSetters))]
    public void PropertiesKeepTheirValues(Type type)
    {
        var readable = type.GetProperties(AnyInstance).Where(x => x.GetMethod is { IsPublic: true } && x.GetIndexParameters().Length == 0 && x.Name != "ConfigurationId").ToList();
        foreach (var isFilled in new[] { false, true })
        {
            foreach (var property in Writable(type))
            {
                foreach (var value in CreateValues(property))
                {
                    var target = CreateObject(type);
                    foreach (var other in Writable(type).Where(_ => isFilled))
                    {
                        other.SetValue(target, CreateValues(other)[0]);
                    }

                    var before = readable.ToDictionary(x => x.Name, x => x.GetValue(target));
                    before[property.Name] = value;

                    property.SetValue(target, value);

                    var wrong = readable.Where(x => !IsSame(x.GetValue(target), before[x.Name])).Select(x => x.Name);
                    Assert.That(wrong, Is.Empty, $"{property.Name} = {(value is null or ValueType or string ? value ?? "null" : value.GetType().Name)}, others filled: {isFilled}");
                }
            }
        }
    }

    private static IEnumerable<PropertyInfo> Writable(Type type)
    {
        return type.GetProperties(AnyInstance).Where(x => x.SetMethod is not null && x.GetMethod is { IsPublic: true } && x.GetIndexParameters().Length == 0);
    }

    private static bool IsSame(object? actual, object? expected)
    {
        return expected is null or ValueType or string ? Equals(actual, expected) : ReferenceEquals(actual, expected);
    }

    /// <summary>Creates the values of a property. The first one is not the default.</summary>
    private static List<object?> CreateValues(PropertyInfo property)
    {
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        List<object?> result = true switch
        {
            _ when type == typeof(bool) => [true, false],
            _ when type.IsEnum => [.. Enum.GetValues(type).Cast<object>().Reverse()],
            _ when type.IsPrimitive => CreateNumbers(type),
            _ when type == typeof(string) => ["text A", string.Empty, " "],
            _ when type == typeof(LocalizedString) => [new LocalizedString("Text A||vi=Văn bản A"), default(LocalizedString)],
            _ when type == typeof(Guid) => [Guid.NewGuid(), Guid.Empty],
            _ when type == typeof(TimeSpan) => [TimeSpan.FromTicks(7), TimeSpan.Zero, TimeSpan.FromTicks(-7), TimeSpan.MinValue, TimeSpan.MaxValue],
            _ when type == typeof(DateTime) => [new DateTime(7, DateTimeKind.Utc), DateTime.MinValue, DateTime.MaxValue],
            _ when type.IsArray => [Array.CreateInstance(type.GetElementType()!, 7), Array.CreateInstance(type.GetElementType()!, 0)],
            _ when type.IsGenericType => [Activator.CreateInstance(typeof(List<>).MakeGenericType(type.GenericTypeArguments))],
            _ when type == typeof(IElement) => [new ConstantElement(7), new ConstantElement(-7)],
            _ when type.IsInterface => [typeof(DispatchProxy).GetMethod(nameof(DispatchProxy.Create), 2, [])!.MakeGenericMethod(type, typeof(EmptyProxy)).Invoke(null, null)],
            _ => [CreateObject(type)],
        };

        if (new NullabilityInfoContext().Create(property).WriteState == NullabilityState.Nullable)
        {
            result.Add(null);
        }

        return result;
    }

    private static List<object?> CreateNumbers(Type type)
    {
        object? Limit(string name) => type.GetField(name)!.GetValue(null);
        List<object?> result = [Convert.ChangeType(7, type), Convert.ChangeType(0, type), Convert.ChangeType(1, type), Limit("MinValue"), Limit("MaxValue")];
        if (Convert.ToDouble(Limit("MinValue")) < 0)
        {
            result.Add(Convert.ChangeType(-7, type));
        }

        return result;
    }

    private static object CreateObject(Type type)
    {
        return type.GetConstructor(AnyInstance, Type.EmptyTypes) is { } constructor ? constructor.Invoke(null) : RuntimeHelpers.GetUninitializedObject(type);
    }

    /// <summary>Stands for an object whose members are not used.</summary>
    internal class EmptyProxy : DispatchProxy
    {
        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
    }
}
