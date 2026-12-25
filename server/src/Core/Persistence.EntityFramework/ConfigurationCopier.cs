// <copyright file="ConfigurationCopier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections;
using System.Collections.Generic;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>Copies objects of the configuration with everything which belongs to them, so that the copies refer only to objects of the memory.</summary>
/// <param name="findShared">Finds the objects of the memory.</param>
internal sealed class ConfigurationCopier(Func<Guid, object?> findShared)
{
    private readonly Dictionary<Guid, object> _copies = [];

    /// <summary>Copies an object.</summary>
    /// <param name="source">The object.</param>
    /// <returns>The copy.</returns>
    public object Copy(object source)
    {
        var target = Activator.CreateInstance(source.GetType())!;
        this.CopyInto(source, target);
        return target;
    }

    /// <summary>Copies the values of an object into another one. The lists of a whole configuration are left as they are.</summary>
    /// <param name="source">The object.</param>
    /// <param name="target">The object which gets the values.</param>
    public void CopyInto(object source, object target)
    {
        var type = EntityDataContext.CompleteModel.FindEntityType(source.GetType())!;
        this._copies[source.GetId()] = target;
        foreach (var property in type.GetProperties().Select(x => x.PropertyInfo).Where(x => x is not null))
        {
            property!.SetValue(target, property.GetValue(source));
        }

        foreach (var navigation in type.GetNavigations().Where(x => x.PropertyInfo is not null && !(x.IsCollection && source is GameConfiguration)))
        {
            this.CopyNavigation(navigation, source, target);
        }
    }

    private void CopyNavigation(INavigation navigation, object source, object target)
    {
        var isPart = AggregateParts.IsPart(navigation);
        if (navigation.Name.StartsWith("Joined", StringComparison.Ordinal))
        {
            var property = source.GetType().GetProperty(navigation.Name["Joined".Length..])!;
            Fill(property.GetValue(target)!, ((IEnumerable)property.GetValue(source)!).Cast<object>().Select(this.Find).ToList());
        }
        else if (!navigation.IsCollection)
        {
            navigation.PropertyInfo!.SetValue(target, navigation.PropertyInfo.GetValue(source) is not { } value ? null : isPart ? this.Copy(value) : this.Find(value));
        }
        else
        {
            var items = ((IEnumerable)navigation.PropertyInfo!.GetValue(source)!).Cast<object>().Select(x => isPart ? this.Copy(x) : this.Find(x)).ToList();
            Fill(navigation.PropertyInfo.GetValue(target)!, items);
        }

        static void Fill(object collection, List<object> items)
        {
            var type = collection.GetType().GetInterfaces().First(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(ICollection<>));
            type.GetMethod(nameof(ICollection<>.Clear))!.Invoke(collection, null);
            items.ForEach(x => type.GetMethod(nameof(ICollection<>.Add))!.Invoke(collection, [x]));
        }
    }

    private object Find(object item) => this._copies.GetValueOrDefault(item.GetId()) ?? findShared(item.GetId()) ?? item;
}
