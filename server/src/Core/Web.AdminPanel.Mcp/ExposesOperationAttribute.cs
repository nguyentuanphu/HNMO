// <copyright file="ExposesOperationAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

/// <summary>Links an MCP tool method to its backing <c>HNMO.Web.AdminPanel.Operations</c> method (§2.4.1).</summary>
/// <param name="serviceType">The operations service type.</param>
/// <param name="methodName">The operation method name.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class ExposesOperationAttribute(Type serviceType, string methodName) : Attribute
{
    /// <summary>Gets the operations service type.</summary>
    public Type ServiceType { get; } = serviceType;

    /// <summary>Gets the operation method name.</summary>
    public string MethodName { get; } = methodName;
}
