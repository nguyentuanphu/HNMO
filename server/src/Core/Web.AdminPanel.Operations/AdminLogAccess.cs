// <copyright file="AdminLogAccess.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.IO;

/// <summary>Controls access to local server log files.</summary>
public sealed class AdminLogAccess
{
    /// <summary>Gets or sets a value indicating whether local log files are readable.</summary>
    public bool LocalFilesAvailable { get; set; }

    /// <summary>Gets or sets the log directory path.</summary>
    public string DirectoryPath { get; set; } = Path.Combine(Directory.GetCurrentDirectory(), "logs");
}
