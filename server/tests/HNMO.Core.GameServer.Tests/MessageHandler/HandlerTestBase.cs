// <copyright file="HandlerTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Reflection;
using HNMO.Core.PlugIns;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.Tests.RemoteView;

/// <summary>Base class for the tests of the packet handlers: the client sends packets, and all handlers are there.</summary>
internal abstract class HandlerTestBase : ItemViewTestBase
{
    /// <summary>Gets the errors and warnings.</summary>
    protected List<Exception?> Problems => this.World.Logger.Errors;

    /// <summary>Makes all handlers known.</summary>
    [SetUp]
    public void SetUpHandlers()
    {
        foreach (var kind in new[] { typeof(IPacketHandlerPlugIn), typeof(ISubPacketHandlerPlugIn) })
        {
            foreach (var type in typeof(RemotePlayer).Assembly.GetTypes().Where(x => !x.IsAbstract && x.IsAssignableTo(kind) && x.GetCustomAttribute<PlugInAttribute>() is not null))
            {
                typeof(PlugInManager).GetMethod(nameof(PlugInManager.RegisterPlugIn))!.MakeGenericMethod(kind, type).Invoke(this.World.PlugInManager, null);
            }
        }
    }

    /// <summary>Makes the digits of a text which is filled up with zeros.</summary>
    /// <param name="text">The text.</param>
    /// <param name="length">The length.</param>
    /// <returns>The digits.</returns>
    protected static string Text(string text, int length) => Convert.ToHexString([.. System.Text.Encoding.UTF8.GetBytes(text), .. new byte[length - System.Text.Encoding.UTF8.GetByteCount(text)]]);

    /// <summary>Sends a packet as the client. Its length is filled in.</summary>
    /// <param name="digits">The packet as hexadecimal digits, without its length: the header, the code and so on.</param>
    /// <returns>What the client gets.</returns>
    protected async Task<List<byte[]>> SendAsync(string digits)
    {
        var bytes = Hex(digits);
        byte[] packet = [bytes[0], (byte)(bytes.Length + 1), .. bytes[1..]];
        await this.Connection.ReceiveAsync(packet).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        return this.Connection.TakePackets();
    }

    /// <summary>Sends a packet as the client more often than it's allowed.</summary>
    /// <param name="digits">The packet as hexadecimal digits, without its length.</param>
    /// <param name="burst">How often it's allowed at once.</param>
    /// <returns>What the client gets for the last one, which isn't handled.</returns>
    protected async Task<List<byte[]>> SendTooOftenAsync(string digits, int burst)
    {
        var bytes = Hex(digits);
        byte[] packet = [bytes[0], (byte)(bytes.Length + 1), .. bytes[1..]];
        await SendTimesAsync(burst).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);

        // Some time has passed, so a few are allowed again.
        await SendTimesAsync(burst).ConfigureAwait(false);
        this.Connection.TakePackets();
        await SendTimesAsync(1).ConfigureAwait(false);
        return this.Connection.TakePackets();

        async Task SendTimesAsync(int count)
        {
            for (var i = 0; i < count; i++)
            {
                await this.Connection.ReceiveAsync((byte[])packet.Clone()).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Checks that there was one problem, and forgets it.</summary>
    protected void ExpectProblem()
    {
        Assert.That(this.Problems, Has.Count.EqualTo(1));
        this.Problems.Clear();
    }
}
