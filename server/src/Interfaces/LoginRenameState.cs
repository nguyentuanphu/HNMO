// <copyright file="LoginRenameState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>How far the change of a login name is.</summary>
public enum LoginRenameState
{
    /// <summary>It's carried out at the next start of HNMO; until then the host can cancel it.</summary>
    Waiting,

    /// <summary>It's being carried out. If HNMO ends here, the next start goes on.</summary>
    Running,

    /// <summary>It didn't work, and what was already changed gets the old name again. If HNMO ends here, the next start goes on.</summary>
    Undoing,

    /// <summary>The account has its new name everywhere.</summary>
    Done,

    /// <summary>It wasn't carried out; the account has its old name everywhere.</summary>
    Refused,
}
