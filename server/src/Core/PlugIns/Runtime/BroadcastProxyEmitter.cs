// <copyright file="BroadcastProxyEmitter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Linq;
    using System.Reflection;
    using System.Reflection.Emit;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Roslyn-free IL-emission generator for broadcast plug-in point dispatch proxies.
    /// Emitted proxies derive from <see cref="PlugInContainerBase{TPlugIn}"/> and isolate per-plug-in
    /// exceptions while honoring <see cref="CancelEventArgs"/> short-circuiting.
    /// </summary>
    internal static class BroadcastProxyEmitter
    {
        private const string DynamicAssemblyPrefix = "HNMO.PlugIns.DynamicProxies";
        private static readonly ConcurrentDictionary<Type, Type> ProxyTypeCache = new();
        private static long _sequence;

        public static IPlugInContainer<TPlugIn> CreateProxy<TPlugIn>(PlugInManager manager, ILoggerFactory loggerFactory)
            where TPlugIn : class
        {
            var proxyType = GetOrCreateProxyType(typeof(TPlugIn));
            return (IPlugInContainer<TPlugIn>)Activator.CreateInstance(proxyType, manager, loggerFactory)!;
        }

        public static Type GetOrCreateProxyType(Type interfaceType)
        {
            ArgumentNullException.ThrowIfNull(interfaceType);
            ValidateInterface(interfaceType);

            return ProxyTypeCache.GetOrAdd(interfaceType, static iface => EmitProxyType(iface));
        }

        private static void ValidateInterface(Type interfaceType)
        {
            if (!interfaceType.IsInterface)
            {
                throw new ArgumentException($"Plug-in point type '{interfaceType.FullName}' must be an interface.", nameof(interfaceType));
            }

            if (interfaceType.GetCustomAttribute<PlugInPointAttribute>() is null)
            {
                throw new ArgumentException($"Interface '{interfaceType.FullName}' must be decorated with [{nameof(PlugInPointAttribute)}].", nameof(interfaceType));
            }

            foreach (var method in CollectInterfaceMethods(interfaceType))
            {
                if (method.IsGenericMethodDefinition)
                {
                    throw new ArgumentException($"Plug-in point method '{interfaceType.Name}.{method.Name}' cannot be generic.", nameof(interfaceType));
                }

                if (method.ReturnType != typeof(void)
                    && method.ReturnType != typeof(Task)
                    && method.ReturnType != typeof(ValueTask))
                {
                    throw new ArgumentException(
                        $"Plug-in point method '{interfaceType.Name}.{method.Name}' has unsupported return type '{method.ReturnType.FullName}'. Only void, Task, and ValueTask are supported.",
                        nameof(interfaceType));
                }

                foreach (var parameter in method.GetParameters())
                {
                    if (parameter.ParameterType.IsByRef)
                    {
                        throw new ArgumentException(
                            $"Plug-in point method '{interfaceType.Name}.{method.Name}' has unsupported by-ref parameter '{parameter.Name}'.",
                            nameof(interfaceType));
                    }
                }
            }
        }

        private static MethodInfo[] CollectInterfaceMethods(Type interfaceType)
        {
            var methods = new List<MethodInfo>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var interfaces = new List<Type> { interfaceType };
            interfaces.AddRange(interfaceType.GetInterfaces());

            foreach (var iface in interfaces)
            {
                foreach (var method in iface.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                {
                    var key = BuildSignatureKey(method);
                    if (seen.Add(key))
                    {
                        methods.Add(method);
                    }
                }
            }

            return methods.ToArray();
        }

        private static string BuildSignatureKey(MethodInfo method)
        {
            var parameters = string.Join(",", method.GetParameters().Select(static p => p.ParameterType.FullName ?? p.ParameterType.Name));
            return $"{method.ReturnType.FullName}|{method.Name}({parameters})";
        }

        private static Type EmitProxyType(Type interfaceType)
        {
            var id = Interlocked.Increment(ref _sequence);
            var assemblyName = new AssemblyName($"{DynamicAssemblyPrefix}.{id}");
            var assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(assemblyName, AssemblyBuilderAccess.Run);
            var moduleBuilder = assemblyBuilder.DefineDynamicModule($"{assemblyName.Name}.dll");

            var methods = CollectInterfaceMethods(interfaceType);
            ApplyIgnoresAccessChecks(assemblyBuilder, moduleBuilder, interfaceType, methods);

            var baseType = typeof(PlugInContainerBase<>).MakeGenericType(interfaceType);
            var proxyTypeName = $"{interfaceType.Name}Proxy_{interfaceType.GUID:N}";
            var typeBuilder = moduleBuilder.DefineType(
                proxyTypeName,
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class,
                baseType,
                new[] { interfaceType });

            var methodsField = typeBuilder.DefineField(
                "_dispatchedMethods",
                typeof(MethodInfo[]),
                FieldAttributes.Private | FieldAttributes.Static);

            EmitConstructor(typeBuilder, baseType);

            var dispatchVoid = baseType.GetMethod("DispatchVoid", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var dispatchTask = baseType.GetMethod("DispatchTaskAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var dispatchValueTask = baseType.GetMethod("DispatchValueTaskAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

            for (var i = 0; i < methods.Length; i++)
            {
                var method = methods[i];
                var helper = method.ReturnType == typeof(void)
                    ? dispatchVoid
                    : method.ReturnType == typeof(Task)
                        ? dispatchTask
                        : dispatchValueTask;
                EmitDispatchMethod(typeBuilder, method, i, methodsField, helper);
            }

            var createdType = typeBuilder.CreateType()!;
            createdType.GetField("_dispatchedMethods", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, methods);
            return createdType;
        }

        private static void ApplyIgnoresAccessChecks(
            AssemblyBuilder assemblyBuilder,
            ModuleBuilder moduleBuilder,
            Type interfaceType,
            MethodInfo[] methods)
        {
            var assemblyNames = new HashSet<string>(StringComparer.Ordinal);
            AddAssemblyName(assemblyNames, interfaceType.Assembly);
            AddAssemblyName(assemblyNames, typeof(PlugInContainerBase<>).Assembly);

            foreach (var baseInterface in interfaceType.GetInterfaces())
            {
                AddAssemblyName(assemblyNames, baseInterface.Assembly);
            }

            foreach (var method in methods)
            {
                AddAssemblyName(assemblyNames, method.ReturnType.Assembly);
                foreach (var param in method.GetParameters())
                {
                    AddAssemblyName(assemblyNames, param.ParameterType.Assembly);
                }
            }

            if (assemblyNames.Count == 0)
            {
                return;
            }

            var attrTypeBuilder = moduleBuilder.DefineType(
                "System.Runtime.CompilerServices.IgnoresAccessChecksToAttribute",
                TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.Class,
                typeof(Attribute));
            var baseAttrCtor = typeof(Attribute).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null)!;
            var attrCtorBuilder = attrTypeBuilder.DefineConstructor(
                MethodAttributes.Public,
                CallingConventions.Standard,
                new[] { typeof(string) });
            var attrIl = attrCtorBuilder.GetILGenerator();
            attrIl.Emit(OpCodes.Ldarg_0);
            attrIl.Emit(OpCodes.Call, baseAttrCtor);
            attrIl.Emit(OpCodes.Ret);

            var attrType = attrTypeBuilder.CreateType()!;
            var attrCtor = attrType.GetConstructor(new[] { typeof(string) })!;

            foreach (var name in assemblyNames)
            {
                assemblyBuilder.SetCustomAttribute(new CustomAttributeBuilder(attrCtor, new object[] { name }));
            }
        }

        private static void AddAssemblyName(HashSet<string> target, Assembly assembly)
        {
            var name = assembly.GetName().Name;
            if (!string.IsNullOrEmpty(name))
            {
                target.Add(name);
            }
        }

        private static void EmitConstructor(TypeBuilder typeBuilder, Type baseType)
        {
            var baseCtor = baseType.GetConstructor(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                new[] { typeof(PlugInManager), typeof(ILoggerFactory) },
                null)!;

            var ctor = typeBuilder.DefineConstructor(
                MethodAttributes.Public,
                CallingConventions.Standard,
                new[] { typeof(PlugInManager), typeof(ILoggerFactory) });

            var il = ctor.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Call, baseCtor);
            il.Emit(OpCodes.Ret);
        }

        private static void EmitDispatchMethod(
            TypeBuilder typeBuilder,
            MethodInfo interfaceMethod,
            int methodIndex,
            FieldBuilder methodsField,
            MethodInfo dispatchHelper)
        {
            var parameters = interfaceMethod.GetParameters();
            var parameterTypes = parameters.Select(static p => p.ParameterType).ToArray();
            var cancelArgIndex = -1;
            for (var p = 0; p < parameters.Length; p++)
            {
                if (typeof(CancelEventArgs).IsAssignableFrom(parameters[p].ParameterType))
                {
                    cancelArgIndex = p;
                    break;
                }
            }

            var methodName = $"{interfaceMethod.DeclaringType?.Name ?? "Interface"}_{interfaceMethod.Name}_{methodIndex}";
            var methodBuilder = typeBuilder.DefineMethod(
                methodName,
                MethodAttributes.Private | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.Virtual | MethodAttributes.Final,
                interfaceMethod.ReturnType,
                parameterTypes);

            var il = methodBuilder.GetILGenerator();
            var argsLocal = il.DeclareLocal(typeof(object[]));

            il.Emit(OpCodes.Ldc_I4, parameters.Length);
            il.Emit(OpCodes.Newarr, typeof(object));
            il.Emit(OpCodes.Stloc, argsLocal);

            for (var p = 0; p < parameters.Length; p++)
            {
                il.Emit(OpCodes.Ldloc, argsLocal);
                il.Emit(OpCodes.Ldc_I4, p);
                il.Emit(OpCodes.Ldarg, p + 1);
                if (parameters[p].ParameterType.IsValueType || parameters[p].ParameterType.IsGenericParameter)
                {
                    il.Emit(OpCodes.Box, parameters[p].ParameterType);
                }

                il.Emit(OpCodes.Stelem_Ref);
            }

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldsfld, methodsField);
            il.Emit(OpCodes.Ldc_I4, methodIndex);
            il.Emit(OpCodes.Ldelem_Ref);
            il.Emit(OpCodes.Ldloc, argsLocal);

            if (cancelArgIndex >= 0)
            {
                il.Emit(OpCodes.Ldarg, cancelArgIndex + 1);
            }
            else
            {
                il.Emit(OpCodes.Ldnull);
            }

            il.Emit(OpCodes.Call, dispatchHelper);
            il.Emit(OpCodes.Ret);

            typeBuilder.DefineMethodOverride(methodBuilder, interfaceMethod);
        }
    }
}
