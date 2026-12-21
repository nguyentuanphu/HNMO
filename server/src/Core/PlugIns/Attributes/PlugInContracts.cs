// <copyright file="PlugInContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;

    /// <summary>
    /// Marks a class as a discoverable plug-in implementation.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
    public class PlugInAttribute : Attribute
    {
    }

    /// <summary>
    /// Marks an interface as a broadcast or strategy plug-in point.
    /// </summary>
    [AttributeUsage(AttributeTargets.Interface, Inherited = false, AllowMultiple = false)]
    public class PlugInPointAttribute : Attribute
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="PlugInPointAttribute"/> class.
        /// </summary>
        /// <param name="name">The display name of the plug-in point.</param>
        /// <param name="description">The description of the plug-in point.</param>
        public PlugInPointAttribute(string name, string description)
        {
            this.Name = name ?? throw new ArgumentNullException(nameof(name));
            this.Description = description ?? throw new ArgumentNullException(nameof(description));
        }

        /// <summary>
        /// Gets the display name of the plug-in point.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the description of the plug-in point.
        /// </summary>
        public string Description { get; }
    }

    /// <summary>
    /// Marks the root interface managed by a custom plug-in container.
    /// </summary>
    [AttributeUsage(AttributeTargets.Interface, Inherited = false, AllowMultiple = false)]
    public class CustomPlugInContainerAttribute : Attribute
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="CustomPlugInContainerAttribute"/> class.
        /// </summary>
        /// <param name="name">The display name of the custom container.</param>
        /// <param name="description">The description of the custom container.</param>
        public CustomPlugInContainerAttribute(string name, string description)
        {
            this.Name = name ?? throw new ArgumentNullException(nameof(name));
            this.Description = description ?? throw new ArgumentNullException(nameof(description));
        }

        /// <summary>
        /// Gets the display name of the custom container.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the description of the custom container.
        /// </summary>
        public string Description { get; }
    }

    /// <summary>
    /// Points an assembly to its compile-time generated <see cref="IPlugInRegistry"/> implementation.
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
    public sealed class PlugInRegistryAttribute : Attribute
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="PlugInRegistryAttribute"/> class.
        /// </summary>
        /// <param name="registryType">The generated registry type with a public parameterless constructor.</param>
        public PlugInRegistryAttribute(Type registryType)
        {
            this.RegistryType = registryType ?? throw new ArgumentNullException(nameof(registryType));
        }

        /// <summary>
        /// Gets the generated <see cref="IPlugInRegistry"/> implementation type.
        /// </summary>
        public Type RegistryType { get; }
    }

    /// <summary>
    /// Marks a configuration property as holding sensitive data that must be masked or omitted from audits.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, Inherited = true, AllowMultiple = false)]
    public sealed class SecretAttribute : Attribute
    {
    }
}
