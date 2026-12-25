// <copyright file="ConnectionSetting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Xml.Serialization;

/// <summary>The connection of one context.</summary>
[XmlType(Namespace = ConnectionSettings.XmlNamespace)]
public class ConnectionSetting
{
    /// <summary>Gets or sets the full name of the context.</summary>
    [XmlElement(Order = 0)]
    public string? ContextTypeName { get; set; }

    /// <summary>Gets or sets the connection string.</summary>
    [XmlElement(Order = 1)]
    public string? ConnectionString { get; set; }

    /// <summary>Gets or sets the kind of the server.</summary>
    [XmlElement(Order = 2)]
    public DatabaseEngine DatabaseEngine { get; set; }
}
