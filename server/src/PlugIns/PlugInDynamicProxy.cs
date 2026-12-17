// <copyright file="PlugInDynamicProxy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.PlugIns;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using System.Reflection.Emit;

/// <summary>
/// Generates fallback <see cref="IPlugInContainer{TPlugIn}"/> proxy types at runtime using <see cref="System.Reflection.Emit"/>
/// without depending on Roslyn (<c>Microsoft.CodeAnalysis.CSharp</c>).
/// </summary>
internal static class PlugInDynamicProxy
{
    private static readonly AssemblyBuilder ProxyAssembly = AssemblyBuilder.DefineDynamicAssembly(
        new AssemblyName("HNMO.PlugIns.DynamicProxies"),
        AssemblyBuilderAccess.Run);

    private static readonly ModuleBuilder ProxyModule = ProxyAssembly.DefineDynamicModule("HNMO.PlugIns.DynamicProxies.dll");

    private static readonly Lazy<ConstructorInfo> IgnoresAccessChecksCtor = new(CreateIgnoresAccessChecksAttributeCtor);

    private static readonly ConcurrentDictionary<Type, Type> ProxyTypes = new();

    private static readonly ConcurrentDictionary<Assembly, byte> IgnoredAssemblies = new();

    private static readonly MethodInfo GetMethodFromHandleMethod = typeof(MethodBase).GetMethod(
        nameof(MethodBase.GetMethodFromHandle),
        [typeof(RuntimeMethodHandle), typeof(RuntimeTypeHandle)])!;

    /// <summary>
    /// Generates or reuses a dynamic proxy instance for the given <typeparamref name="TPlugIn"/> interface.
    /// </summary>
    /// <typeparam name="TPlugIn">The plugin point interface type.</typeparam>
    /// <param name="manager">The plugin manager owning the proxy.</param>
    /// <returns>The proxy instance implementing <typeparamref name="TPlugIn"/> and <see cref="IPlugInContainer{TPlugIn}"/>.</returns>
    public static IPlugInContainer<TPlugIn> GenerateProxy<TPlugIn>(PlugInManager manager)
        where TPlugIn : class
    {
        var type = typeof(TPlugIn);
        if (!type.IsInterface)
        {
            throw new ArgumentException($"Generic type argument {type} is not an interface.");
        }

        if (type.GetCustomAttribute<PlugInPointAttribute>() is null)
        {
            throw new ArgumentException($"Generic type argument {type} is not marked with {typeof(PlugInPointAttribute)}.");
        }

        var proxyType = ProxyTypes.GetOrAdd(type, BuildProxyType<TPlugIn>);
        return (IPlugInContainer<TPlugIn>)Activator.CreateInstance(proxyType, manager)!;
    }

