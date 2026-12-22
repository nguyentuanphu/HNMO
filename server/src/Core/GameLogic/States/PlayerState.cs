// <copyright file="PlayerState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The states of a player, from the connection to the end.
/// </summary>
public static class PlayerState
{
    static PlayerState()
    {
        Initial.PossibleTransitions = [LoginScreen];
        LoginScreen.PossibleTransitions = [Disconnected, Authenticated];
        Authenticated.PossibleTransitions = [Disconnected, CharacterSelection];
        CharacterSelection.PossibleTransitions = [Disconnected, EnteredWorld];
        EnteredWorld.PossibleTransitions = [Disconnected, TradeRequested, NpcDialogOpened, PartyRequest, GuildRequest, Dead, CharacterSelection, ChangingMap, Authenticated];
        ChangingMap.PossibleTransitions = [Disconnected, EnteredWorld, CharacterSelection, Authenticated];
        TradeRequested.PossibleTransitions = [Disconnected, TradeOpened, EnteredWorld, Authenticated];
        TradeOpened.PossibleTransitions = [Disconnected, Dead, EnteredWorld, TradeButtonPressed, Authenticated];
        TradeButtonPressed.PossibleTransitions = [Disconnected, EnteredWorld, TradeOpened, Authenticated];
        NpcDialogOpened.PossibleTransitions = [Disconnected, EnteredWorld, ChangingMap, Authenticated];
        PartyRequest.PossibleTransitions = [Disconnected, EnteredWorld, Authenticated];
        GuildRequest.PossibleTransitions = [Disconnected, EnteredWorld, Authenticated];
        Dead.PossibleTransitions = [Disconnected, EnteredWorld, ChangingMap, Authenticated];
        Disconnected.PossibleTransitions = [Finished];
    }

    /// <summary>Gets the state: the connection is new.</summary>
    public static State Initial { get; } = Create("D93BC463-810F-46B9-A9F3-8592A055705D", nameof(Initial));

    /// <summary>Gets the state: the login screen is shown.</summary>
    public static State LoginScreen { get; } = Create("C59E7072-306F-47BF-A5A0-1C9DA38143C3", nameof(LoginScreen));

    /// <summary>Gets the state: the account is logged in.</summary>
    public static State Authenticated { get; } = Create("4D1D2157-E2BB-48EF-9F19-E1892AC49E84", nameof(Authenticated));

    /// <summary>Gets the state: the player chooses a character.</summary>
    public static State CharacterSelection { get; } = Create("6EB2A8EA-1B86-4622-A513-18EB8F3FE512", nameof(CharacterSelection));

    /// <summary>Gets the state: the character is in the game world.</summary>
    public static State EnteredWorld { get; } = Create("83005EA6-7398-4D21-A51E-1E77B85CF6F0", nameof(EnteredWorld));

    /// <summary>Gets the state: the character moves to another map.</summary>
    public static State ChangingMap { get; } = Create("FF660582-460C-4B69-9D99-F5EB156E83B9", nameof(ChangingMap));

    /// <summary>Gets the state: a trade was requested.</summary>
    public static State TradeRequested { get; } = Create("E15623A1-D125-4327-AE6A-9F36C5744BC0", nameof(TradeRequested));

    /// <summary>Gets the state: the trade window is open.</summary>
    public static State TradeOpened { get; } = Create("F4367C99-1F11-4D42-9ADF-AD4655F022A0", nameof(TradeOpened));

    /// <summary>Gets the state: the player confirmed the trade.</summary>
    public static State TradeButtonPressed { get; } = Create("706A9618-1C31-4357-8C1A-0AA71B4E89E9", nameof(TradeButtonPressed));

    /// <summary>Gets the state: the dialog of an NPC is open.</summary>
    public static State NpcDialogOpened { get; } = Create("B0DFD9AC-009C-496C-A1B9-C8D6C6BFE23F", nameof(NpcDialogOpened));

    /// <summary>Gets the state: a party invitation waits for an answer.</summary>
    public static State PartyRequest { get; } = Create("FD96D6EC-88F3-4B0C-ADFB-D5DDF1554C48", nameof(PartyRequest));

    /// <summary>Gets the state: a guild request waits for an answer.</summary>
    public static State GuildRequest { get; } = Create("B8C69D28-4CEF-45CE-9D11-37576A97E116", nameof(GuildRequest));

    /// <summary>Gets the state: the character is dead.</summary>
    public static State Dead { get; } = Create("171CBF68-EE19-4C99-8B89-AA8A51AE9876", nameof(Dead));

    /// <summary>Gets the state: the connection is closed.</summary>
    public static State Disconnected { get; } = Create("DE145F30-9A3A-4895-8B15-4F34F7D203F0", nameof(Disconnected));

    /// <summary>Gets the state: the player object is not used anymore.</summary>
    public static State Finished { get; } = Create("AB24C7C4-4F37-40ED-B874-0F6C7984C471", nameof(Finished));

    /// <summary>Determines whether the player is gone or about to be removed.</summary>
    /// <param name="state">The state.</param>
    /// <returns><c>true</c> after the connection was closed.</returns>
    public static bool IsDisconnectedOrFinished(this State state) => state == Disconnected || state == Finished;

    /// <summary>Determines whether the player still has to log in.</summary>
    /// <param name="state">The state.</param>
    /// <returns><c>true</c> before the login.</returns>
    public static bool IsWaitingForLogin(this State state) => state == Initial || state == LoginScreen;

    /// <summary>Determines whether the player is logged in and still connected.</summary>
    /// <param name="state">The state.</param>
    /// <returns><c>true</c> between login and disconnect.</returns>
    public static bool IsLoggedIn(this State state) => !state.IsWaitingForLogin() && !state.IsDisconnectedOrFinished();

    private static State Create(string id, string name) => new(Guid.Parse(id), name);
}
