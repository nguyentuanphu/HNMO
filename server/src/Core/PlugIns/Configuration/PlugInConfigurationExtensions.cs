// <copyright file="PlugInConfigurationExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// JSON serialization helpers for <see cref="PlugInConfiguration.CustomConfiguration"/>.
    /// </summary>
    public static class PlugInConfigurationExtensions
    {
        /// <summary>
        /// Deserializes <see cref="PlugInConfiguration.CustomConfiguration"/> into <typeparamref name="T"/>,
        /// returning <see langword="null"/> when the payload is null, empty, or whitespace.
        /// </summary>
        /// <typeparam name="T">The expected configuration model type.</typeparam>
        /// <param name="configuration">The plug-in configuration model.</param>
        /// <returns>The deserialized object, or <see langword="null"/>.</returns>
        public static T? GetConfiguration<T>(this PlugInConfiguration configuration)
            where T : class
        {
            return configuration.GetConfiguration<T>(null);
        }

        /// <summary>
        /// Deserializes <see cref="PlugInConfiguration.CustomConfiguration"/> into <typeparamref name="T"/>,
        /// returning <see langword="null"/> when the payload is null, empty, or whitespace.
        /// </summary>
        /// <typeparam name="T">The expected configuration model type.</typeparam>
        /// <param name="configuration">The plug-in configuration model.</param>
        /// <param name="referenceHandler">Optional JSON reference handler.</param>
        /// <returns>The deserialized object, or <see langword="null"/>.</returns>
        public static T? GetConfiguration<T>(this PlugInConfiguration configuration, ReferenceHandler? referenceHandler)
            where T : class
        {
            return configuration.GetConfiguration(typeof(T), referenceHandler) as T;
        }

        /// <summary>
        /// Deserializes <see cref="PlugInConfiguration.CustomConfiguration"/> into <paramref name="configurationType"/>,
        /// returning <see langword="null"/> when the payload is null, empty, or whitespace.
        /// </summary>
        /// <param name="configuration">The plug-in configuration model.</param>
        /// <param name="configurationType">The expected configuration model type.</param>
        /// <param name="referenceHandler">Optional JSON reference handler.</param>
        /// <returns>The deserialized object, or <see langword="null"/>.</returns>
        public static object? GetConfiguration(
            this PlugInConfiguration configuration,
            Type configurationType,
            ReferenceHandler? referenceHandler = null)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(configurationType);

            if (string.IsNullOrWhiteSpace(configuration.CustomConfiguration))
            {
                return null;
            }

            var options = CreateSerializerOptions(writeIndented: false, referenceHandler);
            return JsonSerializer.Deserialize(configuration.CustomConfiguration, configurationType, options);
        }

        /// <summary>
        /// Serializes <paramref name="customConfiguration"/> as indented JSON into <see cref="PlugInConfiguration.CustomConfiguration"/>.
        /// </summary>
        /// <typeparam name="T">The configuration model type.</typeparam>
        /// <param name="configuration">The plug-in configuration model.</param>
        /// <param name="customConfiguration">The configuration object to serialize, or <see langword="null"/> to clear.</param>
        /// <param name="referenceHandler">Optional JSON reference handler.</param>
        public static void SetConfiguration<T>(
            this PlugInConfiguration configuration,
            T? customConfiguration,
            ReferenceHandler? referenceHandler = null)
            where T : class
        {
            configuration.SetConfiguration((object?)customConfiguration, referenceHandler);
        }

        /// <summary>
        /// Serializes <paramref name="customConfiguration"/> as indented JSON into <see cref="PlugInConfiguration.CustomConfiguration"/>.
        /// </summary>
        /// <param name="configuration">The plug-in configuration model.</param>
        /// <param name="customConfiguration">The configuration object to serialize, or <see langword="null"/> to clear.</param>
        /// <param name="referenceHandler">Optional JSON reference handler.</param>
        public static void SetConfiguration(
            this PlugInConfiguration configuration,
            object? customConfiguration,
            ReferenceHandler? referenceHandler = null)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            if (customConfiguration is null)
            {
                configuration.CustomConfiguration = null;
                return;
            }

            var options = CreateSerializerOptions(writeIndented: true, referenceHandler);
            configuration.CustomConfiguration = JsonSerializer.Serialize(customConfiguration, customConfiguration.GetType(), options);
        }

        private static JsonSerializerOptions CreateSerializerOptions(bool writeIndented, ReferenceHandler? referenceHandler)
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = writeIndented,
                ReferenceHandler = referenceHandler,
            };

            var converters = JsonConverterRegistry.Converters;
            for (var i = 0; i < converters.Count; i++)
            {
                options.Converters.Add(converters[i]);
            }

            return options;
        }
    }
}
