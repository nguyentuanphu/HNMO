// <copyright file="ExpressionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

using System.Linq.Expressions;
using System.Reflection;

/// <summary>Expression helpers for Blazor property binding.</summary>
public static class ExpressionExtensions
{
    /// <summary>Creates a constant-owner member-access expression <c>() =&gt; model.Prop</c>.</summary>
    /// <typeparam name="TProperty">The property type.</typeparam>
    /// <param name="model">The model instance.</param>
    /// <param name="propertyInfo">The property metadata.</param>
    /// <returns>The property expression.</returns>
    public static Expression<Func<TProperty>> CreatePropertyExpression<TProperty>(this object model, PropertyInfo propertyInfo)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(propertyInfo);
        var constant = Expression.Constant(model);
        var member = Expression.Property(constant, propertyInfo);
        return Expression.Lambda<Func<TProperty>>(member);
    }

    /// <summary>Extracts the accessed member type from a property expression.</summary>
    /// <typeparam name="T">The expression return type.</typeparam>
    /// <param name="expression">The property expression.</param>
    /// <returns>The member type, or <c>null</c>.</returns>
    public static Type? GetAccessedMemberType<T>(this Expression<Func<T>> expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        return expression.Body switch
        {
            MemberExpression member => member.Member.DeclaringType,
            UnaryExpression { Operand: MemberExpression inner } => inner.Member.DeclaringType,
            _ => null,
        };
    }
}
