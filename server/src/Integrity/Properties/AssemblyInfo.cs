// <copyright file="AssemblyInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Runtime.CompilerServices;

// Only unit/integration test assemblies may access internal *WithTestKey seams;
// production assemblies must strictly use public Release-hardened APIs so Obfuscar
// and isolated integrity builds never break cross-assembly metadata.
[assembly: InternalsVisibleTo("HNMO.Tests")]
[assembly: InternalsVisibleTo("HNMO.Launcher.Tests")]
[assembly: InternalsVisibleTo("HNMO.Web.Tests")]
