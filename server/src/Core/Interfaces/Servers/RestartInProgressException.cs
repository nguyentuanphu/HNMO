// <copyright file="RestartInProgressException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A restart was requested while another one is running.</summary>
public class RestartInProgressException() : InvalidOperationException("Another restart is already in progress.");
