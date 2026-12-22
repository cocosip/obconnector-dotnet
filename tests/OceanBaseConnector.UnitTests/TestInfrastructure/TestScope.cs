using System;
using System.Threading;

namespace OceanBaseConnector.UnitTests.TestInfrastructure
{
    /// <summary>
    /// Gives each test its own id so global Activity/Meter/DiagnosticListener
    /// callbacks can ignore events emitted by tests running in parallel.
    /// </summary>
    internal static class TestScope
    {
        private static readonly AsyncLocal<string?> CurrentId = new();

        internal static string Ensure() => CurrentId.Value ??= Guid.NewGuid().ToString("N");

        internal static bool Is(string id) => CurrentId.Value == id;
    }
}
