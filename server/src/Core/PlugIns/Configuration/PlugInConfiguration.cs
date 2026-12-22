// <copyright file="PlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.ComponentModel;
    using System.ComponentModel.DataAnnotations;
    using System.Reflection;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Persisted and observable configuration model for a single plug-in type.
    /// Emits <see cref="PropertyChanged"/> only when <see cref="IsActive"/> or <see cref="CustomConfiguration"/> changes.
    /// </summary>
    public class PlugInConfiguration : INotifyPropertyChanged
    {
        private bool _isActive;
        private string? _customConfiguration;

        /// <inheritdoc />
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>
        /// Gets or sets the plug-in class <see cref="Type.GUID"/> binding key.
        /// </summary>
        public Guid TypeId { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the plug-in is enabled.
        /// </summary>
        public bool IsActive
        {
            get => this._isActive;
            set
            {
                if (this._isActive == value)
                {
                    return;
                }

                this._isActive = value;
                this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.IsActive)));
            }
        }

        /// <summary>
        /// Gets or sets legacy custom plug-in C# source text. Retained for database schema compatibility only; never compiled in Core v1.
        /// </summary>
        public string? CustomPlugInSource { get; set; }

        /// <summary>
        /// Gets or sets legacy external plug-in assembly filename. Retained for database schema compatibility only; never loaded in Core v1.
        /// </summary>
        public string? ExternalAssemblyName { get; set; }

        /// <summary>
        /// Gets or sets the JSON-serialized custom configuration payload.
        /// </summary>
        public string? CustomConfiguration
        {
            get => this._customConfiguration;
            set
            {
                if (string.Equals(this._customConfiguration, value, StringComparison.Ordinal))
                {
                    return;
                }

                this._customConfiguration = value;
                this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.CustomConfiguration)));
            }
        }

        /// <summary>
        /// Gets the computed display name resolved from generated registries or loaded assemblies, falling back to <see cref="TypeId"/>.
        /// </summary>
        [JsonIgnore]
        public string Name
        {
            get
            {
                var plugInType = PlugInRegistryStore.FindTypeById(this.TypeId);
                if (plugInType is not null)
                {
                    var displayName = plugInType.GetCustomAttribute<DisplayAttribute>()?.GetName();
                    if (!string.IsNullOrEmpty(displayName))
                    {
                        return displayName;
                    }
                }

                return this.TypeId.ToString();
            }
        }

        /// <inheritdoc />
        public override string ToString() => this.Name;
    }
}
