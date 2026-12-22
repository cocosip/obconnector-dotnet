using System;
using System.Data;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using OceanBaseConnector.Internal.Protocol;
using OceanBaseConnector.Internal;
using OceanBaseConnector.Internal.Session;
using OceanBaseConnector.Internal.Sql;
using Xunit;

namespace OceanBaseConnector.UnitTests
{
    [Trait("Category", "Slow")] public sealed class TextCommandTests_RefCursorTests: TextCommandTests {         [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, true, false)]
        [InlineData(false, false, true)]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        public Task RefCursorOutputStreamsPagesAndKeepsParentUntilReleased(bool async, bool deprecated, bool sequential)
            => ReadRefCursorPagesAndRelease(async, deprecated, sequential);

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, true, false)]
        [InlineData(false, false, true)]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        public Task RefCursorPositiveCommandFetchHintKeepsIndependentPageSize(bool async, bool deprecated, bool sequential)
            => ReadRefCursorPagesAndRelease(async, deprecated, sequential, commandFetchSize: 1);

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, true, false)]
        [InlineData(false, false, true)]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        public Task RefCursorOffsetConsumesInitialAndSubsequentPageTails(bool async, bool deprecated, bool sequential)
            => ReadRefCursorPagesAndRelease(async, deprecated, sequential, cursorOffset: true);

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public Task RefCursorOffsetRejectsBadInitialTailWithoutChangingParentOutcome(bool async, bool sequential)
            => ReadRefCursorPagesAndRelease(async, false, sequential, cursorOffset: true, invalidInitialTail: true);

        [Theory]
        [MemberData(nameof(ParentCursorOffsetCases))]
        public Task RefCursorInheritsParentOffsetSnapshotAndAllowsExplicitOverride(bool asynchronous, bool deprecated, bool sequential, bool disable)
            => ReadRefCursorPagesAndRelease(asynchronous, deprecated, sequential, commandFetchSize: 1,
                cursorOffset: !disable, commandCursorOffset: true, readerCursorOffset: disable ? false : null);

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public Task RefCursorInheritedOffsetRejectsBadTailWithoutChangingParentOutcome(bool asynchronous, bool sequential)
            => ReadRefCursorPagesAndRelease(asynchronous, false, sequential, commandFetchSize: 1,
                cursorOffset: true, invalidInitialTail: true, commandCursorOffset: true);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public Task RefCursorParentOffsetFunctionReturnUsesTheSameDefault(bool asynchronous)
            => ReadRefCursorPagesAndRelease(asynchronous, false, true, commandFetchSize: 1,
                cursorOffset: true, commandCursorOffset: true, function: true);

        [Fact]
        public void RefCursorOutputCaptureRejectsTrailingIdentifierBytes()
        {
            var parameters = new OceanBaseParameterCollection();
            parameters.Add(new OceanBaseParameter { ParameterName = "c", Direction = ParameterDirection.Output, OceanBaseDbType = OceanBaseDbType.RefCursor });
            var plan = OracleCommandPlan.Create("pkg.open_cursor", CommandType.StoredProcedure, parameters);
            var column = ResultColumn.Parse(Column("c", 163), OceanBaseCompatibilityMode.Oracle);

            var error = Assert.Throws<ProtocolException>(() => plan.CaptureOutput(new[] { column }, new byte[]?[] { new byte[] { 91, 0, 0, 0, 7 } }));
            Assert.Equal("A cursor identifier requires four bytes.", error.Message);
        }

        [Fact]
        public void RefCursorOutputCaptureRejectsMismatchedRowShape()
        {
            var parameters = new OceanBaseParameterCollection();
            parameters.Add(new OceanBaseParameter { ParameterName = "c", Direction = ParameterDirection.Output, OceanBaseDbType = OceanBaseDbType.RefCursor });
            var plan = OracleCommandPlan.Create("pkg.open_cursor", CommandType.StoredProcedure, parameters);
            var column = ResultColumn.Parse(Column("c", 163), OceanBaseCompatibilityMode.Oracle);

            var error = Assert.Throws<ProtocolException>(() => plan.CaptureOutput(new[] { column }, Array.Empty<byte[]?>()));
            Assert.Equal("Oracle output metadata and row do not match the bound output parameters.", error.Message);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public async Task RefCursorFinalPacketCannotCompleteAfterCancellationOrSessionClose(bool async, bool close)
        {
            var server = Server(async channel =>
            {
                Assert.Equal(new byte[] { 28, 91, 0, 0, 0, 1, 0, 0, 0 }, await StatementCommand(channel, 28));
                await channel.WritePacketAsync(CursorTerminator(130, false));
            });
            using var connection = new OceanBaseConnection(Configuration(server.Port));
            try
            {
                await connection.OpenAsync(); var released = 0;
                using var exchange = new CommandExchange(connection.GetOpenSession(), new ConnectionLog(null), 5, CancellationToken.None, () => released++);
                exchange.OwnCursor(refCursor: true);
                if (async) { await exchange.SendAsync(new byte[] { 28, 91, 0, 0, 0, 1, 0, 0, 0 }, executesSql: false); await exchange.ReceiveAsync(CancellationToken.None); }
                else { exchange.Send(new byte[] { 28, 91, 0, 0, 0, 1, 0, 0, 0 }, executesSql: false); exchange.Receive(); }
                if (close) connection.Close(); else exchange.Cancel();
                Assert.ThrowsAny<Exception>(() => { try { exchange.Complete(); } catch (Exception error) { throw exchange.Fail(error); } });
                Assert.Equal(1, released);
            }
            finally { connection.Close(); server.Stop(); }
            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Theory]
        [InlineData(ParameterDirection.Input)]
        [InlineData(ParameterDirection.InputOutput)]
        public async Task RefCursorInputDirectionsAreRejectedBeforeVersionOrUserSql(ParameterDirection direction)
        {
            var server = Server(async channel => { await Query(channel, "after"); await channel.WritePacketAsync(Ok(1)); });
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync(); using var command = RefCursorCall(connection); command.Parameters[0].Direction = direction;
                Assert.Throws<NotSupportedException>(() => command.ExecuteNonQuery());
                using var after = connection.CreateCommand(); after.CommandText = "after"; Assert.Equal(1, await after.ExecuteNonQueryAsync());
            }
            finally { connection.Close(); server.Stop(); }
            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public Task RefCursorOldHandleAndCommandCannotUseOrCloseReopenedConnection(bool asynchronous)
            => RefCursorOldHandleAndCommandCannotUseOrCloseReopenedConnectionCore(asynchronous, prepared: false);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public Task PreparedRefCursorOldHandleAndCommandCannotUseOrCloseReopenedConnection(bool asynchronous)
            => RefCursorOldHandleAndCommandCannotUseOrCloseReopenedConnectionCore(asynchronous, prepared: true);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RefCursorTruncatedOrTrailingOutputIdCannotPublish(bool trailing)
        {
            var server = Server(async channel =>
            {
                await StatementCommand(channel, 0xa1);
                // Send only through the bad row: the client must reject before any execution tail.
                await channel.WritePacketAsync(OracleExecuteHeader(1, 1, 4));
                await channel.WritePacketAsync(Column("c", 163)); await channel.WritePacketAsync(Eof());
                await channel.WritePacketAsync(Column("c", 163)); await channel.WritePacketAsync(Eof());
                await channel.WritePacketAsync(trailing ? new byte[] { 0, 0, 91, 0, 0, 0, 0 } : new byte[] { 0, 0, 91, 0, 0 });
                await AssertOracleExecuteTransportClosed(channel);
            }, serverVersion: "4.2.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync(); using var command = RefCursorCall(connection);
                var error = await Assert.ThrowsAsync<OceanBaseException>(() => command.ExecuteNonQueryAsync());
                Assert.True(error.IsExecutionOutcomeUnknown); Assert.Equal("old", command.Parameters[0].Value); Assert.Equal(ConnectionState.Broken, connection.State);
                await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally { connection.Close(); server.Stop(); }
        }

        [Fact]
        public async Task RefCursorSiblingCanRetryAfterBusyReaderCompletesWithinTransaction()
        {
            var server = Server(async channel =>
            {
                await TransactionBegin(channel); await StatementCommand(channel, 0xa1);
                await RefCursorOutput(channel, 2, new byte[] { 0, 0, 91, 0, 0, 0, 92, 0, 0, 0 });
                for (var i = 0; i < 2; i++)
                {
                    Assert.Equal(new byte[] { 28, (byte)(91 + i), 0, 0, 0, 128, 0, 0, 0 }, await StatementCommand(channel, 28));
                    await CursorMetadata(channel, 2); await channel.WritePacketAsync(CursorRow(i)); await channel.WritePacketAsync(CursorTerminator(131, false));
                    Assert.Equal(new byte[] { 25, (byte)(91 + i), 0, 0, 0 }, await StatementCommand(channel, 25));
                }
                Assert.Equal(new byte[] { 25, 42, 0, 0, 0 }, await StatementCommand(channel, 25));
                channel.BeginCommand(); await TransactionEnd(channel, false);
            }, serverVersion: "4.2.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync(); using var transaction = (OceanBaseTransaction)await connection.BeginTransactionAsync();
                using var command = RefCursorCall(connection, 2); command.Transaction = transaction; await command.ExecuteNonQueryAsync();
                using var first = Assert.IsType<OceanBaseRefCursor>(command.Parameters[0].Value); using var second = Assert.IsType<OceanBaseRefCursor>(command.Parameters[1].Value);
                using var one = await first.GetDataReaderAsync();
                Assert.Throws<InvalidOperationException>(() => { second.GetDataReader(); }); Assert.Throws<InvalidOperationException>(() => transaction.Commit());
                Assert.True(await one.ReadAsync()); Assert.False(await one.ReadAsync()); first.Dispose();
                using var two = await second.GetDataReaderAsync(); Assert.True(await two.ReadAsync()); Assert.False(await two.ReadAsync()); second.Dispose();
                await transaction.RollbackAsync();
            }
            finally { connection.Close(); server.Stop(); }
            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RefCursorNullOrEmptyOutputClosesOnlyParent(bool empty)
        {
            var server = Server(async channel =>
            {
                await StatementCommand(channel, 0xa1);
                await RefCursorOutput(channel, row: new byte[] { 0, 4 }, empty: empty);
                Assert.Equal(new byte[] { 25, 42, 0, 0, 0 }, await StatementCommand(channel, 25));
            }, serverVersion: "4.2.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync(); using var command = RefCursorCall(connection);
                await command.ExecuteNonQueryAsync(); Assert.Equal(DBNull.Value, command.Parameters[0].Value);
                command.Dispose(); await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally { connection.Close(); server.Stop(); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RefCursorSiblingsCloseIndependentlyAndLastReleaseClosesParent(bool alias)
        {
            var server = Server(async channel =>
            {
                await StatementCommand(channel, 0xa1);
                await RefCursorOutput(channel, 2, new byte[] { 0, 0, 91, 0, 0, 0, alias ? (byte)91 : (byte)92, 0, 0, 0 });
                if (!alias) Assert.Equal(new byte[] { 25, 91, 0, 0, 0 }, await StatementCommand(channel, 25));
                Assert.Equal(new byte[] { 28, alias ? (byte)91 : (byte)92, 0, 0, 0, 128, 0, 0, 0 }, await StatementCommand(channel, 28));
                await CursorMetadata(channel, 2); await channel.WritePacketAsync(CursorTerminator(130, false));
                Assert.Equal(new byte[] { 25, alias ? (byte)91 : (byte)92, 0, 0, 0 }, await StatementCommand(channel, 25));
                Assert.Equal(new byte[] { 25, 42, 0, 0, 0 }, await StatementCommand(channel, 25));
            }, serverVersion: "4.2.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync(); using var command = RefCursorCall(connection, 2); await command.ExecuteNonQueryAsync();
                using var first = Assert.IsType<OceanBaseRefCursor>(command.Parameters[0].Value);
                using var second = Assert.IsType<OceanBaseRefCursor>(command.Parameters[1].Value);
                if (alias) Assert.Same(first, second); else first.Dispose();
                command.Dispose();
                using var reader = await second.GetDataReaderAsync(); Assert.False(reader.HasRows); Assert.False(await reader.ReadAsync());
                await second.DisposeAsync(); await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally { connection.Close(); server.Stop(); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RefCursorTailErrorPreservesOldOutputAndClosesStagedIds(bool async)
        {
            var server = Server(async channel =>
            {
                await StatementCommand(channel, 0xa1); await RefCursorOutput(channel, error: true);
                Assert.Equal(new byte[] { 25, 91, 0, 0, 0 }, await StatementCommand(channel, 25));
                Assert.Equal(new byte[] { 25, 42, 0, 0, 0 }, await StatementCommand(channel, 25));
            }, serverVersion: "4.2.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync(); using var command = RefCursorCall(connection);
                var error = await Assert.ThrowsAsync<OceanBaseException>(async () => { if (async) await command.ExecuteNonQueryAsync(); else command.ExecuteNonQuery(); });
                Assert.False(error.IsExecutionOutcomeUnknown); Assert.Equal("old", command.Parameters[0].Value); Assert.Equal(ConnectionState.Open, connection.State);
                command.Dispose(); await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally { connection.Close(); server.Stop(); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RefCursorTransactionContextCannotBeReusedAfterCompletion(bool transactional)
        {
            var server = Server(async channel =>
            {
                if (transactional) await TransactionBegin(channel);
                await StatementCommand(channel, 0xa1); await RefCursorOutput(channel);
                channel.BeginCommand();
                if (!transactional) await TransactionBegin(channel);
                await TransactionEnd(channel, false);
                Assert.Equal(new byte[] { 25, 91, 0, 0, 0 }, await StatementCommand(channel, 25));
                Assert.Equal(new byte[] { 25, 42, 0, 0, 0 }, await StatementCommand(channel, 25));
            }, serverVersion: "4.2.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync(); OceanBaseTransaction? transaction = transactional ? (OceanBaseTransaction)await connection.BeginTransactionAsync() : null;
                using var command = RefCursorCall(connection); command.Transaction = transaction; await command.ExecuteNonQueryAsync();
                using var cursor = Assert.IsType<OceanBaseRefCursor>(command.Parameters[0].Value);
                transaction ??= (OceanBaseTransaction)await connection.BeginTransactionAsync(); await transaction.RollbackAsync();
                Assert.Throws<InvalidOperationException>(() => { cursor.GetDataReader(); });
                cursor.Dispose(); transaction.Dispose(); await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally { connection.Close(); server.Stop(); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public Task RefCursorEarlyReaderOrCursorCloseDestroysUnreadSession(bool disposeCursor)
            => RefCursorEarlyReaderOrCursorCloseDestroysUnreadSessionCore(disposeCursor);

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public Task RefCursorFetchCancellationOrTimeoutDoesNotReclassifyCompletedSql(bool timeout, bool nextPage)
            => RefCursorFetchCancellationOrTimeoutDoesNotReclassifyCompletedSqlCore(timeout, nextPage);

        [Theory]
        [InlineData("error")]
        [InlineData("no-progress")]
        [InlineData("extra-row")]
        [InlineData("changed-metadata")]
        public Task RefCursorBadFetchBreaksSessionWithoutClaimingSqlOutcomeUnknown(string kind)
            => RefCursorBadFetchBreaksSessionWithoutClaimingSqlOutcomeUnknownCore(kind);
}
}
