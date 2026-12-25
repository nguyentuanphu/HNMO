// <copyright file="LocalizedStringConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using HNMO.Interfaces;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

/// <summary>Stores a text in several languages as one text. A missing text becomes an empty one.</summary>
public class LocalizedStringConverter() : ValueConverter<LocalizedString, string>(x => x.Value ?? string.Empty, x => new LocalizedString(x));
