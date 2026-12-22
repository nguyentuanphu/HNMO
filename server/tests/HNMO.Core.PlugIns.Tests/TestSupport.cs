// <copyright file="TestSupport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns.Tests
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using System.Reflection.Emit;
    using System.Runtime.InteropServices;
    using Microsoft.Extensions.Logging;

    internal sealed class RecordingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();

        public IReadOnlyList<LogEntry> Entries => this._entries.ToArray();

        public bool HasWarningContaining(string fragment) =>
            this._entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains(fragment, StringComparison.OrdinalIgnoreCase));

        public bool HasErrorContaining(string fragment) =>
            this._entries.Any(e => e.Level == LogLevel.Error && e.Message.Contains(fragment, StringComparison.OrdinalIgnoreCase));

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(categoryName, this._entries);

        public void Dispose()
        {
        }

        internal sealed record LogEntry(string Category, LogLevel Level, string Message, Exception? Exception);

        private sealed class RecordingLogger : ILogger
        {
            private readonly string _category;
            private readonly ConcurrentQueue<LogEntry> _entries;

            public RecordingLogger(string category, ConcurrentQueue<LogEntry> entries)
            {
                this._category = category;
                this._entries = entries;
            }

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                this._entries.Enqueue(new LogEntry(this._category, logLevel, formatter(state, exception), exception));
            }
        }
    }

    internal sealed class RecordingLoggerFactory : ILoggerFactory
    {
        public RecordingLoggerProvider Provider { get; } = new();

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => this.Provider.CreateLogger(categoryName);

        public void Dispose()
        {
        }
    }

    internal sealed class EmptyServiceProvider : IServiceProvider
    {
        public static readonly EmptyServiceProvider Instance = new();

        public object? GetService(Type serviceType) => null;
    }

    internal sealed class MutableClientVersionProvider : IClientVersionProvider
    {
        private ClientVersion _clientVersion;

        public MutableClientVersionProvider(ClientVersion initial)
        {
            this._clientVersion = initial;
        }

        public event EventHandler? ClientVersionChanged;

        public ClientVersion ClientVersion
        {
            get => this._clientVersion;
            set
            {
                this._clientVersion = value;
                this.ClientVersionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    internal static class DynamicTestAssemblyFactory
    {
        public static Assembly CreateAssemblyWithDuplicateGuids(string assemblyName, string sharedGuid)
        {
            var builder = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.Run);
            var module = builder.DefineDynamicModule($"{assemblyName}.dll");
            DefinePlugInClass(module, "DuplicatePlugInA", sharedGuid);
            DefinePlugInClass(module, "DuplicatePlugInB", sharedGuid);
            return builder;
        }

        public static Type DefinePlugInClass(ModuleBuilder module, string typeName, string guid)
        {
            var typeBuilder = module.DefineType(typeName, TypeAttributes.Public | TypeAttributes.Class);
            var plugInAttrCtor = typeof(PlugInAttribute).GetConstructor(Type.EmptyTypes)!;
            typeBuilder.SetCustomAttribute(new CustomAttributeBuilder(plugInAttrCtor, Array.Empty<object>()));
            var guidAttrCtor = typeof(GuidAttribute).GetConstructor(new[] { typeof(string) })!;
            typeBuilder.SetCustomAttribute(new CustomAttributeBuilder(guidAttrCtor, new object[] { guid }));
            return typeBuilder.CreateType()!;
        }
    }
}
