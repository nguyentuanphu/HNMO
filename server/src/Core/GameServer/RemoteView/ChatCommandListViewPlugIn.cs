// <copyright file="ChatCommandListViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView.Character;
using HNMO.Network.Packets.ServerToClient;
using ChatCommandValueReference = HNMO.Network.Packets.ServerToClient.ChatCommandValueReference;

/// <summary>Sends which commands the player can use, each one in its own packet.</summary>
/// <remarks>Unconfirmed: the possible values are separated by a line, as in the help.</remarks>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatCommandListViewPlugIn_Name), Description = nameof(PlugInResources.ChatCommandListViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6E9E4C1E-9C2A-4C7E-9F5B-0B0A2E2E51D7")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ChatCommandListViewPlugIn(RemotePlayer player) : IChatCommandListViewPlugIn
{
    /// <inheritdoc />
    public async ValueTask ShowChatCommandListAsync(IReadOnlyCollection<ChatCommandInfo> commands)
    {
        byte index = 0;
        foreach (var command in commands)
        {
            var number = index++;
            var parameters = command.Parameters.Take(byte.MaxValue).ToList();
            await player.Connection.SendPacketAsync(AvailableChatCommandRef.GetRequiredSize(parameters.Count), data =>
            {
                _ = new AvailableChatCommandRef(data)
                {
                    Index = number,
                    Count = (byte)commands.Count,
                    MinimumCharacterStatus = command.MinimumCharacterStatus.Convert(),
                    ParameterCount = (byte)parameters.Count,
                    Command = command.Command.Fit(32),
                    Name = command.Name.Fit(48),
                    Description = command.Description.Fit(256),
                };
                for (var i = 0; i < parameters.Count; i++)
                {
                    Write(new AvailableChatCommandRef(data, false)[i], parameters[i]);
                }
            }).ConfigureAwait(false);
        }
    }

    private static void Write(AvailableChatCommandRef.ChatCommandParameterRef entry, ChatCommandParameterInfo parameter)
    {
        entry.IsRequired = parameter.IsRequired;
        entry.Type = GetKind(parameter.Type);
        entry.Name = parameter.Name.Fit(32);
        entry.ShortName = parameter.ShortName.Fit(20);
        entry.ValidValues = string.Join('|', parameter.ValidValues).Fit(48);
        entry.ValueReference = (ChatCommandValueReference)parameter.ValueReference;
        entry.ValueReferenceGroupWith = parameter.ValueReferenceGroupWith.Fit(32);
        if ((parameter.Minimum, parameter.Maximum) is ({ } minimum, { } maximum))
        {
            entry.HasRange = true;
            entry.Minimum = unchecked((ulong)minimum);
            entry.Maximum = unchecked((ulong)maximum);
        }
    }

    private static ChatCommandParameterType GetKind(Type type) => Type.GetTypeCode(type) switch
    {
        TypeCode.Boolean => ChatCommandParameterType.Boolean,
        >= TypeCode.SByte and <= TypeCode.Decimal => ChatCommandParameterType.Number,
        _ => ChatCommandParameterType.Text,
    };
}