    private static Type BuildProxyType<TPlugIn>(Type interfaceType)
        where TPlugIn : class
    {
        var methods = CollectInterfaceMethods(interfaceType);
        foreach (var method in methods)
        {
            if (method.ReturnType != typeof(void)
                && method.ReturnType != typeof(Task)
                && method.ReturnType != typeof(ValueTask))
            {
                throw new ArgumentException($"Method {method.Name} of {interfaceType} has unsupported return type {method.ReturnType}.");
            }

            if (method.IsGenericMethodDefinition)
            {
                throw new ArgumentException($"Generic method {method.Name} of {interfaceType} is not supported.");
            }
        }

        EnsureAccessAllowed(interfaceType);

        var baseType = typeof(PlugInContainerBase<TPlugIn>);
        var uniqueSuffix = Guid.NewGuid().ToString("N");
        var proxyTypeName = $"HNMO.PlugIns.DynamicProxies.{interfaceType.Name.TrimStart('I')}Proxy_{uniqueSuffix}";
        var tb = ProxyModule.DefineType(
            proxyTypeName,
            TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed,
            baseType,
            [interfaceType]);

        var baseCtor = baseType.GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance,
            null,
            [typeof(PlugInManager)],
            null)!;
        var ctor = tb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(PlugInManager)]);
        var cil = ctor.GetILGenerator();
        cil.Emit(OpCodes.Ldarg_0);
        cil.Emit(OpCodes.Ldarg_1);
        cil.Emit(OpCodes.Call, baseCtor);
        cil.Emit(OpCodes.Ret);

        var syncDispatch = baseType.GetMethod("DispatchPlugInMethod", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var taskDispatch = baseType.GetMethod("DispatchPlugInTaskAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var valueTaskDispatch = baseType.GetMethod("DispatchPlugInValueTaskAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;

        foreach (var method in methods)
        {
            var parameters = method.GetParameters();
            var paramTypes = new Type[parameters.Length];
            var cancelEventArgsIndex = -1;
            for (var i = 0; i < parameters.Length; i++)
            {
                var paramType = parameters[i].ParameterType;
                if (paramType.IsByRef)
                {
                    throw new ArgumentException($"By-ref parameter {parameters[i].Name} in {interfaceType}.{method.Name} is not supported.");
                }

                paramTypes[i] = paramType;
                EnsureAccessAllowed(paramType);
                if (cancelEventArgsIndex < 0 && typeof(CancelEventArgs).IsAssignableFrom(paramType))
                {
                    cancelEventArgsIndex = i;
                }
            }

            var mb = tb.DefineMethod(
                method.Name,
                MethodAttributes.Public | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.Virtual,
                method.ReturnType,
                paramTypes);
            var il = mb.GetILGenerator();
            var argsLocal = il.DeclareLocal(typeof(object[]));
            il.Emit(OpCodes.Ldc_I4, parameters.Length);
            il.Emit(OpCodes.Newarr, typeof(object));
            il.Emit(OpCodes.Stloc, argsLocal);

            for (var i = 0; i < parameters.Length; i++)
            {
                il.Emit(OpCodes.Ldloc, argsLocal);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldarg, i + 1);
                if (paramTypes[i].IsValueType)
                {
                    il.Emit(OpCodes.Box, paramTypes[i]);
                }

                il.Emit(OpCodes.Stelem_Ref);
            }

            var dispatch = method.ReturnType == typeof(void)
                ? syncDispatch
                : method.ReturnType == typeof(Task)
                    ? taskDispatch
                    : valueTaskDispatch;

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldtoken, method);
            il.Emit(OpCodes.Ldtoken, method.DeclaringType!);
            il.Emit(OpCodes.Call, GetMethodFromHandleMethod);
            il.Emit(OpCodes.Castclass, typeof(MethodInfo));
            il.Emit(OpCodes.Ldloc, argsLocal);
            il.Emit(OpCodes.Ldc_I4, cancelEventArgsIndex);
            il.Emit(OpCodes.Call, dispatch);
            il.Emit(OpCodes.Ret);

            tb.DefineMethodOverride(mb, method);
        }

        return tb.CreateType();
    }

    private static List<MethodInfo> CollectInterfaceMethods(Type interfaceType)
    {
        var seen = new HashSet<MethodInfo>();
        var list = new List<MethodInfo>();
        foreach (var method in interfaceType.GetMethods())
        {
            if (seen.Add(method))
            {
                list.Add(method);
            }
        }

        foreach (var parent in interfaceType.GetInterfaces())
        {
            foreach (var method in parent.GetMethods())
            {
                if (seen.Add(method))
                {
                    list.Add(method);
                }
            }
        }

        return list;
    }

    private static void EnsureAccessAllowed(Type type)
    {
        if (type.Assembly is { IsDynamic: false } asm
            && IgnoredAssemblies.TryAdd(asm, 0))
        {
            var name = asm.GetName().Name;
            if (!string.IsNullOrEmpty(name))
            {
                ProxyAssembly.SetCustomAttribute(new CustomAttributeBuilder(IgnoresAccessChecksCtor.Value, [name]));
            }
        }

        if (type.IsGenericType)
        {
            foreach (var arg in type.GetGenericArguments())
            {
                EnsureAccessAllowed(arg);
            }
        }
        else if (type.HasElementType && type.GetElementType() is { } elem)
        {
            EnsureAccessAllowed(elem);
        }
    }

    private static ConstructorInfo CreateIgnoresAccessChecksAttributeCtor()
    {
        var tb = ProxyModule.DefineType(
            "System.Runtime.CompilerServices.IgnoresAccessChecksToAttribute",
            TypeAttributes.NotPublic | TypeAttributes.Class,
            typeof(Attribute));
        var field = tb.DefineField("_assemblyName", typeof(string), FieldAttributes.Private | FieldAttributes.InitOnly);
        var ctor = tb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(string)]);
        var il = ctor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(Attribute).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null)!);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, field);
        il.Emit(OpCodes.Ret);

        var usageCtor = typeof(AttributeUsageAttribute).GetConstructor([typeof(AttributeTargets)])!;
        var allowMultipleProp = typeof(AttributeUsageAttribute).GetProperty(nameof(AttributeUsageAttribute.AllowMultiple))!;
        tb.SetCustomAttribute(new CustomAttributeBuilder(usageCtor, [AttributeTargets.Assembly], [allowMultipleProp], [true]));
        tb.CreateType();
        return ctor;
    }
}
