using System;

namespace OceanBaseConnector.Internal
{
    /// <summary>
    /// Internal test acceleration switches. The product leaves both at their
    /// defaults; unit tests opt in from their own process.
    /// </summary>
    internal static class TestHooks
    {
        /// <summary>Scales product timeouts; 0 keeps the real duration.</summary>
        internal static double TimeoutScale;

        internal static TimeSpan ScaleTimeout(TimeSpan timeout)
        {
            var scale = TimeoutScale;
            // Only short command budgets and retry intervals opt in; connection
            // and protocol budgets stay real so staged handshakes keep their timing.
            return scale > 0 && timeout > TimeSpan.Zero && timeout <= TimeSpan.FromSeconds(1)
                ? TimeSpan.FromTicks((long)(timeout.Ticks * scale))
                : timeout;
        }
    }
}
