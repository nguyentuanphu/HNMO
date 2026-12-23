// <copyright file="LoginNameUse.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.LoginNames;

/// <summary>What happens to a login name in a place when the account gets another one.</summary>
public enum LoginNameUse
{
    /// <summary>It belongs to the account and changes with it. Nobody can take a name which is still in such a place.</summary>
    Owned,

    /// <summary>It changes, but what is there for the new name already (tries to sign in with a name nobody had) is dropped.</summary>
    Disposable,

    /// <summary>A reference which has a login name inside; see <see cref="LoginNameReferences"/>.</summary>
    Reference,

    /// <summary>
    /// A login name or the name of a character. It changes, except when a character has the old name: then it still fits.
    /// </summary>
    OwnedOrCharacter,

    /// <summary>A name nobody can take. It is never changed, but it stops another account from getting this name.</summary>
    Reserved,

    /// <summary>A log: it keeps the name of its time.</summary>
    History,
}
