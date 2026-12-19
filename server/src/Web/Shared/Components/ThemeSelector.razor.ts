// <copyright file="ThemeSelector.razor.ts" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

export function current(): string | null {
    return document.documentElement.getAttribute("data-bs-theme");
}
