// <copyright file="BroadcastProxyEmitter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Reflection;
    using System.Reflection.Emit;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Roslyn-free dynamic IL builder producing <see cref="PlugInContainerBase{TPlugIn}"/> broadcast proxies
    /// backed by compiled static callvirt thunks rather than runtime reflection invocation.
    /// </summary>
    internal static class BroadcastProxyEmitter
    {
        private const string DynamicAssemblyNamespace = "HNMO.PlugIns.DynamicProxies";

        private static readonly MethodInfo EmptyArgumentBufferGetter = typeof(Array)
            .GetMethod(nameof(Array.Empty), BindingFlags.Public | BindingFlags.Static)!
            .MakeGenericMethod(typeof(object));

        private static readonly ConcurrentDictionary<Type, Type> EmittedProxyByContract = new ConcurrentDictionary<Type, Type>();
        private static long _moduleCounter;

        private enum BroadcastReturnKind : byte
        {
            VoidSync = 0,
            TaskAsync = 1,
            ValueTaskAsync = 2,
        }

        public static IPlugInContainer<TPlugIn> CreateProxy<TPlugIn>(PlugInManager manager, ILoggerFactory loggerFactory)
            where TPlugIn : class
        {
            var generatedType = GetOrCreateProxyType(typeof(TPlugIn));
            return (IPlugInContainer<TPlugIn>)Activator.CreateInstance(generatedType, manager, loggerFactory)!;
        }

        public static Type GetOrCreateProxyType(Type interfaceType)
        {
            var contractType = interfaceType ?? throw new ArgumentNullException(nameof(interfaceType));
            var validatedSlots = InspectAndValidateContract(contractType);
            return EmittedProxyByContract.GetOrAdd(contractType, _ => BuildProxyClass(contractType, validatedSlots));
        }

        private static ContractMethodSlot[] InspectAndValidateContract(Type contractType)
        {
            if (!contractType.IsInterface)
            {
                throw new ArgumentException(
                    $"Broadcast contract '{contractType.FullName}' must be an interface type.",
                    nameof(contractType));
            }

            if (contractType.GetCustomAttribute<PlugInPointAttribute>() is null)
            {
                throw new ArgumentException(
                    $"Broadcast contract '{contractType.FullName}' is missing [{nameof(PlugInPointAttribute)}].",
                    nameof(contractType));
            }

            var rawMethods = GatherHierarchyMethods(contractType);
            var slots = new ContractMethodSlot[rawMethods.Count];

            for (var index = 0; index < rawMethods.Count; index++)
            {
                var candidateMethod = rawMethods[index];
                if (candidateMethod.IsGenericMethodDefinition)
                {
                    throw new ArgumentException(
                        $"Generic broadcast method '{contractType.Name}.{candidateMethod.Name}' is not supported.",
                        nameof(contractType));
                }

                var returnKind = ClassifyReturnType(contractType, candidateMethod);
                var parameters = candidateMethod.GetParameters();
                var parameterTypes = new Type[parameters.Length];
                var firstCancelOffset = -1;

                for (var paramIdx = 0; paramIdx < parameters.Length; paramIdx++)
                {
                    var paramType = parameters[paramIdx].ParameterType;
                    if (paramType.IsByRef)
                    {
                        throw new ArgumentException(
                            $"By-ref parameter '{parameters[paramIdx].Name}' on '{contractType.Name}.{candidateMethod.Name}' is not supported.",
                            nameof(contractType));
                    }

                    parameterTypes[paramIdx] = paramType;
                    if (firstCancelOffset < 0 && typeof(CancelEventArgs).IsAssignableFrom(paramType))
                    {
                        firstCancelOffset = paramIdx;
                    }
                }

                slots[index] = new ContractMethodSlot(
                    index,
                    candidateMethod,
                    parameterTypes,
                    firstCancelOffset,
                    returnKind,
                    ResolveDelegateType(contractType, returnKind));
            }

            return slots;
        }

        private static BroadcastReturnKind ClassifyReturnType(Type contractType, MethodInfo method)
        {
            var returnType = method.ReturnType;
            if (returnType == typeof(void))
            {
                return BroadcastReturnKind.VoidSync;
            }

            if (returnType == typeof(Task))
            {
                return BroadcastReturnKind.TaskAsync;
            }

            if (returnType == typeof(ValueTask))
            {
                return BroadcastReturnKind.ValueTaskAsync;
            }

            throw new ArgumentException(
                $"Method '{contractType.Name}.{method.Name}' returns unsupported type '{returnType.FullName}'; expected void, Task, or ValueTask.",
                nameof(contractType));
        }

        private static Type ResolveDelegateType(Type contractType, BroadcastReturnKind returnKind)
        {
            return returnKind switch
            {
                BroadcastReturnKind.VoidSync => typeof(Action<,>).MakeGenericType(contractType, typeof(object?[])),
                BroadcastReturnKind.TaskAsync => typeof(Func<,,>).MakeGenericType(contractType, typeof(object?[]), typeof(Task)),
                _ => typeof(Func<,,>).MakeGenericType(contractType, typeof(object?[]), typeof(ValueTask)),
            };
        }

        private static List<MethodInfo> GatherHierarchyMethods(Type rootInterface)
        {
            var orderedMethods = new List<MethodInfo>();
            var visitedSignatures = new HashSet<string>(StringComparer.Ordinal);

            AppendDeclaredMethods(rootInterface, orderedMethods, visitedSignatures);
            var inherited = rootInterface.GetInterfaces();
            for (var index = 0; index < inherited.Length; index++)
            {
                AppendDeclaredMethods(inherited[index], orderedMethods, visitedSignatures);
            }

            return orderedMethods;
        }

        private static void AppendDeclaredMethods(
            Type sourceInterface,
            List<MethodInfo> destination,
            HashSet<string> visitedSignatures)
        {
            var declared = sourceInterface.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            for (var index = 0; index < declared.Length; index++)
            {
                var method = declared[index];
                if (visitedSignatures.Add(FormatMethodIdentity(method)))
                {
                    destination.Add(method);
                }
            }
        }

        private static string FormatMethodIdentity(MethodInfo method)
        {
            var parameters = method.GetParameters();
            var builder = new StringBuilder(64);
            builder.Append(method.ReturnType.FullName ?? method.ReturnType.Name)
                .Append(':')
                .Append(method.Name)
                .Append('(');

            for (var index = 0; index < parameters.Length; index++)
            {
                if (index > 0)
                {
                    builder.Append(',');
                }

                var paramType = parameters[index].ParameterType;
                builder.Append(paramType.FullName ?? paramType.Name);
            }

            builder.Append(')');
            return builder.ToString();
        }

        private static Type BuildProxyClass(Type contractType, ContractMethodSlot[] slots)
        {
            var sequenceNumber = Interlocked.Increment(ref _moduleCounter);
            var dynamicAsmName = new AssemblyName($"{DynamicAssemblyNamespace}.Module{sequenceNumber}");
            var asmBuilder = AssemblyBuilder.DefineDynamicAssembly(dynamicAsmName, AssemblyBuilderAccess.Run);
            var modBuilder = asmBuilder.DefineDynamicModule($"{dynamicAsmName.Name}.dll");

            GrantInternalVisibility(asmBuilder, modBuilder, contractType, slots);

            var containerBaseType = typeof(PlugInContainerBase<>).MakeGenericType(contractType);
            var generatedClassName = $"BroadcastProxy_{contractType.Name}_{contractType.GUID:N}";
            var proxyBuilder = modBuilder.DefineType(
                generatedClassName,
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class,
                containerBaseType,
                new[] { contractType });

            DefineForwardingConstructor(proxyBuilder, containerBaseType);

            var syncRunner = containerBaseType.GetMethod("ExecuteSyncBroadcast", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var taskRunner = containerBaseType.GetMethod("ExecuteTaskBroadcastAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var valueTaskRunner = containerBaseType.GetMethod("ExecuteValueTaskBroadcastAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

            for (var index = 0; index < slots.Length; index++)
            {
                var slot = slots[index];
                var delegateField = proxyBuilder.DefineField(
                    slot.DelegateFieldName,
                    slot.DelegateFieldType,
                    FieldAttributes.Private | FieldAttributes.Static);

                DefineStaticCallvirtThunk(proxyBuilder, contractType, slot);

                var runnerMethod = slot.ReturnKind switch
                {
                    BroadcastReturnKind.VoidSync => syncRunner,
                    BroadcastReturnKind.TaskAsync => taskRunner,
                    _ => valueTaskRunner,
                };

                DefineInterfaceBridgeMethod(proxyBuilder, slot, delegateField, runnerMethod);
            }

            var finalizedProxyType = proxyBuilder.CreateType()!;
            PopulateCompiledThunkFields(finalizedProxyType, slots);
            return finalizedProxyType;
        }

        private static void PopulateCompiledThunkFields(Type finalizedProxyType, ContractMethodSlot[] slots)
        {
            for (var index = 0; index < slots.Length; index++)
            {
                var slot = slots[index];
                var thunkInfo = finalizedProxyType.GetMethod(slot.ThunkMethodName, BindingFlags.Static | BindingFlags.NonPublic)!;
                var boundThunk = thunkInfo.CreateDelegate(slot.DelegateFieldType);
                finalizedProxyType
                    .GetField(slot.DelegateFieldName, BindingFlags.Static | BindingFlags.NonPublic)!
                    .SetValue(null, boundThunk);
            }
        }

        private static void DefineForwardingConstructor(TypeBuilder proxyBuilder, Type containerBaseType)
        {
            var signature = new[] { typeof(PlugInManager), typeof(ILoggerFactory) };
            var parentCtor = containerBaseType.GetConstructor(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                binder: null,
                types: signature,
                modifiers: null)!;

            var ctorBuilder = proxyBuilder.DefineConstructor(
                MethodAttributes.Public,
                CallingConventions.Standard,
                signature);

            var ilStream = ctorBuilder.GetILGenerator();
            ilStream.Emit(OpCodes.Ldarg_0);
            ilStream.Emit(OpCodes.Ldarg_1);
            ilStream.Emit(OpCodes.Ldarg_2);
            ilStream.Emit(OpCodes.Call, parentCtor);
            ilStream.Emit(OpCodes.Ret);
        }

        private static void DefineStaticCallvirtThunk(
            TypeBuilder proxyBuilder,
            Type contractType,
            ContractMethodSlot slot)
        {
            var thunkBuilder = proxyBuilder.DefineMethod(
                slot.ThunkMethodName,
                MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig,
                slot.ContractMethod.ReturnType,
                new[] { contractType, typeof(object?[]) });

            var ilStream = thunkBuilder.GetILGenerator();
            ilStream.Emit(OpCodes.Ldarg_0);

            if (slot.ContractMethod.DeclaringType is { } ownerInterface && ownerInterface != contractType)
            {
                ilStream.Emit(OpCodes.Castclass, ownerInterface);
            }

            for (var paramIdx = 0; paramIdx < slot.ParameterTypes.Length; paramIdx++)
            {
                ilStream.Emit(OpCodes.Ldarg_1);
                ilStream.Emit(OpCodes.Ldc_I4, paramIdx);
                ilStream.Emit(OpCodes.Ldelem_Ref);
                ilStream.Emit(OpCodes.Unbox_Any, slot.ParameterTypes[paramIdx]);
            }

            ilStream.Emit(OpCodes.Callvirt, slot.ContractMethod);
            ilStream.Emit(OpCodes.Ret);
        }

        private static void DefineInterfaceBridgeMethod(
            TypeBuilder proxyBuilder,
            ContractMethodSlot slot,
            FieldBuilder delegateField,
            MethodInfo runnerMethod)
        {
            var bridgeBuilder = proxyBuilder.DefineMethod(
                slot.BridgeMethodName,
                MethodAttributes.Private | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.Virtual | MethodAttributes.Final,
                slot.ContractMethod.ReturnType,
                slot.ParameterTypes);

            var ilStream = bridgeBuilder.GetILGenerator();
            var argBufferLocal = ilStream.DeclareLocal(typeof(object?[]));

            if (slot.ParameterTypes.Length == 0)
            {
                ilStream.Emit(OpCodes.Call, EmptyArgumentBufferGetter);
                ilStream.Emit(OpCodes.Stloc, argBufferLocal);
            }
            else
            {
                ilStream.Emit(OpCodes.Ldc_I4, slot.ParameterTypes.Length);
                ilStream.Emit(OpCodes.Newarr, typeof(object));
                ilStream.Emit(OpCodes.Stloc, argBufferLocal);

                for (var paramIdx = 0; paramIdx < slot.ParameterTypes.Length; paramIdx++)
                {
                    var currentType = slot.ParameterTypes[paramIdx];
                    ilStream.Emit(OpCodes.Ldloc, argBufferLocal);
                    ilStream.Emit(OpCodes.Ldc_I4, paramIdx);
                    ilStream.Emit(OpCodes.Ldarg, paramIdx + 1);
                    if (currentType.IsValueType || currentType.IsGenericParameter)
                    {
                        ilStream.Emit(OpCodes.Box, currentType);
                    }

                    ilStream.Emit(OpCodes.Stelem_Ref);
                }
            }

            ilStream.Emit(OpCodes.Ldarg_0);
            ilStream.Emit(OpCodes.Ldsfld, delegateField);
            ilStream.Emit(OpCodes.Ldloc, argBufferLocal);

            if (slot.FirstCancelParamOffset >= 0)
            {
                ilStream.Emit(OpCodes.Ldarg, slot.FirstCancelParamOffset + 1);
            }
            else
            {
                ilStream.Emit(OpCodes.Ldnull);
            }

            ilStream.Emit(OpCodes.Call, runnerMethod);
            ilStream.Emit(OpCodes.Ret);

            proxyBuilder.DefineMethodOverride(bridgeBuilder, slot.ContractMethod);
        }

        private static void GrantInternalVisibility(
            AssemblyBuilder asmBuilder,
            ModuleBuilder modBuilder,
            Type contractType,
            ContractMethodSlot[] slots)
        {
            var targetAssemblies = new HashSet<string>(StringComparer.Ordinal);
            var visitedTypes = new HashSet<Type>();
            CollectTypeAssemblies(contractType, targetAssemblies, visitedTypes);
            CollectTypeAssemblies(typeof(PlugInContainerBase<>), targetAssemblies, visitedTypes);

            var inheritedInterfaces = contractType.GetInterfaces();
            for (var index = 0; index < inheritedInterfaces.Length; index++)
            {
                CollectTypeAssemblies(inheritedInterfaces[index], targetAssemblies, visitedTypes);
            }

            for (var slotIdx = 0; slotIdx < slots.Length; slotIdx++)
            {
                var slot = slots[slotIdx];
                CollectTypeAssemblies(slot.ContractMethod.ReturnType, targetAssemblies, visitedTypes);
                for (var paramIdx = 0; paramIdx < slot.ParameterTypes.Length; paramIdx++)
                {
                    CollectTypeAssemblies(slot.ParameterTypes[paramIdx], targetAssemblies, visitedTypes);
                }
            }

            if (targetAssemblies.Count == 0)
            {
                return;
            }

            var bypassAttrCtor = EmitBypassVisibilityAttribute(modBuilder);
            foreach (var assemblySimpleName in targetAssemblies)
            {
                asmBuilder.SetCustomAttribute(new CustomAttributeBuilder(bypassAttrCtor, new object[] { assemblySimpleName }));
            }
        }

        private static void CollectTypeAssemblies(
            Type inspectedType,
            HashSet<string> targetAssemblies,
            HashSet<Type> visitedTypes)
        {
            if (!visitedTypes.Add(inspectedType))
            {
                return;
            }

            var simpleName = inspectedType.Assembly.GetName().Name;
            if (!string.IsNullOrEmpty(simpleName))
            {
                targetAssemblies.Add(simpleName);
            }

            if (inspectedType.HasElementType && inspectedType.GetElementType() is { } elementType)
            {
                CollectTypeAssemblies(elementType, targetAssemblies, visitedTypes);
            }

            if (inspectedType.IsGenericType)
            {
                var typeArgs = inspectedType.GetGenericArguments();
                for (var index = 0; index < typeArgs.Length; index++)
                {
                    CollectTypeAssemblies(typeArgs[index], targetAssemblies, visitedTypes);
                }
            }

            if (!inspectedType.IsGenericParameter && inspectedType.DeclaringType is { } enclosingType)
            {
                CollectTypeAssemblies(enclosingType, targetAssemblies, visitedTypes);
            }
        }

        private static ConstructorInfo EmitBypassVisibilityAttribute(ModuleBuilder modBuilder)
        {
            var attrBuilder = modBuilder.DefineType(
                "System.Runtime.CompilerServices.IgnoresAccessChecksToAttribute",
                TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.Class,
                typeof(Attribute));

            var parentAttrCtor = typeof(Attribute).GetConstructor(
                BindingFlags.NonPublic | BindingFlags.Instance,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null)!;

            var ctorBuilder = attrBuilder.DefineConstructor(
                MethodAttributes.Public,
                CallingConventions.Standard,
                new[] { typeof(string) });

            var ilStream = ctorBuilder.GetILGenerator();
            ilStream.Emit(OpCodes.Ldarg_0);
            ilStream.Emit(OpCodes.Call, parentAttrCtor);
            ilStream.Emit(OpCodes.Ret);

            var builtAttribute = attrBuilder.CreateType()!;
            return builtAttribute.GetConstructor(new[] { typeof(string) })!;
        }

        private sealed record ContractMethodSlot(
            int SlotOrdinal,
            MethodInfo ContractMethod,
            Type[] ParameterTypes,
            int FirstCancelParamOffset,
            BroadcastReturnKind ReturnKind,
            Type DelegateFieldType)
        {
            public string DelegateFieldName => $"_thunkSlot{this.SlotOrdinal}";

            public string ThunkMethodName => $"InvokeTarget_{this.SlotOrdinal}";

            public string BridgeMethodName => $"Bridge_{this.ContractMethod.Name}_{this.SlotOrdinal}";
        }
    }
}
