// <copyright file="AdminPanelContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.AdminAuth;

using Microsoft.EntityFrameworkCore;

/// <summary>The context for the administration. Stands in for the HNMO original until it moves here, so that its connection is known.</summary>
/// <param name="options">The options.</param>
public class AdminPanelContext(DbContextOptions options) : DbContext(options);
