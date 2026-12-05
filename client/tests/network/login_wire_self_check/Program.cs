using System.Buffers;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using HNMO.Client.Library;
using HNMO.Network.SimpleModulus;
using HNMO.Network.Xor;

// The login the client sends over a game server connection, as it goes out on the wire: through the library's
// own exported entry points (BeginConnect, SendLogin: the ones the C++ client calls), to a loopback listener that
// plays the game server. A game server connection (isEncrypted=1) sends the C3 F1 01 login (60 bytes) encrypted with
// SimpleModulus, so the server decrypts it back to the same 60 bytes; dialled as a connect server (isEncrypted=0), the
// same login goes out in the clear, and its 58 bytes after the 2-byte header are not a multiple of the 11-byte
// SimpleModulus block, which is what the server rejected after a reconnect.
internal static class Program
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static volatile int s_opened;

    private static async Task Main()
    {
        await CheckAsync(isEncrypted: true);
        await CheckAsync(isEncrypted: false);
        Console.WriteLine("Login wire: game server login is encrypted and decrypts to the 60-byte C3 F1 01; a connect server kind sends it in the clear.");
    }

    [UnmanagedCallersOnly]
    private static unsafe void OnPacket(int handle, int size, byte* data)
    {
    }

    [UnmanagedCallersOnly]
    private static void OnDisconnected(int handle)
    {
    }

    [UnmanagedCallersOnly]
    private static void OnOpened(int handle)
    {
        s_opened = handle;
    }

    private static async Task CheckAsync(bool isEncrypted)
    {
        s_opened = 0;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var accept = listener.AcceptSocketAsync();

            var host = Marshal.StringToHGlobalUni("127.0.0.1");
            var handle = Begin(host, port, isEncrypted);
            Require(handle > 0, "BeginConnect returned no handle");

            using var server = await accept.WaitAsync(Wait).ConfigureAwait(false);
            var until = DateTime.UtcNow + Wait;
            while (s_opened != handle && DateTime.UtcNow < until)
            {
                await Task.Delay(20).ConfigureAwait(false);
            }

            Require(s_opened == handle, "the connection did not open");

            var user = Marshal.StringToHGlobalUni("loginuser");
            var password = Marshal.StringToHGlobalUni("loginpass");
            Send(handle, user, password);

            // Read what went out, until the connection is quiet for a moment.
            var wire = new List<byte>();
            var buffer = new byte[4096];
            server.ReceiveTimeout = 1500;
            try
            {
                while (true)
                {
                    var read = server.Receive(buffer);
                    if (read == 0)
                    {
                        break;
                    }

                    wire.AddRange(buffer.AsSpan(0, read).ToArray());
                }
            }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut)
            {
            }

            var bytes = wire.ToArray();
            Console.WriteLine($"isEncrypted={(isEncrypted ? 1 : 0)}: {bytes.Length} bytes on the wire, first bytes {BitConverter.ToString(bytes, 0, Math.Min(6, bytes.Length))}");
            Require(bytes.Length >= 2 && bytes[0] == 0xC3, "the login is a C3 packet");
            if (!isEncrypted)
            {
                Require(bytes.Length == 60 && bytes[1] == 60, "the unencrypted login is the 60-byte packet itself");
                Require(bytes[2] == 0xF1 && bytes[3] == 0x01, "the unencrypted login shows C3 F1 01 on the wire");
                Require((bytes.Length - 2) % 11 != 0, "58 bytes after the header are not a multiple of the 11-byte SimpleModulus block (what the server rejects)");
            }
            else
            {
                Require(bytes.Length != 60, "the encrypted login does not look like the plain 60 bytes");
                Require(bytes.Length == bytes[1] && (bytes.Length - 2) % 11 == 0, "the encrypted login is a whole number of 11-byte blocks after its header");
                Require(!(bytes.Length > 3 && bytes[2] == 0xF1 && bytes[3] == 0x01), "the wire shows no plain F1 01");

                // The server's side: SimpleModulus decrypt with the server key, then Xor32, gives the 60-byte login.
                var pipe = new Pipe();
                var decryptor = new PipelinedXor32Decryptor(new PipelinedSimpleModulusDecryptor(pipe.Reader).Reader);
                await pipe.Writer.WriteAsync(bytes).ConfigureAwait(false);
                await pipe.Writer.FlushAsync().ConfigureAwait(false);
                var result = await decryptor.Reader.ReadAsync().ConfigureAwait(false);
                var plain = BuffersExtensions.ToArray(result.Buffer);
                Require(plain.Length == 60, $"the server decrypts a {plain.Length}-byte login, expected 60");
                Require(plain[0] == 0xC3 && plain[1] == 60 && plain[2] == 0xF1 && plain[3] == 0x01, "the decrypted login is C3 3C F1 01");
            }

            Marshal.FreeHGlobal(host);
            Marshal.FreeHGlobal(user);
            Marshal.FreeHGlobal(password);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static unsafe int Begin(nint host, int port, bool isEncrypted)
    {
        delegate* unmanaged<nint, int, byte, delegate* unmanaged<int, int, byte*, void>, delegate* unmanaged<int, void>, delegate* unmanaged<int, void>, int> begin
            = &ConnectionManager.BeginConnect;
        return begin(host, port, isEncrypted ? (byte)1 : (byte)0, &OnPacket, &OnDisconnected, &OnOpened);
    }

    private static unsafe void Send(int handle, nint user, nint password)
    {
        var version = stackalloc byte[64];
        var serial = stackalloc byte[64];
        new Span<byte>(version, 64).Fill((byte)'1');
        new Span<byte>(serial, 64).Fill((byte)'2');
        delegate* unmanaged<int, nint, nint, uint, byte*, byte*, void> sendLogin = &ConnectionManager.SendLogin;
        sendLogin(handle, user, password, 1234, version, serial);
    }

    private static void Require(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Login wire check failed: {what}");
        }
    }
}
