using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Transactions;
using OceanBaseConnector.Internal.Protocol;
using Xunit;

namespace OceanBaseConnector.UnitTests
{
    [Trait("Category", "Slow")] public sealed class TextCommandTests_AmbientTransactionTests: TextCommandTests {         [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public Task AmbientRejectsSecondConnectionBeforeStartingItsLocalTransaction(bool asynchronous, bool automatic)
            => VerifyAmbientRejectsSecondConnection(asynchronous, automatic, oracle: true);

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public Task AmbientMySqlRejectsSecondConnectionBeforeStartingItsLocalTransaction(bool asynchronous, bool automatic)
            => VerifyAmbientRejectsSecondConnection(asynchronous, automatic, oracle: false);

        [Fact]
        public async Task AmbientClaimsTheCoordinatorSingleResourceSlot()
        {
            var server = Server(async channel => { await TransactionBegin(channel); await TransactionEnd(channel, false); });
            using var connection = new OceanBaseConnection(Configuration(server.Port));
            using var transaction = new CommittableTransaction(new TransactionOptions { IsolationLevel = System.Transactions.IsolationLevel.ReadCommitted });
            try
            {
                await connection.OpenAsync(); connection.EnlistTransaction(transaction);
                Assert.False(transaction.EnlistPromotableSinglePhase(new OtherPromotableResource()));
            }
            finally { transaction.Rollback(); connection.Close(); server.Stop(); }
            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Fact]
        public async Task AmbientLostCommitReplyIsReportedToCoordinatorAsInDoubt()
        {
            var server = Server(async channel => { await TransactionBegin(channel); await Query(channel, "COMMIT"); });
            using var connection = new OceanBaseConnection(Configuration(server.Port));
            using var transaction = new CommittableTransaction(new TransactionOptions { IsolationLevel = System.Transactions.IsolationLevel.ReadCommitted });
            try
            {
                await connection.OpenAsync(); connection.EnlistTransaction(transaction);
                var error = Assert.Throws<TransactionInDoubtException>(transaction.Commit);
                var cause = Assert.IsType<OceanBaseException>(error.InnerException);
                Assert.True(cause.IsExecutionOutcomeUnknown);
                Assert.Equal(TransactionStatus.InDoubt, transaction.TransactionInformation.Status);
                Assert.Equal(ConnectionState.Broken, connection.State);
            }
            finally { connection.Close(); server.Stop(); }
            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
}
}
