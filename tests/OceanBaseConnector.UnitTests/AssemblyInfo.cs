using Xunit;
using Xunit.v3;

[assembly: Parallelization(MaxThreads = 8)]

namespace OceanBaseConnector.UnitTests
{
    internal static class TestTimeScale
    {
        [System.Runtime.CompilerServices.ModuleInitializer]
        internal static void Initialize() => OceanBaseConnector.Internal.TestHooks.TimeoutScale = 0.1;
    }
}
