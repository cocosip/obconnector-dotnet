using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using OceanBaseConnector.Internal.Transport;

namespace OceanBaseConnector.UnitTests.TestInfrastructure
{
    /// <summary>
    /// Marks loopback sockets that should refuse connections immediately in tests.
    /// Windows spends about two seconds on SYN retransmission before reporting
    /// ConnectionRefused for a closed loopback port; the product's TCP path still
    /// runs and records the failure, only the wait is skipped.
    /// </summary>
    internal static class FastRefused
    {
        private static readonly AsyncLocal<HashSet<int>?> Ports = new();

        static FastRefused()
        {
            TcpTransport.FailFast = (_, port) => Ports.Value?.Contains(port) == true;
        }

        internal static Socket Bind()
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            Mark(socket);
            return socket;
        }

        internal static void Mark(Socket socket)
        {
            var port = ((IPEndPoint)socket.LocalEndPoint!).Port;
            (Ports.Value ??= new HashSet<int>()).Add(port);
        }

        internal static void Recover(Socket socket, int backlog = 1)
        {
            var port = ((IPEndPoint)socket.LocalEndPoint!).Port;
            Ports.Value?.Remove(port);
            socket.Listen(backlog);
        }
    }
}
