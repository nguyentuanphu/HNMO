// <copyright file="PlayerStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the states of a player and the transitions between them.
/// </summary>
[TestFixture]
internal class PlayerStateTests
{
    private static readonly State[] AllStates = typeof(PlayerState).GetProperties().Select(property => (State)property.GetValue(null)!).ToArray();

    [TestCase("Initial", "D93BC463-810F-46B9-A9F3-8592A055705D", "LoginScreen")]
    [TestCase("LoginScreen", "C59E7072-306F-47BF-A5A0-1C9DA38143C3", "Disconnected Authenticated")]
    [TestCase("Authenticated", "4D1D2157-E2BB-48EF-9F19-E1892AC49E84", "Disconnected CharacterSelection")]
    [TestCase("CharacterSelection", "6EB2A8EA-1B86-4622-A513-18EB8F3FE512", "Disconnected EnteredWorld")]
    [TestCase("EnteredWorld", "83005EA6-7398-4D21-A51E-1E77B85CF6F0", "Disconnected TradeRequested NpcDialogOpened PartyRequest GuildRequest Dead CharacterSelection ChangingMap Authenticated")]
    [TestCase("ChangingMap", "FF660582-460C-4B69-9D99-F5EB156E83B9", "Disconnected EnteredWorld CharacterSelection Authenticated")]
    [TestCase("TradeRequested", "E15623A1-D125-4327-AE6A-9F36C5744BC0", "Disconnected TradeOpened EnteredWorld Authenticated")]
    [TestCase("TradeOpened", "F4367C99-1F11-4D42-9ADF-AD4655F022A0", "Disconnected Dead EnteredWorld TradeButtonPressed Authenticated")]
    [TestCase("TradeButtonPressed", "706A9618-1C31-4357-8C1A-0AA71B4E89E9", "Disconnected EnteredWorld TradeOpened Authenticated")]
    [TestCase("NpcDialogOpened", "B0DFD9AC-009C-496C-A1B9-C8D6C6BFE23F", "Disconnected EnteredWorld ChangingMap Authenticated")]
    [TestCase("PartyRequest", "FD96D6EC-88F3-4B0C-ADFB-D5DDF1554C48", "Disconnected EnteredWorld Authenticated")]
    [TestCase("GuildRequest", "B8C69D28-4CEF-45CE-9D11-37576A97E116", "Disconnected EnteredWorld Authenticated")]
    [TestCase("Dead", "171CBF68-EE19-4C99-8B89-AA8A51AE9876", "Disconnected EnteredWorld ChangingMap Authenticated")]
    [TestCase("Disconnected", "DE145F30-9A3A-4895-8B15-4F34F7D203F0", "Finished")]
    [TestCase("Finished", "AB24C7C4-4F37-40ED-B874-0F6C7984C471", "")]
    public void StateHasItsIdAndTransitions(string name, string id, string transitions)
    {
        var state = AllStates.Single(candidate => candidate.Name == name);

        Assert.That(state.Id, Is.EqualTo(Guid.Parse(id)));
        Assert.That(state.PossibleTransitions.Select(next => next.Name), Is.EquivalentTo(transitions.Split(' ', StringSplitOptions.RemoveEmptyEntries)));
        Assert.That(new StateMachine(state).Finished, Is.EqualTo(transitions.Length == 0));
        Assert.That(state.ToString(), Is.EqualTo(name));
    }

    [Test]
    public void ThereAreFifteenStates()
    {
        Assert.That(AllStates, Has.Length.EqualTo(15));
    }

    /// <summary>GL-LIFE-001.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PlayerGoesFromConnectionToEndAsync()
    {
        var machine = new StateMachine(PlayerState.Initial);
        foreach (var next in new[]
        {
            PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection, PlayerState.EnteredWorld,
            PlayerState.TradeRequested, PlayerState.EnteredWorld, PlayerState.Disconnected, PlayerState.Finished,
        })
        {
            Assert.That(await machine.TryAdvanceToAsync(next).ConfigureAwait(false), Is.True, next.Name);
            Assert.That(machine.CurrentState, Is.SameAs(next));
        }

        Assert.That(machine.Finished, Is.True);
    }

    /// <summary>Tests every pair of states, which includes GL-LIFE-002.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task OnlyListedTransitionsHappenAsync()
    {
        foreach (var from in AllStates)
        {
            foreach (var to in AllStates)
            {
                var machine = new StateMachine(from);
                var expected = from.PossibleTransitions.Contains(to);

                Assert.That(await machine.TryAdvanceToAsync(to).ConfigureAwait(false), Is.EqualTo(expected), $"{from} to {to}");
                Assert.That(machine.CurrentState, Is.SameAs(expected ? to : from));
            }
        }

        Assert.That(PlayerState.TradeRequested.PossibleTransitions, Does.Not.Contain(PlayerState.Dead));
        Assert.That(PlayerState.LoginScreen.PossibleTransitions, Does.Not.Contain(PlayerState.EnteredWorld));
    }

    [Test]
    public void EveryStateIsInOneLoginGroup()
    {
        Assert.That(AllStates.Where(state => state.IsWaitingForLogin()), Is.EquivalentTo(new[] { PlayerState.Initial, PlayerState.LoginScreen }));
        Assert.That(AllStates.Where(state => state.IsDisconnectedOrFinished()), Is.EquivalentTo(new[] { PlayerState.Disconnected, PlayerState.Finished }));
        Assert.That(AllStates.Count(state => state.IsLoggedIn()), Is.EqualTo(11));
        Assert.That(AllStates.Any(state => state.IsLoggedIn() && (state.IsWaitingForLogin() || state.IsDisconnectedOrFinished())), Is.False);
    }
}
