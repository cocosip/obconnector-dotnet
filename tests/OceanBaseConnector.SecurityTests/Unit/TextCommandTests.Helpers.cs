using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OceanBaseConnector.Internal.Protocol;
using OceanBaseConnector.UnitTests.TestInfrastructure;
using Xunit;

namespace OceanBaseConnector.UnitTests
{
    public sealed partial class TextCommandTests
    {
        private static string Configuration(int port) => $"Server=127.0.0.1;Port={port};User ID=u;Password=secret;TLS Mode=Disabled;Connection Timeout=5";

        internal static byte[] Ok(byte affected = 0, byte status = 6) => new byte[] { 0, affected, 0, status, 0, 0, 0 };
        internal static byte[] Eof(byte status = 6) => new byte[] { 254, 0, 0, status, 0 };

        internal static byte[] Column(string name, byte type = 9, ushort charset = 45, ushort flags = 0)
        {
            using var bytes = new MemoryStream();
            foreach (var value in new[] { "def", "", "", "", name, name })
            {
                var encoded = Encoding.UTF8.GetBytes(value);
                bytes.WriteByte((byte)encoded.Length);
                bytes.Write(encoded, 0, encoded.Length);
            }
            bytes.Write(new byte[] { 12, (byte)charset, (byte)(charset >> 8), 255, 0, 0, 0,
                type, (byte)flags, (byte)(flags >> 8), 0, 0, 0 }, 0, 13);
            return bytes.ToArray();
        }

        internal static byte[] WithLength(byte[] value)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            var length = value.Length;
            if (length < 251) writer.Write((byte)length);
            else if (length <= ushort.MaxValue) { writer.Write((byte)252); writer.Write((ushort)length); }
            else if (length <= 0xFFFFFF)
            {
                writer.Write((byte)253);
                writer.Write((byte)length);
                writer.Write((byte)(length >> 8));
                writer.Write((byte)(length >> 16));
            }
            else { writer.Write((byte)254); writer.Write((ulong)length); }
            writer.Write(value);
            return stream.ToArray();
        }

        internal static byte[] TimeZoneOk(string? zone, byte header = 0, byte status = 6)
        {
            if (zone == null)
            {
                var plain = Ok(status: status);
                plain[0] = header;
                return plain;
            }
            using var state = new MemoryStream();
            var name = Encoding.UTF8.GetBytes("time_zone");
            var value = Encoding.UTF8.GetBytes(zone);
            state.WriteByte(0);
            state.WriteByte((byte)(2 + name.Length + value.Length));
            state.WriteByte((byte)name.Length);
            state.Write(name);
            state.WriteByte((byte)value.Length);
            state.Write(value);
            using var stream = new MemoryStream();
            stream.Write(new byte[] { header, 0, 0, status, 64, 0, 0, 0 });
            stream.Write(WithLength(state.ToArray()));
            return stream.ToArray();
        }

        internal const string SessionTimeZoneSql = "SELECT SESSIONTIMEZONE FROM DUAL";
        internal const string NationalCharacterSetSql = "SELECT @@NCHARACTER_SET_CONNECTION, @@CHARACTER_SET_RESULTS, @@CHARACTER_SET_CONNECTION FROM DUAL";

        internal static async Task<byte[]> ReadClientCommand(PacketChannel channel, bool deprecated = false)
        {
            var request = await channel.ReadPacketAsync();
            while (request[0] == 3)
            {
                var sql = Encoding.UTF8.GetString(request, 1, request.Length - 1);
                if (sql == SessionTimeZoneSql) await TimeZoneReply(channel, deprecated: deprecated);
                else if (sql == NationalCharacterSetSql) await NationalCharacterSetReply(channel, deprecated: deprecated);
                else break;
                channel.BeginCommand();
                request = await channel.ReadPacketAsync();
            }
            return request;
        }

        internal static async Task TimeZoneReply(PacketChannel channel, string zone = "+00:00", bool deprecated = false)
        {
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(Column("SESSIONTIMEZONE", 253));
            if (!deprecated) await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(WithLength(Encoding.UTF8.GetBytes(zone)));
            await channel.WritePacketAsync(deprecated ? TimeZoneOk(null, 254) : Eof());
        }

        internal static async Task NationalCharacterSetReply(PacketChannel channel, string? national = "utf8mb4",
            string? results = "utf8mb4", string? connection = "utf8mb4", bool deprecated = false)
        {
            await channel.WritePacketAsync(new byte[] { 3 });
            for (var i = 0; i < 3; i++) await channel.WritePacketAsync(Column("charset", 253));
            if (!deprecated) await channel.WritePacketAsync(Eof());
            var bytes = new List<byte>();
            foreach (var name in new[] { national, results, connection })
                bytes.AddRange(name == null ? new byte[] { 251 } : WithLength(Encoding.UTF8.GetBytes(name)));
            await channel.WritePacketAsync(bytes.ToArray());
            await channel.WritePacketAsync(deprecated ? TimeZoneOk(null, 254) : Eof());
        }

        private static Socket RefusedEndpoint() => FastRefused.Bind();
        private static int PortOf(Socket socket) => ((IPEndPoint)socket.LocalEndPoint!).Port;
        private static TcpListener UnusedFallback()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return listener;
        }

        private sealed class AddressResolver : IOceanBaseAddressResolver, IDisposable
        {
            internal Func<CancellationToken, string> Sync = _ => throw new InvalidOperationException("Wrong resolver method.");
            internal Func<CancellationToken, Task<string>> Async = _ => throw new InvalidOperationException("Wrong resolver method.");
            internal int Calls;
            internal int DisposeCount;
            public void Dispose() => DisposeCount++;
            public string Resolve(CancellationToken token) { Interlocked.Increment(ref Calls); return Sync(token); }
            public Task<string> ResolveAsync(CancellationToken token) { Interlocked.Increment(ref Calls); return Async(token); }
            internal static AddressResolver Returning(string addresses) => new AddressResolver
            { Sync = _ => addresses, Async = _ => Task.FromResult(addresses) };
        }
    }
}
