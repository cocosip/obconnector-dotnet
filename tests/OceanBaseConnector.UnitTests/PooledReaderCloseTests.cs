using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using OceanBaseConnector.Internal.Protocol;
using OceanBaseConnector.UnitTests.TestInfrastructure;
using Xunit;

namespace OceanBaseConnector.UnitTests
{
    [Trait("Category", "Slow")] public sealed class TextCommandTests_PooledReaderCloseTests: TextCommandTests {         [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task CompletedCloseConnectionReaderCannotCloseAReusedLogicalLease(bool oracle, bool asynchronous)
            => await VerifyPooledReaderClose(oracle, asynchronous, batchReader: false);

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task BatchCloseCannotCloseALeaseReopenedAfterReservationRelease(bool oracle, bool asynchronous)
            => await VerifyPooledReaderClose(oracle, asynchronous, batchReader: true);
}
}
