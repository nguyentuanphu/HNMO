// <copyright file="ClassicTestAccountsInitialization.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Version097d;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence.Initialization.VersionSeasonSix.TestAccounts;

/// <summary>
/// Initializes test accounts for Classic 0.97d, excluding character classes
/// (such as Dark Lord) that are not active in Classic 0.97d.
/// </summary>
public class ClassicTestAccountsInitialization : InitializerBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ClassicTestAccountsInitialization"/> class.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    public ClassicTestAccountsInitialization(IContext context, GameConfiguration gameConfiguration)
        : base(context, gameConfiguration)
    {
    }

    /// <inheritdoc />
    public override void Initialize()
    {
        new TestAccountsInitialization(this.Context, this.GameConfiguration).Initialize();

        var accounts = this.Context.GetAsync<Account>().AsTask().GetAwaiter().GetResult();
        foreach (var account in accounts)
        {
            var disallowed = account.Characters
                .Where(c => c.CharacterClass is not { IsActive: true })
                .ToList();
            foreach (var character in disallowed)
            {
                account.Characters.Remove(character);
                this.Context.Detach(character);
            }
        }
    }
}
