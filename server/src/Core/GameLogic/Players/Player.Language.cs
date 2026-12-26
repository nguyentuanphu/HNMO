// <copyright file="Player.Language.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>The language in which a player gets the texts.</summary>
public partial class Player
{
    private Account? _account;
    private CultureInfo? _culture;

    /// <summary>Gets or sets the account. It also gives the player its language.</summary>
    public Account? Account
    {
        get => this._account;
        set
        {
            this._culture = value is null ? null : PlayerLanguage.Find(value.LanguageIsoCode);
            this._account = value;
            if (value is not null)
            {
                Seasons.SharedCoinCoordinator.EnsureBaseline(value);
            }
        }
    }

    /// <summary>Gets the language of the texts for this player. Before the login it's that of the process.</summary>
    /// <remarks>A language which is set for all texts wins.</remarks>
    public CultureInfo Culture => PlayerMessage.Culture ?? this._culture ?? PlayerLanguage.Find(null);

    /// <summary>Makes a text in the language of the player.</summary>
    /// <typeparam name="T">The type of the text; <see cref="string"/>, or what holds several ones.</typeparam>
    /// <param name="make">Makes the text.</param>
    /// <returns>The text.</returns>
    public T GetText<T>(Func<T> make)
    {
        using (CultureHelper.SetTemporaryCulture(this.Culture))
        {
            return make();
        }
    }

    /// <summary>Chooses a text in the language of the player.</summary>
    /// <param name="english">The English text.</param>
    /// <param name="vietnamese">The Vietnamese text.</param>
    /// <returns>The text.</returns>
    public string GetText(string english, string vietnamese) => this.Culture.TwoLetterISOLanguageName == "vi" ? vietnamese : english;

    /// <summary>Changes the language, also in the account.</summary>
    /// <param name="isoCode">The code of the language.</param>
    /// <returns>The new language; <c>null</c> if there are no texts in this language, or no account.</returns>
    internal CultureInfo? TrySetLanguage(string isoCode)
    {
        if (this._account is not { } account
            || PlayerLanguage.Supported.FirstOrDefault(x => x.TwoLetterISOLanguageName.Equals(isoCode, StringComparison.OrdinalIgnoreCase)) is not { } language)
        {
            return null;
        }

        account.LanguageIsoCode = language.TwoLetterISOLanguageName;
        return this._culture = language;
    }

    /// <summary>Shows a message, without waiting for the client.</summary>
    /// <param name="make">Makes the text.</param>
    /// <param name="type">The type of the message.</param>
    internal void ShowMessage(Func<string> make, MessageType type = MessageType.BlueNormal)
    {
        var text = this.GetText(make);
        this.Show<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, type));
    }
}
