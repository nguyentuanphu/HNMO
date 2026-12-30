// <copyright file="JsonConverterRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json.Serialization;
    using System.Threading;

    /// <summary>
    /// Synchronized global registry of custom <see cref="JsonConverter"/> instances appended when
    /// serializing or deserializing plug-in custom configurations.
    /// </summary>
    public static class JsonConverterRegistry
    {
        private static readonly Lock Gate = new();
        private static readonly List<JsonConverter> Registered = new();
        private static JsonConverter[] _snapshot = Array.Empty<JsonConverter>();
        private static int _version;

        /// <summary>
        /// Gets a point-in-time snapshot of all registered converters.
        /// </summary>
        public static IReadOnlyList<JsonConverter> Converters => Volatile.Read(ref _snapshot);

        /// <summary>
        /// Gets the monotonically increasing registry version, incremented on every registration or clear.
        /// </summary>
        public static int Version => Volatile.Read(ref _version);

        /// <summary>
        /// Registers a converter for plug-in custom configuration JSON serialization.
        /// </summary>
        /// <param name="converter">The converter to register.</param>
        public static void RegisterConverter(JsonConverter converter)
        {
            ArgumentNullException.ThrowIfNull(converter);

            lock (Gate)
            {
                Registered.Add(converter);
                Volatile.Write(ref _snapshot, Registered.ToArray());
                Volatile.Write(ref _version, _version + 1);
            }
        }

        /// <summary>
        /// Registers a converter of type <typeparamref name="TConverter"/> if none of that type is already registered.
        /// </summary>
        /// <typeparam name="TConverter">The converter type to register.</typeparam>
        /// <param name="factory">Creates the converter instance when not yet registered.</param>
        public static void RegisterConverterIfMissing<TConverter>(Func<TConverter> factory)
            where TConverter : JsonConverter
        {
            ArgumentNullException.ThrowIfNull(factory);

            lock (Gate)
            {
                for (var i = 0; i < Registered.Count; i++)
                {
                    if (Registered[i] is TConverter)
                    {
                        return;
                    }
                }

                Registered.Add(factory());
                Volatile.Write(ref _snapshot, Registered.ToArray());
                Volatile.Write(ref _version, _version + 1);
            }
        }

        /// <summary>
        /// Removes all registered converters.
        /// </summary>
        public static void ClearConverters()
        {
            lock (Gate)
            {
                Registered.Clear();
                Volatile.Write(ref _snapshot, Array.Empty<JsonConverter>());
                Volatile.Write(ref _version, _version + 1);
            }
        }
    }
}
