// <copyright file="ConnectionSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Xml.Serialization;

/// <summary>The content of the file with the connections.</summary>
[XmlRoot(Namespace = XmlNamespace, IsNullable = false)]
[XmlType(Namespace = XmlNamespace)]
public class ConnectionSettings
{
    /// <summary>The namespace of the file.</summary>
    public const string XmlNamespace = "urn:hnmo:connection-settings";

    /// <summary>Gets or sets the connections.</summary>
    [XmlArrayItem(IsNullable = false)]
    public ConnectionSetting[] Connections { get; set; } = [];
}
