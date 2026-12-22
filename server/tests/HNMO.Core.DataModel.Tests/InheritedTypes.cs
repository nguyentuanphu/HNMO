// <copyright file="InheritedTypes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using HNMO.Annotations;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;

/// <summary>
/// Creates classes which inherit from the model types, start with empty collections and clone to their own type.
/// </summary>
public static class InheritedTypes
{
    private static readonly ModuleBuilder Module = AssemblyBuilder
        .DefineDynamicAssembly(new("InheritedTypes"), AssemblyBuilderAccess.Run)
        .DefineDynamicModule("InheritedTypes");

    private static readonly ConcurrentDictionary<Type, Lazy<Type>> Types = new();

    public static object Create(Type type)
    {
        if (!type.IsDefined(typeof(CloneableAttribute), false))
        {
            return type == typeof(ConstValueAttribute) ? new ConstValueAttribute(1, new()) : Activator.CreateInstance(type)!;
        }

        var result = Activator.CreateInstance(Types.GetOrAdd(type, x => new(() => Define(x))).Value)!;
        foreach (var property in type.GetProperties().Where(x => x.PropertyType.IsGenericType && x.PropertyType.GetGenericTypeDefinition() == typeof(ICollection<>)))
        {
            property.SetValue(result, Activator.CreateInstance(typeof(List<>).MakeGenericType(property.PropertyType.GenericTypeArguments)));
        }

        return result;
    }

    public static object Copy(IAssignable source, Type type, GameConfiguration configuration)
    {
        var result = Create(type);
        ((IAssignable)result).AssignValuesOf(source, configuration);
        return result;
    }

    private static Type Define(Type type)
    {
        var builder = Module.DefineType("Inherited." + type.FullName, TypeAttributes.Public, type);
        builder.DefineDefaultConstructor(MethodAttributes.Public);

        // The body calls Copy with the type.
        var clone = type.GetMethods().Single(x => x.Name == "Clone" && x.DeclaringType == type && x.GetParameters().Length == 1);
        var method = builder.DefineMethod("Clone", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig, type, [typeof(GameConfiguration)]);
        var code = method.GetILGenerator();
        code.Emit(OpCodes.Ldarg_0);
        code.Emit(OpCodes.Ldtoken, type);
        code.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
        code.Emit(OpCodes.Ldarg_1);
        code.Emit(OpCodes.Call, typeof(InheritedTypes).GetMethod(nameof(Copy))!);
        code.Emit(OpCodes.Castclass, type);
        code.Emit(OpCodes.Ret);
        builder.DefineMethodOverride(method, clone);
        return builder.CreateType();
    }
}
