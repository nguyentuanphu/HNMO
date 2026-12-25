// <copyright file="StartupCancelledException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

/// <summary>The program must not start.</summary>
/// <param name="message">The reason.</param>
public class StartupCancelledException(string message) : Exception(message);
