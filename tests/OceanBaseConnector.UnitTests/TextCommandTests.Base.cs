using OceanBaseConnector.Acceptance;
using OceanBaseConnector.Internal.Protocol;
using OceanBaseConnector.Internal.Session;
using OceanBaseConnector.Internal.Sql;
using OceanBaseConnector.Internal.Values;
using OceanBaseConnector.Internal;
using OceanBaseConnector.UnitTests.Protocol;
using OceanBaseConnector.UnitTests.TestInfrastructure;
using OceanBaseConnector.UnitTests.Transport;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Data.Common;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Net;
using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System.Transactions;
using System;
using Xunit;

namespace OceanBaseConnector.UnitTests
{
    public abstract class TextCommandTests
    {
        public static IEnumerable<object[]> NetworkAcceptanceRows()
        {
            foreach (var oracle in new[]
            {
                false,
                true
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var scenario in new[]
                    {
                        "insert.before-forward",
                        "insert.partial-request",
                        "insert.whole-response",
                        "insert.partial-response",
                        "commit.whole-response",
                        "commit.partial-response",
                        "rollback.whole-response",
                        "rollback.partial-response"
                    }

                    )
                        yield return new object[]
                        {
                            oracle,
                            asynchronous,
                            scenario,
                            false
                        };
            yield return new object[]
            {
                false,
                true,
                "insert.whole-response",
                true
            };
            yield return new object[]
            {
                true,
                false,
                "commit.partial-response",
                true
            };
        }

        public static IEnumerable<object[]> Ob20TraceAcceptanceRows()
        {
            foreach (var oracle in new[]
            {
                false,
                true
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var profile in new[]
                    {
                        "ob20",
                        "trace-legacy",
                        "trace-modern",
                        "declined-ob20",
                        "declined-trace"
                    }

                    )
                        yield return new object[]
                        {
                            oracle,
                            asynchronous,
                            profile,
                            "success"
                        };
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var failure in new[]
                {
                    "no-policy",
                    "mismatch",
                    "wrong-value",
                    "truncated",
                    "cancel"
                }

                )
                    yield return new object[]
                    {
                        true,
                        asynchronous,
                        "trace-modern",
                        failure
                    };
        }

        internal static byte[] Ob20AcceptanceFrame(byte sequence, byte[] payload) => new[]
        {
            (byte)payload.Length,
            (byte)(payload.Length >> 8),
            (byte)(payload.Length >> 16),
            sequence
        }.Concat(payload).ToArray();
        internal static byte[] Ob20AcceptanceResult(params string[] values)
        {
            using var bytes = new MemoryStream();
            byte sequence = 1;
            bytes.Write(Ob20AcceptanceFrame(sequence++, new[] { (byte)values.Length }));
            foreach (var value in values)
                bytes.Write(Ob20AcceptanceFrame(sequence++, Column("n", 253)));
            bytes.Write(Ob20AcceptanceFrame(sequence++, Eof()));
            using var row = new MemoryStream();
            foreach (var value in values)
            {
                var text = Encoding.UTF8.GetBytes(value);
                row.WriteByte((byte)text.Length);
                row.Write(text);
            }

            bytes.Write(Ob20AcceptanceFrame(sequence++, row.ToArray()));
            bytes.Write(Ob20AcceptanceFrame(sequence, Eof()));
            return bytes.ToArray();
        }

        public static IEnumerable<object[]> TopologyAcceptanceRows()
        {
            foreach (var oracle in new[] { false, true })
                foreach (var asynchronous in new[] { false, true })
                    foreach (var scenario in new[] { "idle-refresh", "borrowed-isolation", "tcp-fallback" })
                        yield return new object[] { oracle, asynchronous, scenario, false, false };
            yield return new object[] { false, true, "idle-refresh", true, false };
            yield return new object[] { true, false, "borrowed-isolation", true, false };
            yield return new object[] { false, true, "idle-refresh", false, true };
        }

        internal static byte[] ZeroAcceptanceBinaryFields(int row) => row switch
        {
            0 => new byte[]
            {
                4,
                232,
                7,
                2,
                29,
                11,
                232,
                7,
                2,
                29,
                1,
                2,
                3,
                64,
                226,
                1,
                0
            },
            1 => new byte[]
            {
                4,
                232,
                7,
                0,
                12,
                11,
                232,
                7,
                2,
                0,
                1,
                2,
                3,
                64,
                226,
                1,
                0
            },
            2 => new byte[]
            {
                0,
                0
            },
            _ => Array.Empty<byte>(),
        };
        internal static byte[] ZeroAcceptanceTextFields(int row) => row switch
        {
            0 => WithLength(Encoding.ASCII.GetBytes("2024-02-29")).Concat(WithLength(Encoding.ASCII.GetBytes("2024-02-29 01:02:03.123456"))).ToArray(),
            1 => WithLength(Encoding.ASCII.GetBytes("2024-00-12")).Concat(WithLength(Encoding.ASCII.GetBytes("2024-02-00 01:02:03.123456"))).ToArray(),
            2 => WithLength(Encoding.ASCII.GetBytes("0000-00-00")).Concat(WithLength(Encoding.ASCII.GetBytes("0000-00-00 00:00:00.000000"))).ToArray(),
            _ => new byte[]
            {
                251,
                251
            },
        };
        public sealed class BlockingPromotableResource : IPromotableSinglePhaseNotification, IDisposable
        {
            internal readonly ManualResetEventSlim Entered = new ManualResetEventSlim();
            internal readonly ManualResetEventSlim Continue = new ManualResetEventSlim();
            public void Initialize()
            {
                Entered.Set();
                if (!Continue.Wait(TimeSpan.FromSeconds(10)))
                    throw new TimeoutException();
                throw new InvalidOperationException("Controlled competing initialization failure.");
            }

            public byte[] Promote() => throw new NotSupportedException();
            public void Rollback(SinglePhaseEnlistment enlistment) => enlistment.Aborted();
            public void SinglePhaseCommit(SinglePhaseEnlistment enlistment) => enlistment.Committed();
            public void Dispose()
            {
                Entered.Dispose();
                Continue.Dispose();
            }
        }

        internal static async Task AmbientControl(PacketChannel channel, string sql, byte status)
        {
            Assert.Equal(OceanBaseCommand.SqlPacket(sql, 3), await StatementCommand(channel, 3));
            await channel.WritePacketAsync(TimeZoneOk("+00:00", status: status));
        }

        internal static async Task AmbientBegin(PacketChannel channel, bool oracle)
        {
            await AmbientControl(channel, "SET SESSION TRANSACTION ISOLATION LEVEL READ COMMITTED", (byte)(oracle ? 6 : 2));
            await AmbientControl(channel, "set autocommit = 0", (byte)(oracle ? 4 : 0));
        }

        internal static async Task AmbientEnd(PacketChannel channel, bool oracle, bool commit)
        {
            await AmbientControl(channel, commit ? "COMMIT" : "ROLLBACK", (byte)(oracle ? 4 : 0));
            await AmbientControl(channel, "set autocommit = 1", (byte)(oracle ? 6 : 2));
        }

        internal async Task VerifyAmbientRejectsSecondConnection(bool asynchronous, bool automatic, bool oracle)
        {
            var first = CacheServer(oracle, async channel =>
            {
                await AmbientBegin(channel, oracle);
                await AmbientEnd(channel, oracle, false);
            });
            var received = new List<string>();
            var second = CacheServer(oracle, async channel =>
            {
                while (true)
                {
                    byte[] packet;
                    try
                    {
                        channel.BeginCommand();
                        packet = await channel.ReadPacketAsync();
                    }
                    catch (ProtocolException)
                    {
                        break;
                    }
                    catch (IOException)
                    {
                        break;
                    }

                    Assert.Equal(3, packet[0]);
                    var sql = Encoding.UTF8.GetString(packet, 1, packet.Length - 1);
                    received.Add(sql);
                    await channel.WritePacketAsync(Ok(status: (byte)(sql == "set autocommit = 1" ? oracle ? 6 : 2 : oracle ? 4 : 0)));
                }
            });
            using var owner = new OceanBaseConnection(Configuration(first.Port));
            using var other = new OceanBaseConnection(Configuration(second.Port));
            using var transaction = new CommittableTransaction(new TransactionOptions { IsolationLevel = System.Transactions.IsolationLevel.ReadCommitted });
            try
            {
                using (var scope = automatic ? new TransactionScope(transaction, TransactionScopeAsyncFlowOption.Enabled) : null)
                {
                    if (asynchronous)
                        await owner.OpenAsync();
                    else
                        owner.Open();
                    if (!automatic)
                        owner.EnlistTransaction(transaction);
                    if (automatic)
                        await Assert.ThrowsAsync<NotSupportedException>(() => asynchronous ? other.OpenAsync() : RunSync(other.Open));
                    else
                    {
                        if (asynchronous)
                            await other.OpenAsync();
                        else
                            other.Open();
                        using var clone = transaction.Clone();
                        Assert.Throws<NotSupportedException>(() => other.EnlistTransaction(clone));
                    }
                }
            }
            finally
            {
                if (transaction.TransactionInformation.Status == TransactionStatus.Active)
                    transaction.Rollback();
                owner.Close();
                other.Close();
                first.Stop();
                second.Stop();
            }

            await Task.WhenAll(first.Completion, second.Completion).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Empty(received);
        }

        public sealed class OtherPromotableResource : IPromotableSinglePhaseNotification
        {
            public void Initialize()
            {
            }

            public byte[] Promote() => throw new NotSupportedException();
            public void Rollback(SinglePhaseEnlistment enlistment) => enlistment.Aborted();
            public void SinglePhaseCommit(SinglePhaseEnlistment enlistment) => enlistment.Committed();
        }

        public static IEnumerable<object[]> AnonymousOutputCases()
        {
            foreach (var async in new[]
            {
                false,
                true
            }

            )
                foreach (var direction in new[]
                {
                    ParameterDirection.Output,
                    ParameterDirection.InputOutput,
                    ParameterDirection.ReturnValue
                }

                )
                    foreach (var name in new[]
                    {
                        "NUMBER",
                        "VARCHAR2",
                        "CHAR",
                        "RAW",
                        "DATE",
                        "TIMESTAMP",
                        "INTERVAL YEAR TO MONTH",
                        "INTERVAL DAY TO SECOND"
                    }

                    )
                        yield return new object[]
                        {
                            async,
                            direction,
                            name
                        };
        }

        public static IEnumerable<object[]> AnonymousOutputResults()
        {
            foreach (var async in new[]
            {
                false,
                true
            }

            )
                foreach (var result in new[]
                {
                    "value",
                    "null",
                    "empty",
                    "zero",
                    "tail-error",
                    "wrong-element",
                    "wrong-null",
                    "wrong-zero",
                    "wrong-named",
                    "wrong-scalar",
                    "unknown-element"
                }

                )
                    yield return new object[]
                    {
                        async,
                        result
                    };
        }

        public static IEnumerable<object[]> BatchAnonymousScalarCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var element in new byte[]
                {
                    0,
                    203,
                    253,
                    12,
                    202
                }

                )
                    foreach (var api in new[]
                    {
                        "reader",
                        "scalar",
                        "nonquery"
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            element,
                            api
                        };
        }

        internal static async Task PrepareAnonymousBatchResult(PacketChannel channel, byte id, byte element)
        {
            await StatementCommand(channel, 22);
            await channel.WritePacketAsync(new byte[] { 0, id, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
            await channel.WritePacketAsync(ComplexColumn("", "", element: element));
            await channel.WritePacketAsync(Eof());
        }

        internal static async Task ReplyAnonymousBatchResult(PacketChannel channel, byte element, params byte[][] rows)
        {
            channel.BeginResponse();
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(ComplexColumn("", "", element: element));
            await channel.WritePacketAsync(Eof());
            foreach (var row in rows)
                await channel.WritePacketAsync(row);
            await channel.WritePacketAsync(Eof());
        }

        internal static (byte[] Wire, object Value) AnonymousBatchScalar(byte element)
        {
            switch (element)
            {
                case 0:
                    return (WithLength(Encoding.UTF8.GetBytes("123456789012345678901234567890.12345678")), new OceanBaseDecimal(System.Numerics.BigInteger.Parse("12345678901234567890123456789012345678"), 8));
                case 203:
                    return (new byte[] { 3, 0, 39, 255 }, new byte[] { 0, 39, 255 });
                case 253:
                    return (WithLength(Encoding.UTF8.GetBytes("患者🙂")), "患者🙂");
                case 12:
                    return (Convert.FromHexString("07E8070203040506"), new DateTime(2024, 2, 3, 4, 5, 6));
                default:
                    return (Convert.FromHexString("0C1418020304050615CD5B0709"), new OceanBaseTimestamp(new DateTime(2024, 2, 3, 4, 5, 6), 123456789, 9));
            }
        }

        internal static void CheckAnonymousBatchScalar(OceanBaseComplexValue value, object expected)
        {
            var members = value.GetValues();
            Assert.Equal(3, members.Length);
            Assert.Null(members[1]);
            for (var i = 0; i < 3; i += 2)
                if (expected is byte[] bytes)
                    Assert.Equal(bytes, Assert.IsType<byte[]>(members[i]));
                else
                    Assert.Equal(expected, members[i]);
        }

        public static IEnumerable<object[]> BatchAnonymousLobCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var character in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var api in new[]
                    {
                        "reader",
                        "scalar",
                        "nonquery"
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            character,
                            api
                        };
        }

        public static IEnumerable<object[]> BatchComplexLobResultCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var collection in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var character in new[]
                    {
                        false,
                        true
                    }

                    )
                        for (var api = 0; api < 3; api++)
                            yield return new object[]
                            {
                                asynchronous,
                                collection,
                                character,
                                api
                            };
        }

        internal static IEnumerable<OceanBaseLob> ComplexResultLobs(OceanBaseComplexValue value)
        {
            foreach (var member in value.GetValues())
            {
                if (member is OceanBaseLob lob)
                    yield return lob;
                else if (member is OceanBaseComplexValue nested)
                    foreach (var child in ComplexResultLobs(nested))
                        yield return child;
            }
        }

        internal static async Task PrepareComplexLobResult(PacketChannel channel, byte id)
        {
            await StatementCommand(channel, 22);
            await channel.WritePacketAsync(new byte[] { 0, id, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
            await channel.WritePacketAsync(ComplexColumn());
            await channel.WritePacketAsync(Eof());
        }

        internal static async Task ReplyComplexLobResult(PacketChannel channel, byte[]? value)
        {
            channel.BeginResponse();
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(ComplexColumn());
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(value == null ? new byte[] { 0, 4 } : new byte[] { 0, 0 }.Concat(value).ToArray());
            await channel.WritePacketAsync(Eof());
        }

        internal static async Task ComplexNestedLobType(PacketChannel channel)
        {
            await ComplexDictionaryReply(channel, 61, "Owner", "Thing", true, new[] { "Owner", "Thing", "OBJECT", "2" });
            await StatementCommand(channel, 25);
            await ComplexDictionaryReply(channel, 62, "Owner", "Thing", false, new[] { "A", "1", "Owner", "Leaf", "OBJECT" }, new[] { "B", "2", null, "BLOB", "BLOB" });
            await StatementCommand(channel, 25);
            await ComplexScalarType(channel, name: "Leaf", scalar: "BLOB", collection: false);
        }

        internal static byte[] ComplexLobPair(bool nested, byte[] second) => (nested ? new byte[]
        {
            0,
            0
        }

        : new byte[]
        {
            2,
            0
        }

        ).Concat(WithLength(InlineLob(new byte[] { 1 }))).Concat(WithLength(second)).ToArray();
        internal static async Task BatchObjectTextResponse(PacketChannel channel, string value)
        {
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(ComplexColumn("", "Thing"));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(WithLength(Encoding.UTF8.GetBytes(value)));
            await channel.WritePacketAsync(new byte[] { 251 });
            await channel.WritePacketAsync(Eof());
        }

        internal static async Task CheckRewritePlan(Action<OceanBaseBatch> arrange, Action<OceanBaseBatch.Operation> check)
        {
            var server = MySqlProcedureServer(async channel => Assert.Equal(0, await channelStreamRead(channel)));
            using var connection = new OceanBaseConnection(Configuration(server.Port));
            try
            {
                await connection.OpenAsync();
                using var batch = (OceanBaseBatch)connection.CreateBatch();
                arrange(batch);
                using var operation = (OceanBaseBatch.Operation)typeof(OceanBaseBatch).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(batch, new object[] { CommandBehavior.Default, CancellationToken.None })!;
                check(operation);
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal static OceanBaseCommand PlanRewrite(OceanBaseBatch.Operation operation, int index, out int rows)
        {
            var arguments = new object[]
            {
                operation,
                index,
                0
            };
            var command = (OceanBaseCommand)typeof(OceanBaseBatch).GetMethod("RewriteCommand", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, arguments)!;
            rows = (int)arguments[2];
            return command;
        }

        internal static object? RewriteShape(string sql)
        {
            var type = typeof(OceanBaseBatch).Assembly.GetType("OceanBaseConnector.Internal.Sql.MySqlInsertRewrite");
            Assert.NotNull(type);
            return type.GetMethod("TryParse", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { sql, CancellationToken.None });
        }

        internal static async Task BatchTextResult(PacketChannel channel, string value, byte status = 6, bool terminate = true)
        {
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(Column("value", 253));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(new[] { (byte)value.Length }.Concat(System.Text.Encoding.UTF8.GetBytes(value)).ToArray());
            if (terminate)
                await channel.WritePacketAsync(Eof(status));
        }

        public static IEnumerable<object[]> LimitedMultiSendCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var limit in new[]
                {
                    CommandBehavior.SingleRow,
                    CommandBehavior.SingleResult,
                    CommandBehavior.SingleRow | CommandBehavior.SingleResult
                }

                )
                    foreach (var sequential in new[]
                    {
                        false,
                        true
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            limit,
                            sequential,
                            2
                        };
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var advance in new[]
                {
                    0,
                    1
                }

                )
                    yield return new object[]
                    {
                        asynchronous,
                        CommandBehavior.SingleRow,
                        true,
                        advance
                    };
        }

        internal static async Task LimitedMultiSendPrepare(PacketChannel channel)
        {
            await StatementCommand(channel, 22);
            await channel.WritePacketAsync(UnsupportedPrepare());
            await StatementCommand(channel, 22);
            await Prepared(channel, 90, 0, columns: 1);
            await StatementCommand(channel, 22);
            await Prepared(channel, 91, 0);
        }

        internal static async Task LimitedMultiSendGroup(PacketChannel channel)
        {
            channel.BeginCommand();
            await Query(channel, "select prefix");
            Assert.Equal(90, (await StatementCommand(channel, 23))[1]);
        }

        internal static async Task LimitedMultiSendHiddenReply(PacketChannel channel)
        {
            channel.BeginResponse();
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(Column("hidden", 253));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(new byte[] { 0, 0, 1, 120 });
            await channel.WritePacketAsync(Eof());
        }

        public static IEnumerable<object[]> ClosingLobReaderCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var character in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var shape in new[]
                    {
                        "root",
                        "named",
                        "anonymous"
                    }

                    )
                        foreach (var owned in new[]
                        {
                            false,
                            true
                        }

                        )
                            foreach (var sequential in new[]
                            {
                                false,
                                true
                            }

                            )
                                if (shape != "named" || !owned)
                                    yield return new object[]
                                    {
                                        asynchronous,
                                        character,
                                        shape,
                                        owned,
                                        sequential
                                    };
        }

        internal static async Task BatchLobPrepared(PacketChannel channel, byte id, byte type)
        {
            await StatementCommand(channel, 22);
            await channel.WritePacketAsync(new byte[] { 0, id, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
            await channel.WritePacketAsync(Column("lob", type));
            await channel.WritePacketAsync(Eof());
        }

        internal static async Task BatchLobReply(PacketChannel channel, byte type, byte[]? locator)
        {
            channel.BeginResponse();
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(Column("lob", type));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(locator == null ? new byte[] { 0, 4 } : new byte[] { 0, 0 }.Concat(WithLength(locator)).ToArray());
            await channel.WritePacketAsync(Eof());
        }

        public static IEnumerable<object[]> ResourceReturningCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var kind in new[]
                {
                    "blob",
                    "clob",
                    "object-blob",
                    "object-clob",
                    "object-raw",
                    "collection-blob",
                    "collection-raw"
                }

                )
                    foreach (var api in new[]
                    {
                        "nonquery",
                        "scalar",
                        "reader"
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            kind,
                            api
                        };
        }

        internal static byte[] ReturningResourceField(byte[] content, bool complex, bool collection, bool lob)
        {
            var field = WithLength(lob ? InlineLob(content) : content);
            return complex ? (collection ? new byte[]
            {
                1,
                0
            }

            : new byte[]
            {
                0
            }

            ).Concat(field).ToArray() : field;
        }

        internal static async Task ReturningResourceReply(PacketChannel channel, byte id, byte code, byte[]? field, bool metadataMarker = false, bool fail = false, bool extraRow = false, bool tail = true)
        {
            channel.BeginResponse();
            var header = OracleExecuteHeader(flags: metadataMarker ? 0u : 4u);
            header[1] = id;
            await channel.WritePacketAsync(header);
            await channel.WritePacketAsync(Column("in", 8));
            await channel.WritePacketAsync(Column("out", 6));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(code == 160 ? ComplexColumn("", "", element: 255) : Column("value", code));
            await channel.WritePacketAsync(metadataMarker ? new byte[] { 254, 0, 0, 0, 16 } : Eof());
            await channel.WritePacketAsync(field == null ? new byte[] { 0, 4 } : new byte[] { 0, 0 }.Concat(field).ToArray());
            if (extraRow)
                await channel.WritePacketAsync(new byte[] { 0, 0 }.Concat(field!).ToArray());
            await channel.WritePacketAsync(Eof());
            if (tail)
                await channel.WritePacketAsync(fail ? Error() : Ok(1));
        }

        public static IEnumerable<object[]> BatchReturningCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var api in new[]
                {
                    "nonquery",
                    "scalar",
                    "reader",
                    "singleRow",
                    "singleResult"
                }

                )
                    foreach (var inputOutput in new[]
                    {
                        false,
                        true
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            api,
                            inputOutput
                        };
        }

        internal static OceanBaseParameter BatchReturningItem(System.Data.Common.DbBatch batch, long input, bool inputOutput = false)
        {
            var item = BatchItem(batch, "insert into t values (:input) returning id into :output");
            item.Parameters.Add(new OceanBaseParameter { ParameterName = "input", Value = input });
            var output = new OceanBaseParameter
            {
                ParameterName = "output",
                DbType = DbType.Int64,
                Direction = inputOutput ? ParameterDirection.InputOutput : ParameterDirection.Output,
                Value = -1L
            };
            item.Parameters.Add(output);
            return output;
        }

        internal static async Task BatchReturningRequest(PacketChannel channel, long input, bool inputOutput = false, uint id = 0, long oldValue = -1)
        {
            var parameters = new byte[]
            {
                inputOutput ? (byte)0 : (byte)2,
                1,
                8,
                0,
                inputOutput ? (byte)8 : (byte)6,
                0
            }.Concat(BitConverter.GetBytes(input));
            if (inputOutput)
                parameters = parameters.Concat(BitConverter.GetBytes(oldValue));
            Assert.Equal(OraclePrepareExecutePacket.Build(id, "insert into t values (?) returning id into ?", 2, parameters.ToArray()), await StatementCommand(channel, 0xa1));
        }

        internal static async Task BatchReturningReply(PacketChannel channel, byte id, long? value, bool tail = true, uint flags = 4, bool extraRow = false)
        {
            channel.BeginResponse();
            var header = OracleExecuteHeader(flags: flags);
            header[1] = id;
            await channel.WritePacketAsync(header);
            await channel.WritePacketAsync(Column("in", 8));
            await channel.WritePacketAsync(Column("out", 8));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(Column("value", 8));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(value.HasValue ? new byte[] { 0, 0 }.Concat(BitConverter.GetBytes(value.Value)).ToArray() : new byte[] { 0, 4 });
            if (extraRow)
                await channel.WritePacketAsync(new byte[] { 0, 0 }.Concat(BitConverter.GetBytes(99L)).ToArray());
            await channel.WritePacketAsync(Eof());
            if (tail)
                await channel.WritePacketAsync(Ok(1));
        }

        public static IEnumerable<object[]> RoutineCursorCases() =>
            from asynchronous in new[]
            {
                false,
                true
            }

            from owned in new[]
            {
                false,
                true
            }

            from scalar in new[]
            {
                false,
                true
            }

            select new object[]
            {
                asynchronous,
                owned,
                scalar
            };
        internal static OceanBaseParameter AddRoutineBarrier(System.Data.Common.DbBatch batch)
        {
            var routine = BatchItem(batch, "pkg.proc");
            routine.CommandType = CommandType.StoredProcedure;
            routine.Parameters.Add(new OceanBaseParameter { ParameterName = "input", Value = 7L });
            var output = new OceanBaseParameter
            {
                ParameterName = "output",
                Direction = ParameterDirection.Output,
                Value = -1L
            };
            routine.Parameters.Add(output);
            return output;
        }

        internal static async Task RoutineBarrierSelect(PacketChannel channel, byte first)
        {
            channel.BeginResponse();
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(Column("value", 8));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(new byte[] { 1, first });
            await channel.WritePacketAsync(new byte[] { 1, (byte)(first + 1) });
            await channel.WritePacketAsync(Eof());
        }

        public static IEnumerable<object[]> RoutineBarrierCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var api in new[]
                {
                    "reader",
                    "nonquery",
                    "scalar",
                    "singleResult",
                    "singleRow"
                }

                )
                    foreach (var block in new[]
                    {
                        false,
                        true
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            api,
                            block
                        };
        }

        internal static async Task RoutineBarrierGroup(PacketChannel channel, byte first)
        {
            for (var i = 0; i < 2; i++)
            {
                await StatementCommand(channel, 22);
                await Prepared(channel, (byte)(first + i), 0);
            }

            // Both executions must arrive before either response is sent.
            Assert.Equal(first, (await StatementCommand(channel, 23))[1]);
            Assert.Equal(first + 1, (await StatementCommand(channel, 23))[1]);
            channel.BeginResponse();
            await channel.WritePacketAsync(Ok(1));
            channel.BeginResponse();
            await channel.WritePacketAsync(Ok(2));
        }

        public static IEnumerable<object[]> SequentialMultiSendCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var binaryFirst in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var ownership in new[]
                    {
                        0,
                        1,
                        2
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            binaryFirst,
                            ownership
                        };
        }

        internal static async Task SequentialBatchPrepare(PacketChannel channel, bool binary, bool first)
        {
            await StatementCommand(channel, 22);
            if (!binary)
            {
                await channel.WritePacketAsync(UnsupportedPrepare());
                return;
            }

            await channel.WritePacketAsync(new byte[] { 0, 90, 0, 0, 0, first ? (byte)2 : (byte)1, 0, 0, 0, 0, 0, 0 });
            await channel.WritePacketAsync(Column("value", first ? (byte)252 : (byte)253, first ? (ushort)63 : (ushort)45));
            if (first)
                await channel.WritePacketAsync(Column("id", 8));
            await channel.WritePacketAsync(Eof());
        }

        internal static DbBatchCommand BatchItem(DbBatch batch, string sql)
        {
            var item = batch.CreateBatchCommand();
            item.CommandText = sql;
            batch.BatchCommands.Add(item);
            return item;
        }

        public static IEnumerable<object[]> TinyBooleanReaderCases()
        {
            foreach (var binary in new[]
            {
                false,
                true
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var sequential in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var boolean in new[]
                        {
                            false,
                            true
                        }

                        )
                            yield return new object[]
                            {
                                binary,
                                asynchronous,
                                sequential,
                                boolean
                            };
        }

        internal static LoopbackServer MySqlBehaviorServer(Func<PacketChannel, Task> exchange, bool foundRows = true) => LoopbackServer.Start(async client =>
        {
            var channel = new PacketChannel(client.GetStream());
            await channel.WritePacketAsync(ProtocolFixture.Load("initial-handshake-oceanbase").Payload);
            var authentication = await channel.ReadPacketAsync();
            Assert.Equal(foundRows, (authentication[0] & 2) != 0);
            await channel.WritePacketAsync(Ok(status: 2));
            await ServerIdentity.ReplyAsync(channel, oracle: false);
            channel.BeginCommand();
            await exchange(channel);
        });
        internal static ResultColumn BitColumn(uint width, OceanBaseCompatibilityMode mode = OceanBaseCompatibilityMode.MySql, byte scale = 0, ushort flags = 0) => ResultColumn.Parse(SchemaColumn("bits", 16, width, scale: scale, charset: 63, flags: flags), mode);
        public static IEnumerable<object[]> BitWidths()
        {
            for (var width = 1; width <= 64; width++)
                yield return new object[]
                {
                    width
                };
        }

        internal static byte[] BitBytes(ulong value, int width)
        {
            var bytes = new byte[(width + 7) / 8];
            for (var i = bytes.Length - 1; i >= 0; i--)
            {
                bytes[i] = (byte)value;
                value >>= 8;
            }

            return bytes;
        }

        public static IEnumerable<object[]> BlobFamilyReaderCases()
        {
            foreach (byte type in new byte[]
            {
                249,
                250,
                251
            }

            )
                foreach (var raw in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var oracle in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var asynchronous in new[]
                        {
                            false,
                            true
                        }

                        )
                            foreach (var binary in new[]
                            {
                                false,
                                true
                            }

                            )
                                foreach (var sequential in new[]
                                {
                                    false,
                                    true
                                }

                                )
                                    yield return new object[]
                                    {
                                        type,
                                        raw,
                                        oracle,
                                        asynchronous,
                                        binary,
                                        sequential
                                    };
        }

        public static IEnumerable<object[]> CatalogMatrix()
        {
            foreach (var name in CatalogSamples.Names)
                foreach (var mysql in new[]
                {
                    false,
                    true
                }

                )
                    if (!mysql || name != "Types" && name != "Synonyms")
                        foreach (var asynchronous in new[]
                        {
                            false,
                            true
                        }

                        )
                            yield return new object[]
                            {
                                name,
                                mysql,
                                asynchronous
                            };
        }

        internal static byte[][] CatalogPackets(string collection, bool mysql, bool binary = false, string? fault = null)
        {
            var(names, values) = CatalogSamples.Row(collection, mysql);
            if (fault == "name")
                names[0] = "WRONG";
            if (fault == "number")
                values[4] = "not a number";
            if (fault == "overflow")
                values[6] = "2147483648";
            if (fault == "fraction")
                values[6] = "1.00000000000000000000000000001";
            if (fault == "prefix")
                values[8] = "4294967295";
            using var row = new MemoryStream();
            if (binary)
            {
                row.WriteByte(0);
                var nulls = new byte[(names.Length + 9) / 8];
                for (var i = 0; i < values.Length; i++)
                    if (values[i] == null)
                        nulls[(i + 2) / 8] |= (byte)(1 << ((i + 2) % 8));
                row.Write(nulls);
            }

            foreach (var value in values)
            {
                if (value == null)
                {
                    if (!binary)
                        row.WriteByte(251);
                    continue;
                }

                var bytes = Encoding.UTF8.GetBytes(value);
                row.WriteByte((byte)bytes.Length);
                row.Write(bytes);
            }

            return new[]
            {
                new[]
                {
                    (byte)names.Length
                }
            }.Concat(names.Select(x => Column(x, 253))).Concat(new[] { Eof(), row.ToArray(), Eof() }).ToArray();
        }

        public static IEnumerable<object[]> CharacterSetReaderCases()
        {
            for (var sample = 0; sample < CharacterSetFixture.Samples.Length; sample++)
                foreach (var oracle in new[] { false, true })
                    foreach (var asynchronous in new[] { false, true })
                        foreach (var binary in new[] { false, true })
                            foreach (var sequential in new[] { false, true })
                                yield return new object[] { sample, oracle, asynchronous, binary, sequential };
        }

        public static IEnumerable<object[]> ResultCharacterSets()
        {
            foreach (var(ids, text, hex, width)in new[]
            {
                (new ushort[] { 11, 65, 331, 346, 361 }, "ASCII\0  ", "4153434949002020", 1),
                (new ushort[] { 3, 69, 338, 353, 368 }, "\u0080\u009f¤ŒŸœÿ\0  ", "809FA8D7DDF7FD002020", 1),
                (new ushort[] { 18, 89, 332, 347, 362 }, "\u0080\u009fกฺ฿๛\0  ", "809FA1DADFFB002020", 1),
                (new ushort[] { 19, 85 }, "한글\0  ", "C7D1B1DB002020", 2),
                (new ushort[] { 4, 80 }, "Çøı\0  ", "809BD5002020", 1),
                (new ushort[] { 6, 72 }, "À₤Ÿ\0  ", "A1AFEE002020", 1),
                (new ushort[] { 39, 53 }, "Ä€ﬁ\0  ", "80DBDE002020", 1),
                (new ushort[] { 10, 82 }, "ÉÄÖÅÜéäöåü\0  ", "405B5C5D5E607B7C7D7E002020", 1),
                (new ushort[] { 13, 88, 334, 349, 364 }, "日本語ｶﾅ\\〜‖−¢£¬\0  ", "93FA967B8CEAB6C5815F81608161817C8191819281CA002020", 2),
                (new ushort[] { 1, 84, 335, 350, 365 }, "中•∼¥ヾぁЁ①\0  ", "A4A4A145A1E3A244C6A1C6A5C7B3C7E9002020", 2),
                (new ushort[] { 152, 336, 351, 366 }, "\uf308\uf30aĀ\uffed中\0  ", "884588478856F9FEA4A4002020", 2),
                (new ushort[] { 153, 337, 352, 367 }, "\U0002010c\U000200d1Ā\uffed中\0  ", "884588478856F9FEA4A4002020", 2),
                (new ushort[] { 5, 8, 15, 31, 47, 48, 49, 94, 329, 344, 359 }, "é€‘Ÿ\0  ", "E980919F002020", 1),
                (new ushort[] { 24, 86 }, "中文丨\0  ", "D6D0CEC4D8AD002020", 2),
                (new ushort[] { 28, 87, 326, 341, 356 }, "中文\0  ", "D6D0CEC4002020", 2),
                (new ushort[] { 248, 249, 251, 328, 343, 358 }, "中文😀\0  ", "D6D0CEC49439FC36002020", 4),
                (new ushort[] { 216, 217, 218, 219, 220, 221, 222, 330, 345, 360 }, "ḿ\ue7c7龴\ue81e\ufe10\ue78d中😀\0  ", "A8BC8135F437FE5982359037A6D984318236D6D09439FC36002020", 4),
                (new ushort[] { 54, 55, 101, 102, 124, 327, 342, 357 }, "\ufeff中😀\0  ", "FEFF4E2DD83DDE00000000200020", 4),
                (new ushort[] { 56, 62, 333, 348, 363 }, "\ufeff中😀\0  ", "FFFE2D4E3DD800DE000020002000", 4),
                (new ushort[] { 33, 83, 192, 215 }, "中é  ", "E4B8ADC3A92020", 3),
                (new ushort[] { 45, 46, 224, 225, 234, 245, 246, 247, 255, 271, 273, 277, 294, 296, 300, 303, 323, 325, 340, 355 }, "中é😀  ", "E4B8ADC3A9F09F98802020", 4),
            }

            )
                foreach (var id in ids)
                    foreach (var mode in new[]
                    {
                        OceanBaseCompatibilityMode.MySql,
                        OceanBaseCompatibilityMode.Oracle
                    }

                    )
                        yield return new object[]
                        {
                            id,
                            text,
                            hex,
                            width,
                            mode
                        };
        }

        internal const string ClientCharsetStateSql = "SELECT @@character_set_client, @@character_set_connection, @@character_set_results, @@collation_connection";
        internal static byte[] UnsupportedPrepare(int code = 1295, string state = "HY000") => new byte[]
        {
            255,
            (byte)code,
            (byte)(code >> 8),
            35,
            (byte)state[0],
            (byte)state[1],
            (byte)state[2],
            (byte)state[3],
            (byte)state[4],
            115
        };
        internal static byte[] ClobEncodingLocator(string text, bool v2, byte[]? payload = null)
        {
            payload ??= Encoding.UTF8.GetBytes(text);
            if (!v2)
                return InlineLob(payload);
            var bytes = new byte[36 + payload.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, 0x18401);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 0x2102);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 0x8501);
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(28), (ulong)payload.Length);
            payload.CopyTo(bytes, 36);
            return bytes;
        }

        public static IEnumerable<object[]> CloseCallbackCases()
        {
            foreach (var oracle in new[]
            {
                false,
                true
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var transaction in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var otherBorrower in new[]
                        {
                            false,
                            true
                        }

                        )
                            foreach (var openAsync in new[]
                            {
                                false,
                                true
                            }

                            )
                                foreach (var wait in new[]
                                {
                                    0,
                                    1
                                }

                                )
                                    yield return new object[]
                                    {
                                        oracle,
                                        asynchronous,
                                        transaction,
                                        otherBorrower,
                                        openAsync,
                                        wait
                                    };
        }

        internal static LoopbackServer CallbackPoolServer(bool oracle, CancellationToken token, List<string> commands, Action? reset = null, Action? ping = null, Func<string, byte[]?>? response = null) => LoopbackServer.Start(client => CallbackPoolSession(client, oracle, token, commands, reset, ping, response));
        internal static async Task CallbackPoolSession(TcpClient client, bool oracle, CancellationToken token, List<string> commands, Action? reset = null, Action? ping = null, Func<string, byte[]?>? response = null)
        {
            using (client)
            {
                var channel = new PacketChannel(client.GetStream());
                await channel.WritePacketAsync(ProtocolFixture.Load("initial-handshake-oceanbase").Payload, token);
                await channel.ReadPacketAsync(token);
                await channel.WritePacketAsync(Ok(status: (byte)(oracle ? 6 : 2)), token);
                await ServerIdentity.ReplyAsync(channel, oracle, token: token);
                while (true)
                {
                    channel.BeginCommand();
                    byte[] packet;
                    try
                    {
                        packet = await ReadClientCommand(channel);
                    }
                    catch (IOException)
                    {
                        break;
                    }
                    catch (ProtocolException error)when (error.Message == "Connection closed while reading the packet.")
                    {
                        break;
                    }

                    if (packet[0] == 31)
                    {
                        reset?.Invoke();
                        await channel.WritePacketAsync(Ok(status: 2), token);
                        if (oracle)
                            await ServerIdentity.ReplyOracleAutocommitAsync(channel, token);
                    }
                    else if (packet[0] == 14)
                    {
                        ping?.Invoke();
                        await channel.WritePacketAsync(Ok(status: 2), token);
                    }
                    else
                    {
                        Assert.Equal(3, packet[0]);
                        var sql = Encoding.UTF8.GetString(packet, 1, packet.Length - 1);
                        commands.Add(sql);
                        await channel.WritePacketAsync(response?.Invoke(sql) ?? (sql == "set autocommit = 0" || sql == "ROLLBACK" ? Ok(status: 4) : Ok(1, 2)), token);
                    }
                }
            }
        }

        public static IEnumerable<object[]> CloseTransactionLogCases()
        {
            foreach (var oracle in new[] { false, true })
                foreach (var asynchronous in new[] { false, true })
                    foreach (var otherBorrower in new[] { false, true })
                        foreach (var openAsync in new[] { false, true })
                            foreach (var fault in new[] { 0, 1, 2 })
                                foreach (var wait in new[] { 0, 1 })
                                    yield return new object[] { oracle, asynchronous, otherBorrower, openAsync, fault, wait };
        }

        internal static string? [] MetadataValues(bool mysql, string type = "INT", string? declaration = "int(11)", string? flags = "", string? expression = null, string? defaultValue = null, string? length = null, string? semantics = null, string? precision = null, string? scale = null, string? identity = null) => new[]
        {
            mysql ? "Db目标" : null,
            mysql ? null : "Owner目标",
            "Table_'\"_%",
            "Col_'\"_%",
            "1",
            defaultValue,
            "YES",
            type,
            length,
            precision,
            scale,
            null,
            declaration,
            length,
            semantics,
            flags,
            expression,
            identity,
            "binary",
            ""
        };
        public static IEnumerable<object[]> ColumnMetadataStates()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
            {
                foreach (var kind in new[]
                {
                    "ordinary",
                    "identity",
                    "virtual",
                    "stored",
                    "missing-expression",
                    "unknown",
                    "future-flags",
                    "update",
                    "literal",
                    "expression",
                    "number",
                    "now",
                    "empty-literal"
                }

                )
                    yield return new object[]
                    {
                        asynchronous,
                        true,
                        kind
                    };
                foreach (var kind in new[]
                {
                    "ordinary",
                    "identity",
                    "virtual",
                    "stored",
                    "missing-expression",
                    "unknown",
                    "literal",
                    "expression",
                    "null-default",
                    "empty-literal"
                }

                )
                    yield return new object[]
                    {
                        asynchronous,
                        false,
                        kind
                    };
            }
        }

        internal static void InstallFaultStream(OceanBaseConnection connection, ProtocolFaultStream stream)
        {
            using var lease = connection.GetOpenSession().Acquire();
            lease.Channel.ReplaceUnderlyingStream(stream);
            lease.Complete();
        }

        internal static byte[] ResponseFrame(byte[] payload, byte sequence = 1)
        {
            var frame = new byte[payload.Length + 4];
            frame[0] = (byte)payload.Length;
            frame[1] = (byte)(payload.Length >> 8);
            frame[2] = (byte)(payload.Length >> 16);
            frame[3] = sequence;
            Array.Copy(payload, 0, frame, 4, payload.Length);
            return frame;
        }

        public static IEnumerable<object[]> ComplexLobInputCases()
        {
            foreach (var scalar in new[]
            {
                "BLOB",
                "CLOB"
            }

            )
                foreach (var shape in new[]
                {
                    "object",
                    "collection",
                    "array",
                    "nested"
                }

                )
                    foreach (var asynchronous in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var prepareExecute in new[]
                        {
                            false,
                            true
                        }

                        )
                            yield return new object[]
                            {
                                scalar,
                                shape,
                                asynchronous,
                                prepareExecute
                            };
        }

        internal const string ComplexNationalStorageSql = "SELECT VALUE FROM NLS_DATABASE_PARAMETERS WHERE PARAMETER = 'NLS_NCHAR_CHARACTERSET'";
        internal static async Task<byte[]> ComplexNationalCommand(PacketChannel channel, byte code, string national)
        {
            var request = await ReadNationalClientCommand(channel, national);
            Assert.Equal(code, request[0]);
            return request;
        }

        internal static async Task ComplexNationalDictionary(PacketChannel channel, string scalar, string? storage = "AL16UTF16", bool collection = false)
        {
            await ComplexScalarType(channel, scalar: scalar, collection: collection);
            channel.BeginCommand();
            await Query(channel, ComplexNationalStorageSql);
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(Column("VALUE", 253));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(storage == null ? new byte[] { 251 } : WithLength(Encoding.UTF8.GetBytes(storage)));
            await channel.WritePacketAsync(Eof());
        }

        public static IEnumerable<object[]> ComplexNationalCases()
        {
            foreach (var scalar in new[] { "NCHAR", "NVARCHAR2" })
                foreach (var national in new[] { "utf8mb4", "utf16" }.Concat(TestInfrastructure.ClientCharacterSetFixture.Samples.Select(s => s.Name)))
                    foreach (var asynchronous in new[] { false, true })
                        foreach (var sequential in new[] { false, true }) yield return new object[] { scalar, national, asynchronous, sequential };
        }

        public static IEnumerable<object[]> ComplexOutputCases()
        {
            foreach (var async in new[]
            {
                false,
                true
            }

            )
                foreach (var collection in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var result in new[]
                    {
                        "value",
                        "null",
                        "zero",
                        "tail-error",
                        "wrong-scalar",
                        "wrong-schema",
                        "wrong-name"
                    }

                    )
                        yield return new object[]
                        {
                            async,
                            collection,
                            result
                        };
        }

        internal static byte[] ComplexColumn(string schema = "Owner", string name = "Thing", long version = 0, byte element = 203)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(Column("complex", 160));
            PreparedParameters.WriteBytes(writer, Encoding.UTF8.GetBytes(schema));
            PreparedParameters.WriteBytes(writer, Encoding.UTF8.GetBytes(name));
            if (version < 251)
                writer.Write((byte)version);
            else
            {
                writer.Write((byte)254);
                writer.Write((ulong)version);
            }

            if (name.Length == 0)
                writer.Write(element);
            return stream.ToArray();
        }

        internal static OceanBaseComplexType ComplexResultType(bool collection, params OceanBaseComplexMember[] members) => new OceanBaseComplexType(null!, "Owner", "Thing", collection, members);
        internal static OceanBaseComplexMember ComplexResultScalar(string name, byte type) => new OceanBaseComplexMember(name, null, "RAW", null, new ComplexType(type));
        internal static byte[] SourceComplexColumn(string table = "SourceTable", string column = "Value", string database = "TableOwner", string typeName = "Thing")
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            foreach (var name in new[]
            {
                "def",
                database,
                "alias",
                table,
                "value_alias",
                column
            }

            )
                PreparedParameters.WriteBytes(writer, Encoding.UTF8.GetBytes(name));
            var basic = Column("complex", 160);
            writer.Write(basic, basic.Length - 13, 13);
            PreparedParameters.WriteBytes(writer, Array.Empty<byte>());
            PreparedParameters.WriteBytes(writer, Encoding.UTF8.GetBytes(typeName));
            writer.Write((byte)251);
            if (typeName.Length == 0)
                writer.Write((byte)0);
            return stream.ToArray();
        }

        internal static async Task SourceComplexPrepare(PacketChannel channel, params byte[][] columns)
        {
            await StatementCommand(channel, 22);
            await channel.WritePacketAsync(new byte[] { 0, 181, 0, 0, 0, (byte)columns.Length, 0, 0, 0, 0, 0, 0 });
            foreach (var column in columns)
                await channel.WritePacketAsync(column);
            await channel.WritePacketAsync(Eof());
        }

        internal static async Task SourceTypeLookup(PacketChannel channel, string table = "SourceTable", string column = "Value", bool rejectedRow = false, params string? [][] rows)
        {
            var request = await StatementCommand(channel, 22);
            var sql = Encoding.UTF8.GetString(request, 1, request.Length - 1);
            Assert.Contains("ALL_TAB_COLUMNS", sql);
            Assert.Contains("OWNER = ?", sql);
            Assert.Contains("TABLE_NAME = ?", sql);
            Assert.Contains("COLUMN_NAME = ?", sql);
            Assert.DoesNotContain("TableOwner", sql);
            Assert.DoesNotContain(table, sql);
            await Prepared(channel, 182, 3);
            Assert.Equal(PreparedParameters.Execute(182, PreparedParameters.Encode(new[] { new OceanBaseParameter { Value = "TableOwner" }, new OceanBaseParameter { Value = table }, new OceanBaseParameter { Value = column } }, OceanBaseCompatibilityMode.Oracle)), await StatementCommand(channel, 23));
            await ComplexDictionaryRows(channel, new[] { "DATA_TYPE_OWNER", "DATA_TYPE" }, rows, terminate: !rejectedRow);
        }

        internal static readonly string[] ComplexHeaderNames =
        {
            "TYPE_SCHEMA",
            "TYPE_NAME",
            "TYPE_KIND",
            "MEMBER_COUNT"
        };
        internal static readonly string[] ComplexMemberNames =
        {
            "MEMBER_NAME",
            "MEMBER_POSITION",
            "MEMBER_SCHEMA",
            "MEMBER_TYPE",
            "MEMBER_KIND"
        };
        internal static async Task ComplexDictionaryReply(PacketChannel channel, byte id, string schema, string name, bool header, params string? [][] rows)
        {
            var request = await StatementCommand(channel, 22);
            var sql = Encoding.UTF8.GetString(request, 1, request.Length - 1);
            Assert.Contains(header ? "ALL_TYPES" : "ALL_TYPE_ATTRS", sql);
            Assert.DoesNotContain(schema, sql);
            Assert.DoesNotContain(name, sql);
            Assert.Contains("OWNER = ?", sql);
            Assert.Contains("TYPE_NAME = ?", sql);
            await Prepared(channel, id, 2);
            var execute = await StatementCommand(channel, 23);
            Assert.Equal(PreparedParameters.Execute(id, PreparedParameters.Encode(new[] { new OceanBaseParameter { Value = schema }, new OceanBaseParameter { Value = name } }, OceanBaseCompatibilityMode.Oracle)), execute);
            await ComplexDictionaryRows(channel, header ? ComplexHeaderNames : ComplexMemberNames, rows);
        }

        internal static Task ComplexDictionaryRows(PacketChannel channel, string[] names, params string? [][] rows) => ComplexDictionaryRows(channel, names, rows, terminate: true);
        internal static async Task ComplexDictionaryRows(PacketChannel channel, string[] names, string? [][] rows, bool terminate)
        {
            await channel.WritePacketAsync(new[] { (byte)names.Length });
            foreach (var name in names)
                await channel.WritePacketAsync(Column(name, 253));
            await channel.WritePacketAsync(Eof());
            foreach (var values in rows)
            {
                using var stream = new MemoryStream();
                stream.WriteByte(0);
                var bitmap = new byte[(names.Length + 9) / 8];
                for (var i = 0; i < values.Length; i++)
                    if (values[i] == null)
                        bitmap[(i + 2) / 8] |= (byte)(1 << ((i + 2) % 8));
                stream.Write(bitmap);
                foreach (var value in values)
                    if (value != null)
                    {
                        var bytes = Encoding.UTF8.GetBytes(value);
                        Assert.True(bytes.Length < 251);
                        stream.WriteByte((byte)bytes.Length);
                        stream.Write(bytes);
                    }

                await channel.WritePacketAsync(stream.ToArray());
            }

            if (terminate)
                await channel.WritePacketAsync(Eof());
        }

        internal static async Task ComplexScalarType(PacketChannel channel, string schema = "Owner", string name = "Thing", string scalar = "RAW", bool collection = true)
        {
            await ComplexDictionaryReply(channel, 81, schema, name, true, new[] { schema, name, collection ? "COLLECTION" : "OBJECT", collection ? null : "1" });
            await StatementCommand(channel, 25);
            var request = await StatementCommand(channel, 22);
            Assert.Contains(collection ? "ALL_COLL_TYPES" : "ALL_TYPE_ATTRS", Encoding.UTF8.GetString(request));
            await Prepared(channel, 82, 2);
            await StatementCommand(channel, 23);
            await ComplexDictionaryRows(channel, ComplexMemberNames, new[] { collection ? null : "A", "1", null, scalar, scalar });
            await StatementCommand(channel, 25);
        }

        internal static readonly string[] TableDirectoryNames =
        {
            "TABLE_CATALOG",
            "TABLE_SCHEMA",
            "TABLE_NAME",
            "TABLE_TYPE"
        };
        internal static readonly string[] ColumnDirectoryNames =
        {
            "TABLE_CATALOG",
            "TABLE_SCHEMA",
            "TABLE_NAME",
            "COLUMN_NAME",
            "ORDINAL_POSITION",
            "COLUMN_DEFAULT",
            "IS_NULLABLE",
            "DATA_TYPE",
            "CHARACTER_MAXIMUM_LENGTH",
            "NUMERIC_PRECISION",
            "NUMERIC_SCALE",
            "DATETIME_PRECISION",
            "TYPE_DECLARATION",
            "IS_IDENTITY",
            "IS_COMPUTED",
            "COMPUTED_EXPRESSION",
            "IS_STORED",
            "HAS_DEFAULT",
            "DEFAULT_VALUE_SQL",
            "HAS_ON_UPDATE",
            "ON_UPDATE_SQL",
            "COLLATION_NAME",
            "COLUMN_COMMENT"
        };
        internal static readonly string[] ColumnSourceNames = ColumnDirectoryNames.Take(12).Concat(new[] { "RAW_TYPE_DECLARATION", "RAW_DATA_LENGTH", "RAW_CHAR_USED", "RAW_GENERATION_FLAGS", "RAW_GENERATION_EXPRESSION", "RAW_IDENTITY", "COLLATION_NAME", "COLUMN_COMMENT" }).ToArray();
        internal static byte[][] DirectoryPackets(bool columns, bool mysql, bool binary = false, string ordinal = "1", bool nativeNumbers = false, string? []? sourceValues = null)
        {
            var names = columns ? ColumnSourceNames : TableDirectoryNames;
            string? [] values = columns ? new[]
            {
                mysql ? "Db目标" : null,
                mysql ? null : "Owner目标",
                "Mixed_Table",
                "Mixed_Column",
                ordinal,
                "'Mixed'",
                "YES",
                "VARCHAR",
                "4294967295",
                null,
                "-2",
                null
            }

            : new[]
            {
                mysql ? "Db目标" : null,
                mysql ? null : "Owner目标",
                "Mixed_Table",
                "TABLE"
            };
            if (columns)
                values = sourceValues ?? values.Concat(new string? [8]).ToArray();
            using var row = new MemoryStream();
            if (binary)
            {
                row.WriteByte(0);
                var nulls = new byte[(names.Length + 9) / 8];
                for (var i = 0; i < names.Length; i++)
                    if (values[i] == null)
                        nulls[(i + 2) / 8] |= (byte)(1 << ((i + 2) % 8));
                row.Write(nulls);
            }

            foreach (var value in values)
            {
                if (value == null)
                {
                    if (!binary)
                        row.WriteByte(251);
                    continue;
                }

                var bytes = Encoding.UTF8.GetBytes(value);
                row.WriteByte((byte)bytes.Length);
                row.Write(bytes);
            }

            return new[]
            {
                new[]
                {
                    (byte)names.Length
                }
            }.Concat(names.Select((x, i) => Column(x, nativeNumbers && (i == 4 || i == 8 || i == 10 || i == 13) ? (byte)246 : (byte)253))).Concat(new[] { Eof(), row.ToArray(), Eof() }).ToArray();
        }

        internal static async Task PrepareCursorColumns(PacketChannel channel, bool deprecated, params byte[] types)
        {
            await StatementCommand(channel, 22, deprecated);
            await channel.WritePacketAsync(new byte[] { 0, 42, 0, 0, 0, (byte)types.Length, 0, 0, 0, 0, 0, 0 });
            for (var i = 0; i < types.Length; i++)
                await channel.WritePacketAsync(Column("c" + i, types[i]));
            if (!deprecated)
                await channel.WritePacketAsync(Eof());
        }

        internal static async Task CursorColumnResult(PacketChannel channel, bool deprecated, byte[][] rows, params byte[] types)
        {
            await channel.WritePacketAsync(new byte[] { (byte)types.Length });
            for (var i = 0; i < types.Length; i++)
                await channel.WritePacketAsync(Column("c" + i, types[i]));
            if (!deprecated)
                await channel.WritePacketAsync(Eof());
            foreach (var row in rows)
                await channel.WritePacketAsync(row);
            await channel.WritePacketAsync(CursorTerminator(2, deprecated));
        }

        internal static async Task ReadCursorColumnAndRelease(bool asynchronous, bool sequential, bool deprecated, bool keyInfo, int commandFetchSize = 0, bool automaticPreparation = false)
        {
            var server = Server(async channel =>
            {
                await PrepareCursorColumns(channel, deprecated, 163);
                var execution = await StatementCommand(channel, 23, deprecated);
                Assert.Equal(0, execution[5]);
                await CursorColumnResult(channel, deprecated, new[] { new byte[] { 0, 0, 91, 0, 0, 0 } }, 163);
                Assert.Equal(new byte[] { 28, 91, 0, 0, 0, 2, 0, 0, 0 }, await StatementCommand(channel, 28, deprecated));
                await CursorMetadata(channel, 2, deprecated, omitTerminator: deprecated);
                await channel.WritePacketAsync(CursorRow(7));
                await channel.WritePacketAsync(CursorTerminator(130, deprecated));
                Assert.Equal(new byte[] { 25, 91, 0, 0, 0 }, await StatementCommand(channel, 25, deprecated));
                Assert.Equal(new byte[] { 25, 42, 0, 0, 0 }, await StatementCommand(channel, 25, deprecated));
                channel.BeginCommand();
                await Query(channel, "after", deprecated);
                await channel.WritePacketAsync(Ok(1));
            }, deprecated, serverVersion: "4.3.5.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port));
            try
            {
                await connection.OpenAsync();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT CURSOR(SELECT 7 FROM DUAL) FROM DUAL";
                ((OceanBaseCommand)command).FetchSize = commandFetchSize;
                if (!automaticPreparation)
                {
                    if (asynchronous)
                        await command.PrepareAsync();
                    else
                        command.Prepare();
                }

                var behavior = (sequential ? CommandBehavior.SequentialAccess : CommandBehavior.Default) | (keyInfo ? CommandBehavior.KeyInfo : CommandBehavior.Default);
                using var parent = asynchronous ? await command.ExecuteReaderAsync(behavior) : command.ExecuteReader(behavior);
                Assert.Equal(typeof(OceanBaseRefCursor), parent.GetFieldType(0));
                Assert.Equal("REF CURSOR", parent.GetDataTypeName(0));
                Assert.True(asynchronous ? await parent.ReadAsync() : parent.Read());
                using var cursor = asynchronous ? await parent.GetFieldValueAsync<OceanBaseRefCursor>(0) : parent.GetFieldValue<OceanBaseRefCursor>(0);
                Assert.Same(cursor, parent.GetValue(0));
                Assert.Same(cursor, parent.GetProviderSpecificValue(0));
                Assert.Throws<InvalidOperationException>(() => cursor.GetDataReader());
                Assert.False(asynchronous ? await parent.ReadAsync() : parent.Read());
                command.Dispose();
                parent.Close();
                using var child = asynchronous ? await cursor.GetDataReaderAsync(2) : cursor.GetDataReader(2);
                Assert.True(asynchronous ? await child.ReadAsync() : child.Read());
                Assert.Equal(7L, child.GetInt64(0));
                Assert.False(asynchronous ? await child.ReadAsync() : child.Read());
                Assert.Throws<InvalidOperationException>(() => cursor.GetDataReader());
                cursor.Dispose();
                using var after = connection.CreateCommand();
                after.CommandText = "after";
                Assert.Equal(1, asynchronous ? await after.ExecuteNonQueryAsync() : after.ExecuteNonQuery());
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal static void EnableCursorOffset(DbCommand command)
        {
            var property = command.GetType().GetProperty("UseCursorOffset");
            Assert.NotNull(property);
            Assert.Equal(false, property.GetValue(command));
            property.SetValue(command, true);
        }

        internal static void SetFetchSize(DbCommand command, int rows)
        {
            ((OceanBaseCommand)command).FetchSize = rows;
        }

        internal static byte[] CursorTerminator(byte flags, bool deprecated) => deprecated ? new byte[]
        {
            254,
            0,
            0,
            flags,
            0,
            0,
            0
        }

        : Eof(flags);
        internal static async Task CursorMetadata(PacketChannel channel, byte flags, bool deprecated = false, bool omitTerminator = false)
        {
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(Column("n", 8));
            if (!omitTerminator)
                await channel.WritePacketAsync(CursorTerminator(flags, deprecated));
        }

        internal static byte[] CursorRow(long value)
        {
            var row = new byte[10];
            BitConverter.GetBytes(value).CopyTo(row, 2);
            return row;
        }

        internal static byte[] CursorFaultInput(byte[][] rows, bool mysql = false, byte initialStatus = 70, byte[]? column = null)
        {
            using var input = new MemoryStream();
            var prepare = new byte[]
            {
                0,
                80,
                0,
                0,
                0,
                1,
                0,
                0,
                0,
                0,
                0,
                0
            };
            AppendFrames(input, new[] { prepare, Column("n", 8), Eof() });
            AppendFrames(input, new[] { new byte[] { 1 }, Column("n", 8), Eof(initialStatus) });
            var fetch = new List<byte[]>();
            if (!mysql)
            {
                fetch.Add(new byte[] { 1 });
                fetch.Add(column ?? Column("n", 8));
                fetch.Add(Eof());
            }

            fetch.AddRange(rows);
            AppendFrames(input, fetch.ToArray());
            return input.ToArray();
        }

        internal static void AppendFrames(Stream stream, byte[][] packets)
        {
            for (var i = 0; i < packets.Length; i++)
                stream.Write(ResponseFrame(packets[i], (byte)(i + 1)));
        }

        internal static DataRow DataTypeRow(DataTable table, string name, Type type) => Assert.Single(table.Rows.Cast<DataRow>(), row => (string)row["TypeName"] == name && (string)row["DataType"] == type.FullName);
        public static IEnumerable<object[]> DataTypeCodecSamples()
        {
            yield return new object[]
            {
                true,
                "TINYINT",
                (byte)1,
                4U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)45,
                typeof(sbyte)
            };
            yield return new object[]
            {
                true,
                "TINYINT UNSIGNED",
                (byte)1,
                3U,
                (byte)0,
                (byte)0,
                (ushort)32,
                (ushort)45,
                typeof(byte)
            };
            yield return new object[]
            {
                true,
                "INT",
                (byte)3,
                11U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)45,
                typeof(int)
            };
            yield return new object[]
            {
                true,
                "BIGINT UNSIGNED",
                (byte)8,
                20U,
                (byte)0,
                (byte)0,
                (ushort)32,
                (ushort)45,
                typeof(ulong)
            };
            yield return new object[]
            {
                true,
                "BIT",
                (byte)16,
                64U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)63,
                typeof(ulong)
            };
            yield return new object[]
            {
                true,
                "YEAR",
                (byte)13,
                4U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)45,
                typeof(ushort)
            };
            yield return new object[]
            {
                true,
                "JSON",
                (byte)245,
                1024U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)63,
                typeof(string)
            };
            yield return new object[]
            {
                true,
                "GEOMETRY",
                (byte)255,
                120U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)45,
                typeof(byte[])
            };
            yield return new object[]
            {
                true,
                "ENUM",
                (byte)247,
                120U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)45,
                typeof(string)
            };
            yield return new object[]
            {
                true,
                "SET",
                (byte)248,
                120U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)45,
                typeof(string)
            };
            yield return new object[]
            {
                true,
                "DECIMAL",
                (byte)246,
                30U,
                (byte)28,
                (byte)4,
                (ushort)0,
                (ushort)45,
                typeof(decimal)
            };
            yield return new object[]
            {
                true,
                "DECIMAL",
                (byte)246,
                67U,
                (byte)65,
                (byte)30,
                (ushort)0,
                (ushort)45,
                typeof(OceanBaseDecimal)
            };
            yield return new object[]
            {
                true,
                "DATE",
                (byte)10,
                10U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)45,
                typeof(DateTime)
            };
            yield return new object[]
            {
                true,
                "BLOB",
                (byte)252,
                1024U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)63,
                typeof(byte[])
            };
            yield return new object[]
            {
                false,
                "NUMBER",
                (byte)246,
                40U,
                (byte)28,
                (byte)4,
                (ushort)0,
                (ushort)45,
                typeof(decimal)
            };
            yield return new object[]
            {
                false,
                "NUMBER",
                (byte)246,
                40U,
                (byte)38,
                unchecked((byte)-2),
                (ushort)0,
                (ushort)45,
                typeof(OceanBaseDecimal)
            };
            yield return new object[]
            {
                false,
                "TIMESTAMP",
                (byte)202,
                32U,
                (byte)0,
                (byte)7,
                (ushort)0,
                (ushort)45,
                typeof(DateTime)
            };
            yield return new object[]
            {
                false,
                "TIMESTAMP",
                (byte)202,
                32U,
                (byte)0,
                (byte)9,
                (ushort)0,
                (ushort)45,
                typeof(OceanBaseTimestamp)
            };
            yield return new object[]
            {
                false,
                "DATE",
                (byte)12,
                19U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)45,
                typeof(DateTime)
            };
            yield return new object[]
            {
                false,
                "NVARCHAR2",
                (byte)207,
                100U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)45,
                typeof(string)
            };
            yield return new object[]
            {
                false,
                "RAW",
                (byte)203,
                100U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)63,
                typeof(byte[])
            };
            yield return new object[]
            {
                false,
                "ROWID",
                (byte)209,
                120U,
                (byte)0,
                (byte)0,
                (ushort)0,
                (ushort)45,
                typeof(string)
            };
        }

        internal static DataTable DerivationRoutines(bool mysql, string kind = "PROCEDURE")
        {
            var table = DeriveParametersMetadataTests.Arguments();
            while (table.Columns.Count > 7)
                table.Columns.RemoveAt(table.Columns.Count - 1);
            var row = table.NewRow();
            row[mysql ? "ROUTINE_CATALOG" : "ROUTINE_SCHEMA"] = mysql ? "db" : "OWNER";
            row["ROUTINE_NAME"] = mysql ? "proc" : "PROC";
            row["ROUTINE_TYPE"] = kind;
            if (!mysql)
                row["SUBPROGRAM_ID"] = 1;
            table.Rows.Add(row);
            return table;
        }

        internal static DataTable DerivationArguments(bool mysql)
        {
            var table = DeriveParametersMetadataTests.Arguments();
            var row = table.NewRow();
            row[mysql ? "ROUTINE_CATALOG" : "ROUTINE_SCHEMA"] = mysql ? "db" : "OWNER";
            row["ROUTINE_NAME"] = mysql ? "proc" : "PROC";
            if (mysql)
                row["ROUTINE_TYPE"] = "PROCEDURE";
            else
                row["SUBPROGRAM_ID"] = 1;
            row["PARAMETER_NAME"] = "amount";
            row["ORDINAL_POSITION"] = 1;
            row["PARAMETER_MODE"] = "INOUT";
            row["DATA_TYPE"] = mysql ? "decimal" : "NUMBER";
            row["NUMERIC_PRECISION"] = 3;
            row["NUMERIC_SCALE"] = mysql ? 1 : -2;
            if (mysql)
                row["TYPE_DECLARATION"] = "decimal(3,1)";
            table.Rows.Add(row);
            return table;
        }

        internal static async Task ServeDerivationTable(PacketChannel channel, byte id, DataTable table, bool mysql, bool arguments, object[] values, Func<Task<bool>>? beforeReply = null, string? package = null, bool characterLengths = false)
        {
            byte[] prepare;
            do
            {
                channel.BeginCommand();
                prepare = await ReadClientCommand(channel);
            }
            while (prepare[0] == 25);
            Assert.Equal(22, prepare[0]);
            var sql = Encoding.UTF8.GetString(prepare, 1, prepare.Length - 1);
            Assert.Contains(mysql ? arguments ? "INFORMATION_SCHEMA.PARAMETERS" : "INFORMATION_SCHEMA.ROUTINES" : arguments ? "ALL_ARGUMENTS" : "ALL_PROCEDURES", sql);
            Assert.DoesNotContain("LIKE", sql);
            if (arguments)
            {
                Assert.Contains(mysql ? "DTD_IDENTIFIER AS TYPE_DECLARATION" : characterLengths ? "CHAR_LENGTH AS CHARACTER_LENGTH" : "NULL AS CHARACTER_LENGTH", sql);
                if (!mysql)
                {
                    Assert.DoesNotContain("DATA_TYPE IS NOT NULL", sql);
                    Assert.Contains(package == null ? "PACKAGE_NAME IS NULL" : "PACKAGE_NAME = ?", sql);
                    Assert.Contains("SUBPROGRAM_ID = ?", sql);
                    Assert.Contains("WHEN IN_OUT IN ('IN/OUT', 'INOUT') THEN 'INOUT'", sql);
                    Assert.Contains("DATA_TYPE IN ('NUMBER', 'FLOAT', 'NUMBER_FLOAT') THEN DATA_PRECISION", sql);
                    Assert.Contains("DATA_TYPE IN ('NUMBER', 'FLOAT', 'NUMBER_FLOAT') THEN DATA_SCALE", sql);
                }
            }

            await Prepared(channel, id, (ushort)values.Length);
            var bound = values.Select(v => new OceanBaseParameter { Value = v }).ToArray();
            Assert.Equal(PreparedParameters.Execute(id, PreparedParameters.Encode(bound, mysql ? OceanBaseCompatibilityMode.MySql : OceanBaseCompatibilityMode.Oracle)), await StatementCommand(channel, 23));
            if (beforeReply != null && !await beforeReply())
                return;
            await SendDerivationRows(channel, table);
        }

        internal static async Task SendDerivationRows(PacketChannel channel, DataTable table)
        {
            await channel.WritePacketAsync(new[] { (byte)table.Columns.Count });
            foreach (DataColumn column in table.Columns)
                await channel.WritePacketAsync(Column(column.ColumnName, 253));
            await channel.WritePacketAsync(Eof());
            foreach (DataRow row in table.Rows)
            {
                using var packet = new MemoryStream();
                packet.WriteByte(0);
                var nulls = new byte[(table.Columns.Count + 9) / 8];
                for (var i = 0; i < table.Columns.Count; i++)
                    if (row.IsNull(i))
                        nulls[(i + 2) / 8] |= (byte)(1 << ((i + 2) % 8));
                packet.Write(nulls);
                foreach (var value in row.ItemArray)
                {
                    if (value == DBNull.Value)
                        continue;
                    var content = Encoding.UTF8.GetBytes(Convert.ToString(value, CultureInfo.InvariantCulture)!);
                    Assert.True(content.Length < 251);
                    packet.WriteByte((byte)content.Length);
                    packet.Write(content);
                }

                await channel.WritePacketAsync(packet.ToArray());
            }

            await channel.WritePacketAsync(Eof());
        }

        public static IEnumerable<object[]> ReturnNameDerivationCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var mysql in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var shape in new[]
                    {
                        "ordinary",
                        "exact",
                        "chain",
                        "gap",
                        "maximum"
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            mysql,
                            shape
                        };
        }

        public static IEnumerable<object[]> ExtendedStringResultCases()
        {
            foreach (byte type in new byte[]
            {
                247,
                248,
                255
            }

            )
                foreach (var raw in type == 255 ? new[]
                {
                    true
                }

                : new[]
                {
                    false,
                    true
                }

                )
                    foreach (var oracle in type == 255 ? new[]
                    {
                        false
                    }

                    : new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var asynchronous in new[]
                        {
                            false,
                            true
                        }

                        )
                            foreach (var binary in new[]
                            {
                                false,
                                true
                            }

                            )
                                foreach (var sequential in new[]
                                {
                                    false,
                                    true
                                }

                                )
                                    yield return new object[]
                                    {
                                        type,
                                        raw,
                                        oracle,
                                        asynchronous,
                                        binary,
                                        sequential
                                    };
        }

        public static IEnumerable<object[]> FatalServerErrorRows()
        {
            foreach (var oracle in new[]
            {
                false,
                true
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var pooled in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var code in new[]
                        {
                            2013,
                            1927,
                            9001
                        }

                        )
                            yield return new object[]
                            {
                                oracle,
                                asynchronous,
                                pooled,
                                code
                            };
        }

        internal static async Task<PacketChannel> FatalErrorHandshake(TcpClient client, bool oracle, CancellationToken token)
        {
            var channel = new PacketChannel(client.GetStream());
            await channel.WritePacketAsync(ProtocolFixture.Load("initial-handshake-oceanbase").Payload, token);
            await channel.ReadPacketAsync(token);
            await channel.WritePacketAsync(oracle ? TimeZoneOk("+00:00") : Ok(status: 2), token);
            await ServerIdentity.ReplyAsync(channel, oracle, token: token);
            return channel;
        }

        internal static byte[] ServerFailure(int code, string state)
        {
            var suffix = Encoding.ASCII.GetBytes("#" + state + " private server details");
            var packet = new byte[3 + suffix.Length];
            packet[0] = 255;
            packet[1] = (byte)code;
            packet[2] = (byte)(code >> 8);
            suffix.CopyTo(packet, 3);
            return packet;
        }

        internal static ResultColumn IntervalColumn(bool daySecond, byte? scale = null, OceanBaseCompatibilityMode mode = OceanBaseCompatibilityMode.Oracle) => ResultColumn.Parse(SchemaColumn("i", daySecond ? (byte)205 : (byte)204, 32, scale: scale ?? (daySecond ? (byte)99 : (byte)9)), mode);
        internal static ResultColumn JsonColumn(ushort charset = 63, OceanBaseCompatibilityMode mode = OceanBaseCompatibilityMode.MySql, byte scale = 0) => ResultColumn.Parse(SchemaColumn("json", 245, uint.MaxValue, scale: scale, charset: charset), mode);
        internal static async Task KeyPrepare(PacketChannel channel, byte id, params byte[][] columns)
        {
            await channel.WritePacketAsync(new byte[] { 0, id, 0, 0, 0, (byte)columns.Length, 0, 0, 0, 0, 0, 0 });
            foreach (var column in columns)
                await channel.WritePacketAsync(column);
            if (columns.Length != 0)
                await channel.WritePacketAsync(Eof());
        }

        internal static async Task KeyDirectory(PacketChannel channel, bool mysql, params string? [][] rows)
        {
            var request = await StatementCommand(channel, 22);
            var sql = Encoding.UTF8.GetString(request, 1, request.Length - 1);
            Assert.Contains(mysql ? "INFORMATION_SCHEMA.STATISTICS" : "ALL_INDEXES", sql);
            if (!mysql)
            {
                Assert.Contains("CAST(LENGTH(S.OWNER) AS VARCHAR2(20))", sql);
                Assert.Contains("ALL_CONS_COLUMNS", sql);
                Assert.Contains("C.DEFERRABLE = 'NOT DEFERRABLE'", sql);
                Assert.Contains("ORDER BY K.KEY_ID, K.KEY_POSITION", sql);
            }

            Assert.DoesNotContain("租户库", sql);
            await Prepared(channel, 92, 2);
            var parameters = new[]
            {
                new OceanBaseParameter
                {
                    Value = "租户库"
                },
                new OceanBaseParameter
                {
                    Value = "ledger"
                }
            };
            Assert.Equal(PreparedParameters.Execute(92, PreparedParameters.Encode(parameters, mysql ? OceanBaseCompatibilityMode.MySql : OceanBaseCompatibilityMode.Oracle)), await StatementCommand(channel, 23));
            await channel.WritePacketAsync(new byte[] { 8 });
            for (var i = 0; i < 8; i++)
                await channel.WritePacketAsync(Column("k" + i, 253));
            await channel.WritePacketAsync(Eof());
            foreach (var values in rows)
            {
                using var row = new System.IO.MemoryStream();
                row.WriteByte(0);
                var nulls = new byte[2];
                for (var i = 0; i < values.Length; i++)
                    if (values[i] == null)
                        nulls[(i + 2) / 8] |= (byte)(1 << ((i + 2) % 8));
                row.Write(nulls);
                foreach (var value in values)
                    if (value != null)
                        row.Write(WithLength(Encoding.UTF8.GetBytes(value)));
                await channel.WritePacketAsync(row.ToArray());
            }

            await channel.WritePacketAsync(Eof());
            Assert.Equal(new byte[] { 25, 92, 0, 0, 0 }, await StatementCommand(channel, 25));
        }

        public static IEnumerable<object[]> UnknownKeyQueries()
        {
            foreach (var mysql in new[]
            {
                false,
                true
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var sql in new[]
                    {
                        "select distinct amount from ledger",
                        "select amount from ledger join other on ledger.id=other.id",
                        "select count(*) from ledger",
                        "select amount from ledger group by amount",
                        "select amount from ledger union select amount from other",
                        "select amount from (select * from ledger) l"
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            mysql,
                            sql
                        };
        }

        public static IEnumerable<object[]> LegacySingleByteTables()
        {
            foreach (var(ids, digest, assigned)in new[]
            {
                (new ushort[] { 4, 80 }, "F48789B60431A991F763F31AC1170743734EDE825E3D301614CB602EABB22E8A", 256),
                (new ushort[] { 6, 72 }, "AB7672987DB7C4E8220F575053B7629D10608B1786E9C0187B230A6AC4FD0568", 255),
                (new ushort[] { 39, 53 }, "592E5C565694EDF0A55FFDC465FD153DB86987E7BB41EF363B7142B23CEB5F8A", 256),
                (new ushort[] { 10, 82 }, "EBE5CA0EC8F633654091E3757E7EE38C1E8678DDC5A08FD62544D7237D5E5017", 127),
            }

            )
                foreach (var id in ids)
                    yield return new object[]
                    {
                        id,
                        digest,
                        assigned
                    };
        }

        public static IEnumerable<object[]> LimitedCursorPageCases()
        {
            foreach (var behavior in new[]
            {
                CommandBehavior.SingleRow,
                CommandBehavior.SingleResult,
                CommandBehavior.SingleRow | CommandBehavior.SingleResult
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var deprecated in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var sequential in new[]
                        {
                            false,
                            true
                        }

                        )
                            yield return new object[]
                            {
                                behavior,
                                asynchronous,
                                deprecated,
                                sequential
                            };
        }

        public static IEnumerable<object[]> LimitedCursorEmptyCases()
        {
            foreach (var behavior in new[]
            {
                CommandBehavior.SingleRow,
                CommandBehavior.SingleResult,
                CommandBehavior.SingleRow | CommandBehavior.SingleResult
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var deprecated in new[]
                    {
                        false,
                        true
                    }

                    )
                        yield return new object[]
                        {
                            behavior,
                            asynchronous,
                            deprecated
                        };
        }

        public static IEnumerable<object[]> LimitedCursorFaultCases()
        {
            foreach (var behavior in new[]
            {
                CommandBehavior.SingleRow,
                CommandBehavior.SingleResult,
                CommandBehavior.SingleRow | CommandBehavior.SingleResult
            }

            )
                foreach (var kind in new[]
                {
                    "error",
                    "no-progress",
                    "extra-row",
                    "changed-metadata"
                }

                )
                    yield return new object[]
                    {
                        behavior,
                        kind
                    };
        }

        public static IEnumerable<object[]> LimitedCursorInterruptCases()
        {
            foreach (var behavior in new[]
            {
                CommandBehavior.SingleRow,
                CommandBehavior.SingleResult,
                CommandBehavior.SingleRow | CommandBehavior.SingleResult
            }

            )
                foreach (var condition in new[]
                {
                    false,
                    true
                }

                )
                    yield return new object[]
                    {
                        behavior,
                        condition
                    };
        }

        internal static async Task LimitedResultPrefix(PacketChannel channel, int shape = 0)
        {
            if (shape == 2)
                await channel.WritePacketAsync(Ok(2, 14));
            else
            {
                if (shape == 0)
                {
                    await BatchTextResult(channel, "alpha", terminate: false);
                    await channel.WritePacketAsync(new byte[] { 5, 98, 114, 97, 118, 111 });
                }
                else
                {
                    await channel.WritePacketAsync(new byte[] { 1 });
                    await channel.WritePacketAsync(Column("value", 253));
                    await channel.WritePacketAsync(Eof());
                }

                await channel.WritePacketAsync(Eof(14));
                await channel.WritePacketAsync(Ok(2, 14));
            }

            await BatchTextResult(channel, "hidden");
        }

        public static IEnumerable<object[]> CommandSingleRowCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var mysql in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var shape in new[]
                    {
                        0,
                        1,
                        2
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            mysql,
                            shape
                        };
        }

        public static IEnumerable<object[]> BatchLimitedResultCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var mysql in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var behavior in new[]
                    {
                        CommandBehavior.SingleRow,
                        CommandBehavior.SingleResult,
                        CommandBehavior.SingleRow | CommandBehavior.SingleResult
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            mysql,
                            behavior
                        };
        }

        internal static async Task LobMutationReply(PacketChannel channel, byte type, byte[]? locator, bool error = false, int parameters = 4, bool rejectOutput = false)
        {
            await channel.WritePacketAsync(OracleExecuteHeader((ushort)parameters, 1, 4));
            for (var i = 0; i < parameters; i++)
                await channel.WritePacketAsync(Column("p" + i, 253));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(Column("lob", type));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(locator == null ? new byte[] { 0, 4 } : new byte[] { 0, 0 }.Concat(WithLength(locator)).ToArray());
            if (rejectOutput)
            {
                Assert.Equal(0, await channelStreamRead(channel));
                return;
            }

            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(error ? Error() : Ok());
        }

        public static IEnumerable<object[]> LobOutputCases()
        {
            foreach (var direction in new[]
            {
                ParameterDirection.Output,
                ParameterDirection.InputOutput,
                ParameterDirection.ReturnValue
            }

            )
                foreach (var character in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var kind in new[]
                    {
                        "value",
                        "null",
                        "error"
                    }

                    )
                        yield return new object[]
                        {
                            direction,
                            character,
                            kind
                        };
        }

        internal static string LobConfiguration(int port) => Configuration(port) + ";Use Oracle Prepare Execute=true;Use Lob Locators=true";
        internal static byte[] InlineLob(byte[] data)
        {
            var result = new byte[40 + data.Length];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(result, 0x4c4f4221);
            result[4] = 1;
            result[28] = 1;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(36), (uint)data.Length);
            data.CopyTo(result, 40);
            return result;
        }

        internal static byte[] ExternalLob(int length)
        {
            var result = new byte[92];
            new byte[]
            {
                1,
                132,
                1,
                0,
                2,
                1,
                0,
                0,
                1,
                129,
                0,
                0
            }.CopyTo(result, 0);
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(result.AsSpan(28), length);
            return result;
        }

        internal static async Task LobQueryReply(PacketChannel channel, byte type, byte[] locator)
        {
            await Query(channel, "select lob_value");
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(Column("lob", type));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(WithLength(locator));
            await channel.WritePacketAsync(Eof());
            channel.BeginCommand();
        }

        internal static async Task LobReadReply(PacketChannel channel, int amount, byte[] chunk, bool character, string? number = null, byte precision = 38)
        {
            await channel.WritePacketAsync(OracleExecuteHeader(4, 2, 4));
            for (var i = 0; i < 4; i++)
                await channel.WritePacketAsync(Column("p" + i, 253));
            await channel.WritePacketAsync(Eof());
            var amountColumn = Column("amount", number == null ? (byte)8 : (byte)246);
            amountColumn[amountColumn.Length - 2] = precision;
            var decimalPoint = number?.IndexOf('.') ?? -1;
            if (decimalPoint >= 0)
                amountColumn[amountColumn.Length - 3] = checked((byte)(number!.Length - decimalPoint - 1));
            await channel.WritePacketAsync(amountColumn);
            await channel.WritePacketAsync(Column("buffer", character ? (byte)253 : (byte)203, character ? (ushort)45 : (ushort)63));
            await channel.WritePacketAsync(Eof());
            var row = new MemoryStream();
            row.Write(new byte[] { 0, 0 });
            row.Write(number == null ? BitConverter.GetBytes((long)amount) : WithLength(Encoding.ASCII.GetBytes(number)));
            row.Write(WithLength(chunk));
            await channel.WritePacketAsync(row.ToArray());
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(Ok());
        }

        public sealed class LongDataSource : Stream
        {
            internal readonly int _length;
            internal readonly bool _asynchronous;
            internal LongDataSource(int length, bool asynchronous)
            {
                _length = length;
                _asynchronous = asynchronous;
            }

            internal int BytesRead { get; private set; }
            internal bool WasDisposed { get; private set; }
            internal Action<int>? BeforeRead { get; set; }
            internal Func<CancellationToken, Task>? BeforeReadAsync { get; set; }
            internal int ChunkSize { get; set; } = 3011;
            public override bool CanRead => !WasDisposed;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new InvalidOperationException("Length must not be read.");
            public override long Position { get => throw new InvalidOperationException(); set => throw new InvalidOperationException(); }

            internal int Fill(byte[] buffer, int offset, int count)
            {
                BeforeRead?.Invoke(BytesRead);
                Assert.InRange(count, 1, 8192);
                var size = Math.Min(Math.Min(count, ChunkSize), _length - BytesRead);
                for (var i = 0; i < size; i++)
                    buffer[offset + i] = (byte)((BytesRead + i) % 251);
                BytesRead += size;
                return size;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                Assert.False(_asynchronous);
                return Fill(buffer, offset, count);
            }

            public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                Assert.True(_asynchronous);
                if (BeforeReadAsync != null)
                    await BeforeReadAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                return Fill(buffer, offset, count);
            }

            protected override void Dispose(bool disposing)
            {
                WasDisposed = true;
                base.Dispose(disposing);
            }

            public override void Flush() => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        public sealed class EqualMultiStream : MemoryStream
        {
            internal EqualMultiStream(byte value) : base(new[] { value })
            {
            }

            public override bool Equals(object? obj) => obj is EqualMultiStream;
            public override int GetHashCode() => 0;
        }

        public sealed class InvalidMultiStream : MemoryStream
        {
            internal readonly int _count;
            internal InvalidMultiStream(int count)
            {
                _count = count;
            }

            public override int Read(byte[] buffer, int offset, int count) => _count;
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Task.FromResult(_count);
        }

        internal const string MySqlLiteralStateSql = "SELECT @@character_set_client, @@character_set_connection, @@collation_connection, @@sql_mode";
        internal static async Task MySqlLiteralState(PacketChannel channel, string client = "utf8mb4", string connection = "utf8mb4", string collation = "utf8mb4_general_ci", string modes = "", bool deprecated = false)
        {
            channel.BeginCommand();
            await Query(channel, MySqlLiteralStateSql, deprecated);
            await channel.WritePacketAsync(new byte[] { 4 });
            for (var i = 0; i < 4; i++)
                await channel.WritePacketAsync(Column("s" + i, 253));
            if (!deprecated)
                await channel.WritePacketAsync(Eof(2));
            using var bytes = new MemoryStream();
            foreach (var value in new[]
            {
                client,
                connection,
                collation,
                modes
            }

            )
            {
                var encoded = Encoding.UTF8.GetBytes(value);
                Assert.True(encoded.Length < 251);
                bytes.WriteByte((byte)encoded.Length);
                bytes.Write(encoded);
            }

            await channel.WritePacketAsync(bytes.ToArray());
            await channel.WritePacketAsync(MySqlProcedureEnd(deprecated));
        }

        internal static async Task MySqlFunctionReturnValueCore(bool asynchronous, int fetchSize = 0)
        {
            var server = MySqlProcedureServer(async channel =>
            {
                var prepare = await StatementCommand(channel, 22);
                var sql = Encoding.UTF8.GetString(prepare, 1, prepare.Length - 1);
                Assert.Matches("^SET @obc_[0-9a-f]{32}_0 = `db`\\.`f`\\(\\?, \\?\\)$", sql);
                var variable = sql.Split(' ')[1];
                await Prepared(channel, 81, 2);
                var execute = await StatementCommand(channel, 23);
                Assert.Equal(PreparedParameters.Execute(81, PreparedParameters.Encode(new[] { new OceanBaseParameter { Value = 7L }, new OceanBaseParameter { Value = 5L } }, OceanBaseCompatibilityMode.MySql)), execute);
                await channel.WritePacketAsync(Ok(status: 2));
                channel.BeginCommand();
                await Query(channel, "SELECT " + variable);
                await channel.WritePacketAsync(new byte[] { 1 });
                await channel.WritePacketAsync(Column("return_value", 8));
                await channel.WritePacketAsync(Eof(2));
                await channel.WritePacketAsync(new byte[] { 2, 52, 50 });
                await channel.WritePacketAsync(Eof(2));
                Assert.Equal(new byte[] { 25, 81, 0, 0, 0 }, await StatementCommand(channel, 25));
                channel.BeginCommand();
                await Query(channel, "after function");
                await channel.WritePacketAsync(Ok(1, 2));
            });
            using var connection = new OceanBaseConnection(Configuration(server.Port));
            try
            {
                await connection.OpenAsync();
                using var command = (OceanBaseCommand)connection.CreateCommand();
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = "db.f";
                command.FetchSize = fetchSize;
                var returnValue = new OceanBaseParameter
                {
                    Direction = ParameterDirection.ReturnValue,
                    Value = "old"
                };
                command.Parameters.Add(returnValue);
                command.Parameters.Add(new OceanBaseParameter { Value = 7L });
                command.Parameters.Add(new OceanBaseParameter { Value = 5L });
                using var reader = asynchronous ? await command.ExecuteReaderAsync() : command.ExecuteReader();
                Assert.Equal("old", returnValue.Value);
                Assert.False(asynchronous ? await reader.ReadAsync() : reader.Read());
                Assert.False(asynchronous ? await reader.NextResultAsync() : reader.NextResult());
                Assert.Equal(42L, returnValue.Value);
                Assert.Equal(fetchSize, command.FetchSize);
                if (asynchronous)
                    await command.DisposeAsync();
                else
                    command.Dispose();
                using var after = connection.CreateCommand();
                after.CommandText = "after function";
                Assert.Equal(1, asynchronous ? await after.ExecuteNonQueryAsync() : after.ExecuteNonQuery());
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal static (OceanBaseParameter Output, OceanBaseParameter InOut) AddMySqlProcedureParameters(OceanBaseCommand command)
        {
            command.CommandType = CommandType.StoredProcedure;
            command.CommandText = "p";
            command.Parameters.Add(new OceanBaseParameter { Value = 7L });
            var output = new OceanBaseParameter
            {
                Direction = ParameterDirection.Output,
                Value = new object ()
            };
            var inout = new OceanBaseParameter
            {
                Direction = ParameterDirection.InputOutput,
                Value = "中文'input"
            };
            command.Parameters.Add(output);
            command.Parameters.Add(inout);
            return (output, inout);
        }

        public static IEnumerable<object[]> MySqlProcedureFailureCases()
        {
            foreach (var async in new[]
            {
                false,
                true
            }

            )
                for (var stage = 0; stage < 5; stage++)
                    yield return new object[]
                    {
                        async,
                        stage
                    };
        }

        internal static async Task MySqlProcedureFailureCore(bool async, int stage, int fetchSize = 0)
        {
            var server = MySqlProcedureServer(async channel =>
            {
                var variables = await MySqlProcedureInitialize(channel, false);
                await StatementCommand(channel, 22);
                await Prepared(channel, 81, 1);
                await StatementCommand(channel, 23);
                if (stage == 0)
                    await channel.WritePacketAsync(Error());
                else
                {
                    await channel.WritePacketAsync(Ok(3, 2));
                    channel.BeginCommand();
                    await Query(channel, "SELECT " + string.Join(", ", variables));
                    if (stage == 1)
                        await channel.WritePacketAsync(Error());
                    else
                    {
                        await channel.WritePacketAsync(new byte[] { 2 });
                        await channel.WritePacketAsync(Column("out", 8));
                        await channel.WritePacketAsync(Column("inout", 253));
                        await channel.WritePacketAsync(Eof(2));
                        if (stage != 2)
                            await channel.WritePacketAsync(new byte[] { 1, 55, 3, 110, 101, 119 });
                        if (stage == 3)
                        {
                            await channel.WritePacketAsync(new byte[] { 1, 56, 3, 110, 101, 119 });
                            await AssertOracleExecuteTransportClosed(channel);
                            return;
                        }

                        if (stage == 4)
                        {
                            channel.Close();
                            return;
                        }

                        await channel.WritePacketAsync(Eof(2));
                    }
                }

                Assert.Equal(new byte[] { 25, 81, 0, 0, 0 }, await StatementCommand(channel, 25));
                channel.BeginCommand();
                await Query(channel, "after failed procedure");
                await channel.WritePacketAsync(Ok(1, 2));
            });
            using var connection = new OceanBaseConnection(Configuration(server.Port));
            try
            {
                await connection.OpenAsync();
                var command = (OceanBaseCommand)connection.CreateCommand();
                var parameters = AddMySqlProcedureParameters(command);
                command.FetchSize = fetchSize;
                var old = parameters.Output.Value;
                var error = await Record.ExceptionAsync(async () =>
                {
                    if (async)
                        await command.ExecuteNonQueryAsync();
                    else
                        command.ExecuteNonQuery();
                });
                Assert.NotNull(error);
                Assert.Same(old, parameters.Output.Value);
                Assert.Equal("中文'input", parameters.InOut.Value);
                if (stage >= 3)
                {
                    Assert.True(Assert.IsType<OceanBaseException>(error).IsExecutionOutcomeUnknown);
                    Assert.Equal(ConnectionState.Broken, connection.State);
                }
                else
                {
                    Assert.Equal(ConnectionState.Open, connection.State);
                    if (stage <= 1)
                        Assert.False(Assert.IsType<OceanBaseException>(error).IsExecutionOutcomeUnknown);
                    else
                        Assert.IsType<ProtocolException>(error);
                }

                command.Dispose();
                if (stage < 3)
                {
                    using var after = connection.CreateCommand();
                    after.CommandText = "after failed procedure";
                    Assert.Equal(1, await after.ExecuteNonQueryAsync());
                }
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal static LoopbackServer MySqlProcedureServer(Func<PacketChannel, Task> exchange, bool deprecated = false, bool psMultiResults = true) => LoopbackServer.Start(async client =>
        {
            var channel = new PacketChannel(client.GetStream());
            var greeting = (byte[])ProtocolFixture.Load("initial-handshake-oceanbase").Payload.Clone();
            if (psMultiResults)
                greeting[41] |= 4;
            else
                greeting[41] &= 251;
            if (deprecated)
                greeting[Array.IndexOf(greeting, (byte)0, 1) + 20] |= 1;
            await channel.WritePacketAsync(greeting);
            await channel.ReadPacketAsync();
            await channel.WritePacketAsync(Ok(status: 2));
            await ServerIdentity.ReplyAsync(channel, oracle: false, deprecated: deprecated);
            await exchange(channel);
        });
        public static IEnumerable<object[]> MySqlProcedureCases()
        {
            foreach (var async in new[]
            {
                false,
                true
            }

            )
                foreach (var deprecated in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var sequential in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var close in new[]
                        {
                            false,
                            true
                        }

                        )
                            yield return new object[]
                            {
                                async,
                                deprecated,
                                sequential,
                                close
                            };
        }

        internal static byte[] MySqlProcedureEnd(bool deprecated, bool more = false) => deprecated ? new byte[]
        {
            254,
            0,
            0,
            more ? (byte)10 : (byte)2,
            0,
            0,
            0
        }

        : Eof(more ? (byte)10 : (byte)2);
        internal static async Task<string[]> MySqlProcedureInitialize(PacketChannel channel, bool deprecated)
        {
            var prepare = await StatementCommand(channel, 22, deprecated);
            var sql = Encoding.UTF8.GetString(prepare, 1, prepare.Length - 1);
            Assert.StartsWith("SET @", sql);
            var assignments = sql.Substring(4).Split(", ");
            Assert.Equal(2, assignments.Length);
            var variables = assignments.Select(a => a.Split(" = ")[0]).ToArray();
            Assert.All(assignments, a => Assert.EndsWith(" = ?", a));
            Assert.NotEqual(variables[0], variables[1]);
            Assert.All(variables, v => Assert.Matches("^@obc_[0-9a-f]{32}_[0-9]+$", v));
            await Prepared(channel, 80, 2, deprecated: deprecated);
            var execute = await StatementCommand(channel, 23, deprecated);
            Assert.Equal(PreparedParameters.Execute(80, PreparedParameters.Encode(new[] { new OceanBaseParameter { Value = DBNull.Value }, new OceanBaseParameter { Value = "中文'input" } }, OceanBaseCompatibilityMode.MySql)), execute);
            await channel.WritePacketAsync(Ok(status: 2));
            Assert.Equal(new byte[] { 25, 80, 0, 0, 0 }, await StatementCommand(channel, 25, deprecated));
            return variables;
        }

        internal static async Task MySqlProcedureReply(PacketChannel channel, bool deprecated, byte value, bool more)
        {
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(Column("normal", 8));
            if (!deprecated)
                await channel.WritePacketAsync(Eof(2));
            await channel.WritePacketAsync(new byte[] { 0, 0, value, 0, 0, 0, 0, 0, 0, 0 });
            await channel.WritePacketAsync(MySqlProcedureEnd(deprecated, more));
        }

        internal static async Task MySqlProcedureResultsCore(bool async, bool deprecated, bool sequential, bool close, int fetchSize = 0)
        {
            var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var server = MySqlProcedureServer(async channel =>
            {
                var variables = await MySqlProcedureInitialize(channel, deprecated);
                var prepare = await StatementCommand(channel, 22, deprecated);
                Assert.Equal("CALL `db`.`p``name`(?, " + string.Join(", ", variables) + ")", Encoding.UTF8.GetString(prepare, 1, prepare.Length - 1));
                await Prepared(channel, 81, 1, deprecated: deprecated);
                Assert.Equal(PreparedParameters.Execute(81, PreparedParameters.Encode(new[] { new OceanBaseParameter { Value = 7L } }, OceanBaseCompatibilityMode.MySql)), await StatementCommand(channel, 23, deprecated));
                await MySqlProcedureReply(channel, deprecated, 9, more: true);
                await MySqlProcedureReply(channel, deprecated, 10, more: true);
                await channel.WritePacketAsync(Ok(3, status: 2));
                channel.BeginCommand();
                await Query(channel, "SELECT " + string.Join(", ", variables), deprecated);
                await channel.WritePacketAsync(new byte[] { 2 });
                await channel.WritePacketAsync(Column("out", 8));
                await channel.WritePacketAsync(Column("inout", 253));
                if (!deprecated)
                    await channel.WritePacketAsync(Eof(2));
                await channel.WritePacketAsync(new byte[] { 251, 3, 110, 101, 119 });
                waiting.TrySetResult();
                await release.Task;
                await channel.WritePacketAsync(MySqlProcedureEnd(deprecated));
                Assert.Equal(new byte[] { 25, 81, 0, 0, 0 }, await StatementCommand(channel, 25, deprecated));
                channel.BeginCommand();
                await Query(channel, "after procedure", deprecated);
                await channel.WritePacketAsync(Ok(1, status: 2));
            }, deprecated);
            using var connection = new OceanBaseConnection(Configuration(server.Port));
            try
            {
                await connection.OpenAsync();
                using var command = (OceanBaseCommand)connection.CreateCommand();
                Assert.Equal(OceanBaseCompatibilityMode.MySql, connection.CompatibilityMode);
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = "db.`p``name`";
                command.FetchSize = fetchSize;
                command.Parameters.Add(new OceanBaseParameter { ParameterName = "ignored name", Value = 7L });
                var output = new OceanBaseParameter
                {
                    Direction = ParameterDirection.Output,
                    Value = new object ()
                };
                var inout = new OceanBaseParameter
                {
                    Direction = ParameterDirection.InputOutput,
                    Value = "中文'input"
                };
                command.Parameters.Add(output);
                command.Parameters.Add(inout);
                using var reader = async ? await command.ExecuteReaderAsync(sequential ? CommandBehavior.SequentialAccess : CommandBehavior.Default) : command.ExecuteReader(sequential ? CommandBehavior.SequentialAccess : CommandBehavior.Default);
                Assert.Equal(1, reader.FieldCount);
                Assert.True(async ? await reader.ReadAsync() : reader.Read());
                Assert.Equal(9L, reader.GetInt64(0));
                if (!close)
                {
                    Assert.False(async ? await reader.ReadAsync() : reader.Read());
                    Assert.True(async ? await reader.NextResultAsync() : reader.NextResult());
                    Assert.True(async ? await reader.ReadAsync() : reader.Read());
                    Assert.Equal(10L, reader.GetInt64(0));
                    Assert.False(async ? await reader.ReadAsync() : reader.Read());
                    Assert.True(async ? await reader.NextResultAsync() : reader.NextResult());
                    Assert.Equal(0, reader.FieldCount);
                    Assert.False(async ? await reader.ReadAsync() : reader.Read());
                }

                var completing = Task.Run(async () =>
                {
                    if (close)
                    {
                        if (async)
                            await reader.CloseAsync();
                        else
                            reader.Close();
                    }
                    else
                        Assert.False(async ? await reader.NextResultAsync() : reader.NextResult());
                });
                await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.IsType<object>(output.Value);
                Assert.Equal("中文'input", inout.Value);
                using var blocked = connection.CreateCommand();
                blocked.CommandText = "cannot interleave";
                Assert.Throws<InvalidOperationException>(() => blocked.ExecuteNonQuery());
                release.TrySetResult();
                await completing.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(DBNull.Value, output.Value);
                Assert.Equal("new", inout.Value);
                Assert.Equal(3, reader.RecordsAffected);
                Assert.Equal(fetchSize, command.FetchSize);
                if (async)
                    await command.DisposeAsync();
                else
                    command.Dispose();
                using var after = connection.CreateCommand();
                after.CommandText = "after procedure";
                Assert.Equal(1, await after.ExecuteNonQueryAsync());
            }
            finally
            {
                release.TrySetResult();
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        public static IEnumerable<object[]> MySqlProcedureFetchHintCases()
        {
            foreach (var row in MySqlProcedureCases())
                foreach (var fetchSize in new[]
                {
                    1,
                    int.MaxValue
                }

                )
                    yield return row.Concat(new object[] { fetchSize }).ToArray();
        }

        internal static (OceanBaseParameter Output, OceanBaseParameter InOut) AddMySqlScriptParameters(OceanBaseCommand command)
        {
            command.CommandText = "CALL p(?,?); SELECT ?";
            var output = new OceanBaseParameter
            {
                Direction = ParameterDirection.Output,
                Value = new object ()
            };
            var inout = new OceanBaseParameter
            {
                Direction = ParameterDirection.InputOutput,
                Value = "中文'input"
            };
            command.Parameters.Add(output);
            command.Parameters.Add(inout);
            command.Parameters.Add(new OceanBaseParameter { Value = 7 });
            return (output, inout);
        }

        public static IEnumerable<object[]> NamedLobScalarOutputCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var kind in new[]
                {
                    "text",
                    "procedure",
                    "function"
                }

                )
                    foreach (var prepared in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var failure in new[]
                        {
                            false,
                            true
                        }

                        )
                            yield return new object[]
                            {
                                asynchronous,
                                kind,
                                prepared,
                                failure
                            };
        }

        internal static byte[] NanosPayload(uint nanosecond = 123456789, byte scale = 9) => new byte[]
        {
            20,
            24,
            2,
            29,
            13,
            14,
            15,
            (byte)nanosecond,
            (byte)(nanosecond >> 8),
            (byte)(nanosecond >> 16),
            (byte)(nanosecond >> 24),
            scale
        };
        internal static async Task<byte[]> ReadNationalClientCommand(PacketChannel channel, string national, bool deprecated = false)
        {
            channel.BeginCommand();
            var request = await channel.ReadPacketAsync();
            while (request[0] == 3)
            {
                var sql = Encoding.UTF8.GetString(request, 1, request.Length - 1);
                if (sql == SessionTimeZoneSql)
                    await TimeZoneReply(channel, deprecated: deprecated);
                else if (sql == NationalCharacterSetSql)
                    await NationalCharacterSetReply(channel, national, deprecated: deprecated);
                else
                    break;
                channel.BeginCommand();
                request = await channel.ReadPacketAsync();
            }

            return request;
        }

        public static IEnumerable<object[]> NationalCases()
        {
            foreach (var name in new[] { "utf8mb4", "utf16" }.Concat(TestInfrastructure.ClientCharacterSetFixture.Samples.Select(s => s.Name)))
                foreach (var async in new[] { false, true })
                    foreach (var binary in new[] { false, true })
                        foreach (var sequential in new[] { false, true }) yield return new object[] { name, async, binary, sequential };
        }

        public static IEnumerable<object[]> NationalEncodingSamples() => ClientCharacterSetFixture.Samples.Select(s => new object[] { s.Name, s.Text, s.Hex });
        internal static async Task ArrayMetadata(PacketChannel channel, bool deprecated, ushort parameters = 1, bool outputs = false, bool pl = false)
        {
            await channel.WritePacketAsync(OracleExecuteHeader(parameters, outputs ? (ushort)4 : (ushort)3, pl && outputs ? 6u : outputs ? 3u : 2u));
            for (var i = 0; i < parameters; i++)
                await channel.WritePacketAsync(Column("p", 8));
            if (!deprecated)
                await channel.WritePacketAsync(Eof(5));
            await channel.WritePacketAsync(Column("sql_no", 8));
            await channel.WritePacketAsync(Column("error_code", 8));
            if (outputs)
                await channel.WritePacketAsync(Column("out", 0));
            await channel.WritePacketAsync(Column("error_message", 253));
            if (!deprecated)
                await channel.WritePacketAsync(Eof(5));
        }

        internal static byte[] ArrayWireRow(long positionOrCount, long code = 0, string? output = null, bool hasOutput = false)
        {
            var row = new byte[]
            {
                0,
                code == 0 ? hasOutput ? output == null ? (byte)48 : (byte)32 : (byte)16 : hasOutput ? (byte)16 : (byte)0
            }.Concat(BitConverter.GetBytes(positionOrCount)).Concat(BitConverter.GetBytes(code));
            if (hasOutput && output != null)
                row = row.Concat(WithLength(ResultColumn.Utf8.GetBytes(output)));
            if (code != 0)
                row = row.Concat(new byte[] { 6, 115, 101, 99, 114, 101, 116 });
            return row.ToArray();
        }

        internal static async Task OracleArrayExecutionCore(bool asynchronous, bool deprecated, bool prepared, int fetchSize = 0)
        {
            var server = Server(async channel =>
            {
                await TransactionBegin(channel);
                if (prepared)
                {
                    await StatementCommand(channel, 22, deprecated);
                    await Prepared(channel, 42, 1, deprecated: deprecated);
                }

                var cursor = new ByteCursor(await StatementCommand(channel, 0xa1, deprecated));
                Assert.Equal(0xa1, cursor.ReadUInt8());
                Assert.Equal(prepared ? 42u : 0u, cursor.ReadUInt32());
                Assert.Equal(0, cursor.ReadUInt8());
                Assert.Equal(2u, cursor.ReadUInt32());
                Assert.Equal("update t set x=?", ResultColumn.Utf8.GetString(cursor.ReadLengthEncodedBytes()));
                Assert.Equal(1u, cursor.ReadUInt32());
                Assert.Equal(new byte[] { 0, 1, 160, 0, 0, 0, 0, 246, 3, 2, 1, 49, 1, 50 }, cursor.ReadBytes(14));
                Assert.Equal(128u, cursor.ReadUInt32());
                await ArrayMetadata(channel, deprecated);
                await channel.WritePacketAsync(ArrayWireRow(2));
                await channel.WritePacketAsync(ArrayWireRow(1, 1));
                await channel.WritePacketAsync(ArrayWireRow(0));
                var end = deprecated ? Ok(0, 5) : Eof(5);
                end[0] = 254;
                await channel.WritePacketAsync(end);
                await channel.WritePacketAsync(Ok(2, 5));
                Assert.Equal(new byte[] { 25, 42, 0, 0, 0 }, await StatementCommand(channel, 25, deprecated));
                channel.BeginCommand();
                await TransactionEnd(channel, false);
            }, deprecated, serverVersion: "4.3.5.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync();
                using var transaction = (OceanBaseTransaction)await connection.BeginTransactionAsync();
                using var command = (OceanBaseCommand)connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "update t set x=:p";
                command.FetchSize = fetchSize;
                var type = connection.CreateArrayType("NUMBER", transaction);
                command.Parameters.Add(new OceanBaseParameter { ParameterName = "p", Value = type.CreateValue(1, null, 2) });
                if (prepared)
                {
                    if (asynchronous)
                        await command.PrepareAsync();
                    else
                        command.Prepare();
                }

                var result = asynchronous ? await command.ExecuteArrayAsync(3) : command.ExecuteArray(3);
                Assert.Same(result, command.ArrayBindingResult);
                Assert.True(result.IsComplete);
                Assert.Equal(2, result.RecordsAffected);
                Assert.Equal(fetchSize, command.FetchSize);
                Assert.Equal(new long? [] { 2, null, 0 }, result.Items.Select(i => i.RecordsAffected));
                Assert.Equal(1, result.Items[1].ServerErrorCode);
                Assert.Same(connection, transaction.Connection);
                command.Dispose();
                await transaction.RollbackAsync();
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal static ResultColumn[] ArrayResultColumns() => new[]
        {
            ResultColumn.Parse(Column("sql_no", 8), OceanBaseCompatibilityMode.Oracle),
            ResultColumn.Parse(Column("error_code", 8), OceanBaseCompatibilityMode.Oracle),
            ResultColumn.Parse(Column("error_message", 253), OceanBaseCompatibilityMode.Oracle),
        };
        internal static byte[]? [] ArrayResultRow(long positionOrCount, long code = 0, string? message = null) => new byte[]? []
        {
            BitConverter.GetBytes(positionOrCount),
            BitConverter.GetBytes(code),
            message == null ? null : ResultColumn.Utf8.GetBytes(message)
        };
        public static IEnumerable<object[]> OracleFloatingPointReaderCases()
        {
            foreach (byte type in new byte[]
            {
                4,
                5
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var binary in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var sequential in new[]
                        {
                            false,
                            true
                        }

                        )
                            yield return new object[]
                            {
                                type,
                                asynchronous,
                                binary,
                                sequential
                            };
        }

        internal static async Task OracleInOutStreamReply(PacketChannel channel, bool rawOutput = true)
        {
            var header = OracleExecuteHeader(1, 1, 4);
            header[1] = 60;
            await channel.WritePacketAsync(header);
            await channel.WritePacketAsync(Column("p", 254, charset: 63));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(Column("p", rawOutput ? (byte)203 : (byte)254, charset: rawOutput ? (ushort)63 : (ushort)45));
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(rawOutput ? new byte[] { 0, 0, 2, 0, 255 } : new byte[] { 0, 0, 4, 48, 48, 70, 70 });
            await channel.WritePacketAsync(Eof());
        }

        public static IEnumerable<object[]> OracleNumberFloatReaderCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var binary in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var sequential in new[]
                    {
                        false,
                        true
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            binary,
                            sequential
                        };
        }

        public static IEnumerable<object[]> OraclePrepareExecuteResponseCases()
        {
            foreach (var async in new[]
            {
                false,
                true
            }

            )
                foreach (var sequential in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var deprecated in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var rows in new[]
                        {
                            false,
                            true
                        }

                        )
                            yield return new object[]
                            {
                                async,
                                sequential,
                                deprecated,
                                rows
                            };
        }

        internal static byte[] OracleExecuteHeader(ushort parameters = 2, ushort columns = 1, uint flags = 4, bool rows = true) => new byte[]
        {
            0,
            42,
            0,
            0,
            0,
            (byte)columns,
            (byte)(columns >> 8),
            (byte)parameters,
            (byte)(parameters >> 8),
            0,
            0,
            0,
            (byte)flags,
            (byte)(flags >> 8),
            (byte)(flags >> 16),
            (byte)(flags >> 24),
            rows ? (byte)1 : (byte)0
        };
        internal static async Task OracleExecuteRows(PacketChannel channel, bool deprecated, bool rows = true, ushort parameters = 2)
        {
            await channel.WritePacketAsync(OracleExecuteHeader(parameters, rows ? (ushort)1 : (ushort)0, rows: rows));
            for (var i = 0; i < parameters; i++)
                await channel.WritePacketAsync(Column("p", 253));
            if (parameters != 0 && !deprecated)
                await channel.WritePacketAsync(Eof());
            if (!rows)
                return;
            await channel.WritePacketAsync(Column("value", 8));
            if (!deprecated)
                await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(new byte[] { 0, 0, 42, 0, 0, 0, 0, 0, 0, 0 });
            var end = deprecated ? Ok() : Eof();
            if (deprecated)
                end[0] = 254;
            await channel.WritePacketAsync(end);
        }

        internal static async Task AssertOracleExecuteTransportClosed(PacketChannel channel)
        {
            channel.BeginCommand();
            var error = await Record.ExceptionAsync(() => channel.ReadPacketAsync());
            if (error is ProtocolException)
                Assert.Contains("Connection closed", error.Message);
            else
                Assert.Equal(System.Net.Sockets.SocketError.ConnectionReset, Assert.IsType<System.Net.Sockets.SocketException>(Assert.IsType<System.IO.IOException>(error).InnerException).SocketErrorCode);
        }

        internal static LoopbackServer IdentityProbeServer(Func<PacketChannel, Task> exchange) => LoopbackServer.Start(async client =>
        {
            var channel = new PacketChannel(client.GetStream());
            await channel.WritePacketAsync(ProtocolFixture.Load("initial-handshake-oceanbase").Payload);
            await channel.ReadPacketAsync();
            await channel.WritePacketAsync(Ok());
            channel.BeginCommand();
            await Query(channel, "select ob_version(), @@ob_compatibility_mode from dual");
            await exchange(channel);
        });
        internal static async Task OracleOutputReply(PacketChannel channel, bool deprecated, uint flags = 4, bool rows = true, bool extraRow = false, bool metadataOutput = false)
        {
            await channel.WritePacketAsync(OracleExecuteHeader(2, 1, flags));
            await channel.WritePacketAsync(Column("in", 8));
            await channel.WritePacketAsync(Column("out", 8));
            if (!deprecated)
                await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(Column("output", 8));
            if (!deprecated)
                await channel.WritePacketAsync(metadataOutput ? new byte[] { 254, 0, 0, 0, 16 } : Eof());
            if (rows)
                await channel.WritePacketAsync(new byte[] { 0, 0, 42, 0, 0, 0, 0, 0, 0, 0 });
            if (extraRow)
                await channel.WritePacketAsync(new byte[] { 0, 0, 43, 0, 0, 0, 0, 0, 0, 0 });
            var end = deprecated ? Ok() : Eof();
            if (deprecated)
                end[0] = 254;
            await channel.WritePacketAsync(end);
        }

        public static IEnumerable<object[]> OraclePublicExecutionCases()
        {
            foreach (var async in new[]
            {
                false,
                true
            }

            )
                foreach (var sequential in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var deprecated in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var function in new[]
                        {
                            false,
                            true
                        }

                        )
                            foreach (var metadataOutput in new[]
                            {
                                false,
                                true
                            }

                            )
                                if (!deprecated || !metadataOutput)
                                    yield return new object[]
                                    {
                                        async,
                                        sequential,
                                        deprecated,
                                        function,
                                        metadataOutput
                                    };
        }

        internal static async Task OracleReturningIntoUsesBinaryBindingsAndPublishesZeroRowsAsNullCore(bool async, uint flags, bool empty, int fetchSize = 0)
        {
            const string sql = "update t set x=? returning x into ?";
            var inout = flags == 3 && !empty;
            var server = Server(async channel =>
            {
                var request = await StatementCommand(channel, 0xa1);
                var encoded = inout ? new byte[]
                {
                    0,
                    1,
                    8,
                    0,
                    8,
                    0,
                    7,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    8,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0
                }

                : new byte[]
                {
                    2,
                    1,
                    8,
                    0,
                    6,
                    0,
                    7,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0
                };
                Assert.Equal(OraclePrepareExecutePacket.Build(0, sql, 2, encoded), request);
                await OracleOutputReply(channel, false, flags, rows: !empty);
                await channel.WritePacketAsync(Ok(empty ? (byte)0 : (byte)1));
                await StatementCommand(channel, 25);
            }, serverVersion: "2.2.76");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync();
                var command = (OceanBaseCommand)connection.CreateCommand();
                command.FetchSize = fetchSize;
                command.CommandText = "update t set x=:input returning x into :output";
                command.Parameters.Add(new OceanBaseParameter { ParameterName = "input", Value = 7L });
                var output = new OceanBaseParameter
                {
                    ParameterName = "output",
                    Direction = inout ? ParameterDirection.InputOutput : ParameterDirection.Output,
                    Value = inout ? (object)8L : "old"
                };
                command.Parameters.Add(output);
                Assert.Null(async ? await command.ExecuteScalarAsync() : command.ExecuteScalar());
                Assert.Equal(empty ? DBNull.Value : (object)42L, output.Value);
                if (async)
                    await command.DisposeAsync();
                else
                    command.Dispose();
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal static async Task OracleOutputWaitsForAllResultsAndEarlyClosePreservesOldValueCore(bool async, bool earlyClose, int fetchSize = 0)
        {
            var server = Server(async channel =>
            {
                await StatementCommand(channel, 0xa1);
                await OracleOutputReply(channel, false);
                await channel.WritePacketAsync(Ok(status: 14));
                if (earlyClose)
                {
                    await AssertOracleExecuteTransportClosed(channel);
                    return;
                }

                await channel.WritePacketAsync(new byte[] { 1 });
                await channel.WritePacketAsync(Column("visible", 8));
                await channel.WritePacketAsync(Eof());
                await channel.WritePacketAsync(new byte[] { 0, 0, 55, 0, 0, 0, 0, 0, 0, 0 });
                await channel.WritePacketAsync(Eof());
                await StatementCommand(channel, 25);
            }, serverVersion: "4.0.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync();
                var command = (OceanBaseCommand)connection.CreateCommand();
                command.FetchSize = fetchSize;
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = "p";
                command.Parameters.Add(new OceanBaseParameter { ParameterName = "input", Value = 7L });
                var output = new OceanBaseParameter
                {
                    ParameterName = "output",
                    Direction = ParameterDirection.Output,
                    Value = "old"
                };
                command.Parameters.Add(output);
                using var reader = async ? await command.ExecuteReaderAsync() : command.ExecuteReader();
                Assert.Equal("old", output.Value);
                Assert.Equal(0, reader.FieldCount);
                if (!earlyClose)
                {
                    Assert.True(async ? await reader.NextResultAsync() : reader.NextResult());
                    Assert.Equal("old", output.Value);
                    Assert.True(async ? await reader.ReadAsync() : reader.Read());
                    Assert.Equal(55L, reader.GetInt64(0));
                    Assert.False(async ? await reader.ReadAsync() : reader.Read());
                    Assert.Equal(42L, output.Value);
                    Assert.False(async ? await reader.NextResultAsync() : reader.NextResult());
                }

                if (async)
                    await reader.CloseAsync();
                else
                    reader.Close();
                if (earlyClose)
                    Assert.Equal("old", output.Value);
                if (async)
                    await command.DisposeAsync();
                else
                    command.Dispose();
                await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal static async Task OracleOutputErrorsNeverPublishAndKnownErrorsAllowSessionReuseCore(bool async, bool laterError, int fetchSize = 0)
        {
            var server = Server(async channel =>
            {
                await StatementCommand(channel, 0xa1);
                await OracleOutputReply(channel, false);
                if (laterError)
                    await channel.WritePacketAsync(Ok(status: 14));
                await channel.WritePacketAsync(Error());
                await StatementCommand(channel, 25);
                channel.BeginCommand();
                await Query(channel, "after error");
                await channel.WritePacketAsync(Ok(1));
            }, serverVersion: "4.2.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync();
                var command = (OceanBaseCommand)connection.CreateCommand();
                command.FetchSize = fetchSize;
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = "p";
                command.Parameters.Add(new OceanBaseParameter { ParameterName = "input", Value = 7L });
                var output = new OceanBaseParameter
                {
                    ParameterName = "output",
                    Direction = ParameterDirection.InputOutput,
                    Value = 8L
                };
                command.Parameters.Add(output);
                var error = await Assert.ThrowsAsync<OceanBaseException>(async () =>
                {
                    if (async)
                        await command.ExecuteNonQueryAsync();
                    else
                        command.ExecuteNonQuery();
                });
                Assert.False(error.IsExecutionOutcomeUnknown);
                Assert.Equal(1064, error.ServerErrorCode);
                Assert.Equal(8L, output.Value);
                if (async)
                    await command.DisposeAsync();
                else
                    command.Dispose();
                using var after = connection.CreateCommand();
                after.CommandText = "after error";
                Assert.Equal(1, await after.ExecuteNonQueryAsync());
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal static async Task OpeningIdentityAndOutputCancellationNeverPublishOrReplayCore(bool async, bool versionProbe, bool timeout, int fetchSize = 0)
        {
            var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var server = versionProbe ? IdentityProbeServer(async channel =>
            {
                waiting.SetResult();
                await AssertOracleExecuteTransportClosed(channel);
            }) : Server(async channel =>
            {
                await StatementCommand(channel, 0xa1);
                await OracleOutputReply(channel, false);
                waiting.SetResult();
                await AssertOracleExecuteTransportClosed(channel);
            }, serverVersion: "4.2.0");
            using var cancellation = new CancellationTokenSource();
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true" + (versionProbe && timeout ? ";Connection Timeout=1" : ""));
            try
            {
                if (!versionProbe)
                    await connection.OpenAsync();
                using var command = (OceanBaseCommand)connection.CreateCommand();
                command.FetchSize = fetchSize;
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = "p";
                command.CommandTimeout = timeout ? 1 : 5;
                command.Parameters.Add(new OceanBaseParameter { ParameterName = "in", Value = 7L });
                var output = new OceanBaseParameter
                {
                    ParameterName = "out",
                    Direction = ParameterDirection.Output,
                    Value = "old"
                };
                command.Parameters.Add(output);
                Task executing = versionProbe ? async ? connection.OpenAsync(cancellation.Token) : Task.Run(connection.Open) : async ? command.ExecuteNonQueryAsync(cancellation.Token) : Task.Run(command.ExecuteNonQuery);
                await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
                if (!timeout)
                {
                    if (async)
                        cancellation.Cancel();
                    else if (versionProbe)
                        connection.Close();
                    else
                        command.Cancel();
                }

                var error = await Record.ExceptionAsync(() => executing.WaitAsync(TimeSpan.FromSeconds(10)));
                if (!versionProbe)
                {
                    var unknown = Assert.IsType<OceanBaseException>(error);
                    Assert.True(unknown.IsExecutionOutcomeUnknown);
                    error = unknown.InnerException;
                }

                if (timeout)
                    Assert.IsType<TimeoutException>(error);
                else
                {
                    var canceled = Assert.IsAssignableFrom<OperationCanceledException>(error);
                    if (async)
                        Assert.Equal(cancellation.Token, canceled.CancellationToken);
                }

                Assert.Equal("old", output.Value);
                Assert.Equal(versionProbe ? ConnectionState.Closed : ConnectionState.Broken, connection.State);
                await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal static async Task OracleProcedureWithoutParametersUsesPrepareExecuteAndClosesItsIdCore(bool async, int fetchSize = 0)
        {
            var server = Server(async channel =>
            {
                Assert.Equal(OraclePrepareExecutePacket.Build(0, "BEGIN p(); END;", 0, Array.Empty<byte>()), await StatementCommand(channel, 0xa1));
                await channel.WritePacketAsync(OracleExecuteHeader(0, 0, 0, rows: false));
                await channel.WritePacketAsync(Ok(3));
                await StatementCommand(channel, 25);
            }, serverVersion: "2.2.76.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync();
                var command = (OceanBaseCommand)connection.CreateCommand();
                command.FetchSize = fetchSize;
                command.CommandText = "p";
                command.CommandType = CommandType.StoredProcedure;
                Assert.Equal(3, async ? await command.ExecuteNonQueryAsync() : command.ExecuteNonQuery());
                if (async)
                    await command.DisposeAsync();
                else
                    command.Dispose();
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        public static IEnumerable<object[]> OracleRowIdReaderCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var binary in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var sequential in new[]
                    {
                        false,
                        true
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            binary,
                            sequential
                        };
        }

        public static IEnumerable<object[]> OracleStandalonePrepareCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var deprecated in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var shape in new[]
                    {
                        "text",
                        "procedure",
                        "function",
                        "returning"
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            deprecated,
                            shape
                        };
        }

        internal static async Task OracleStandalonePrepareDefersValuesAndTransfersStatementToExecutionCore(bool asynchronous, bool deprecated, string shape, int fetchSize = 0)
        {
            var sql = shape == "returning" ? "insert into t values (?) returning id into ?" : shape == "text" ? "BEGIN ? := ?; END;" : shape == "function" ? "BEGIN ? := pkg.func(?); END;" : "BEGIN pkg.proc(?, ?); END;";
            var server = Server(async channel =>
            {
                var prepare = await StatementCommand(channel, 22, deprecated);
                Assert.Equal(sql, System.Text.Encoding.UTF8.GetString(prepare, 1, prepare.Length - 1));
                await Prepared(channel, 42, shape == "returning" ? (ushort)1 : (ushort)2, shape == "returning" ? (ushort)1 : (ushort)0, deprecated);
                for (var execution = 0; execution < 2; execution++)
                {
                    var bytes = new ByteCursor(await StatementCommand(channel, 0xa1, deprecated));
                    Assert.Equal(0xa1, bytes.ReadUInt8());
                    Assert.Equal(execution == 0 ? 42u : 0u, bytes.ReadUInt32());
                    Assert.Equal(0, bytes.ReadUInt8());
                    Assert.Equal(1u, bytes.ReadUInt32());
                    Assert.Equal(sql, System.Text.Encoding.UTF8.GetString(bytes.ReadLengthEncodedBytes()));
                    Assert.Equal(2u, bytes.ReadUInt32());
                    await OracleOutputReply(channel, deprecated);
                    await channel.WritePacketAsync(Ok(2));
                    Assert.Equal(new byte[] { 25, 42, 0, 0, 0 }, await StatementCommand(channel, 25, deprecated));
                }

                channel.BeginCommand();
                await Query(channel, "after", deprecated);
                await channel.WritePacketAsync(Ok(1));
            }, deprecated, serverVersion: "4.3.5.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            Exception? failure = null;
            try
            {
                await connection.OpenAsync();
                using var command = (OceanBaseCommand)connection.CreateCommand();
                command.FetchSize = fetchSize;
                command.CommandType = shape == "text" || shape == "returning" ? CommandType.Text : CommandType.StoredProcedure;
                command.CommandText = shape == "returning" ? "insert into t values (:input) returning id into :result" : shape == "text" ? "BEGIN :result := :input; END;" : shape == "function" ? "pkg.func" : "pkg.proc";
                var input = new OceanBaseParameter
                {
                    ParameterName = "input",
                    DbType = DbType.Int64,
                    Value = "not encoded during Prepare"
                };
                var output = new OceanBaseParameter
                {
                    ParameterName = "result",
                    Direction = shape == "function" ? ParameterDirection.ReturnValue : ParameterDirection.Output,
                    Value = "unchanged"
                };
                command.Parameters.Add(input);
                command.Parameters.Add(output);
                for (var i = 0; i < 2; i++)
                {
                    if (asynchronous)
                        await command.PrepareAsync();
                    else
                        command.Prepare();
                    Assert.Equal("unchanged", output.Value);
                    Assert.False(command.HasSentSql);
                    Assert.False(connection.GetOpenSession().RequiresDiscardOnReturn);
                }

                input.Value = 7L;
                for (var i = 0; i < 2; i++)
                {
                    Assert.Equal(2, asynchronous ? await command.ExecuteNonQueryAsync() : command.ExecuteNonQuery());
                    Assert.Equal(fetchSize, command.FetchSize);
                    Assert.Equal(42L, output.Value);
                    output.Value = "unchanged";
                }

                using var after = connection.CreateCommand();
                after.CommandText = "after";
                Assert.Equal(1, await after.ExecuteNonQueryAsync());
            }
            catch (Exception error)
            {
                failure = error;
                throw;
            }
            finally
            {
                connection.Close();
                server.Stop();
                try
                {
                    await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
                }
                catch when (failure != null)
                {
                }
            }
        }

        internal static OceanBaseCommand OracleStandaloneCall(OceanBaseConnection connection)
        {
            var command = (OceanBaseCommand)connection.CreateCommand();
            command.CommandType = CommandType.StoredProcedure;
            command.CommandText = "pkg.proc";
            command.Parameters.Add(new OceanBaseParameter { ParameterName = "input", DbType = DbType.Int64, Value = 7L });
            command.Parameters.Add(new OceanBaseParameter { ParameterName = "result", Direction = ParameterDirection.Output, Value = "old" });
            return command;
        }

        internal const string OracleXaRecoverySql = "declare x DBMS_XA_XID_ARRAY := DBMS_XA_XID_ARRAY(); BEGIN x := DBMS_XA.XA_RECOVER(); ? := x; END;";
        internal static async Task OracleXaInitialize(PacketChannel channel)
        {
            await Query(channel, "set autocommit = 0");
            await channel.WritePacketAsync(Ok(status: 0));
        }

        internal static byte[] XaBytes(ByteCursor cursor) => cursor.ReadBytes((int)cursor.ReadLengthEncodedInteger());
        internal static async Task OracleXaRequest(PacketChannel channel, string operation, int? flag = null, bool previous = false, int format = -2, byte[]? global = null, byte[]? branch = null)
        {
            if (previous)
                Assert.Equal(new byte[] { 25, 42, 0, 0, 0 }, await StatementCommand(channel, 25));
            var cursor = new ByteCursor(await StatementCommand(channel, 0xa1));
            Assert.Equal(0xa1, cursor.ReadUInt8());
            Assert.Equal(0u, cursor.ReadUInt32());
            Assert.Equal(0, cursor.ReadUInt8());
            Assert.Equal(1u, cursor.ReadUInt32());
            var sql = Encoding.UTF8.GetString(XaBytes(cursor));
            Assert.Equal(operation == "RECOVER" ? OracleXaRecoverySql : "select DBMS_XA.XA_" + operation + (flag.HasValue ? "(?, ?) from dual" : "(?) from dual"), sql);
            Assert.Equal(flag.HasValue ? 2u : 1u, cursor.ReadUInt32());
            Assert.Equal(operation == "RECOVER" ? 1 : 0, cursor.ReadUInt8());
            Assert.Equal(1, cursor.ReadUInt8());
            Assert.Equal(operation == "RECOVER" ? 6 : 160, cursor.ReadUInt16());
            if (operation != "RECOVER")
            {
                Assert.Equal("SYS", Encoding.UTF8.GetString(XaBytes(cursor)));
                Assert.Equal("DBMS_XA_XID", Encoding.UTF8.GetString(XaBytes(cursor)));
                Assert.Equal(0, cursor.ReadUInt8());
            }

            if (flag.HasValue)
                Assert.Equal(operation == "COMMIT" ? 1 : 3, cursor.ReadUInt16());
            if (operation != "RECOVER")
            {
                Assert.Equal(0, cursor.ReadUInt8());
                Assert.Equal(format.ToString(CultureInfo.InvariantCulture), Encoding.ASCII.GetString(XaBytes(cursor)));
                Assert.Equal(global ?? new byte[] { 0, 39, 255 }, XaBytes(cursor));
                Assert.Equal(branch ?? Array.Empty<byte>(), XaBytes(cursor));
                if (flag.HasValue)
                    Assert.Equal(unchecked((uint)flag.Value), operation == "COMMIT" ? cursor.ReadUInt8() : cursor.ReadUInt32());
            }

            Assert.Equal(0u, cursor.ReadUInt32());
            Assert.Equal(0u, cursor.ReadUInt32());
            cursor.ReadUInt32();
            Assert.Equal(0u, cursor.ReadUInt32());
            Assert.False(cursor.HasRemaining);
        }

        internal static async Task OracleXaScalarReply(PacketChannel channel, int parameterCount, long code = 0, bool tail = true, ushort tailStatus = 0, string? malformed = null, byte affected = 0)
        {
            await channel.WritePacketAsync(OracleExecuteHeader((ushort)parameterCount, 1, flags: 0));
            await channel.WritePacketAsync(ComplexColumn("SYS", "DBMS_XA_XID"));
            if (parameterCount == 2)
                await channel.WritePacketAsync(Column("flag", 3));
            await channel.WritePacketAsync(Eof(0));
            await channel.WritePacketAsync(Column("XA_RESULT", malformed == "text" ? (byte)253 : malformed == "fraction" ? (byte)246 : (byte)8));
            await channel.WritePacketAsync(Eof(0));
            var row = malformed == "null" ? new byte[]
            {
                0,
                4
            }

            : malformed == "fraction" ? new byte[]
            {
                0,
                0,
                3,
                49,
                46,
                53
            }

            : malformed == "text" ? new byte[]
            {
                0,
                0,
                1,
                48
            }

            : new byte[]
            {
                0,
                0
            }.Concat(BitConverter.GetBytes(code)).ToArray();
            if (malformed != "missing")
                await channel.WritePacketAsync(row);
            if (malformed == "multiple")
                await channel.WritePacketAsync(row);
            if (malformed == "null" || malformed == "text" || malformed == "fraction" || malformed == "wide" || malformed == "multiple")
            {
                Assert.Equal(0, await channelStreamRead(channel));
                return;
            }

            await channel.WritePacketAsync(Eof(0));
            if (tail)
                await channel.WritePacketAsync(new byte[] { 0, (byte)(malformed == "affected" ? 2 : affected), (byte)(malformed == "insert" ? 1 : 0), (byte)tailStatus, (byte)(tailStatus >> 8), 0, 0 });
        }

        internal static async Task OracleXaRecoveryReply(PacketChannel channel, byte[] collection, bool tail = true, string? malformed = null, ushort tailStatus = 0, byte affected = 0)
        {
            await channel.WritePacketAsync(OracleExecuteHeader(1, 1, flags: 4));
            await channel.WritePacketAsync(ComplexColumn("SYS", "DBMS_XA_XID_ARRAY"));
            await channel.WritePacketAsync(Eof(0));
            await channel.WritePacketAsync(ComplexColumn("SYS", malformed == "type" ? "OTHER" : "DBMS_XA_XID_ARRAY"));
            if (malformed == "type")
            {
                Assert.Equal(0, await channelStreamRead(channel));
                return;
            }

            await channel.WritePacketAsync(Eof(0));
            var row = malformed == "null" ? new byte[]
            {
                0,
                4
            }

            : new byte[]
            {
                0,
                0
            }.Concat(collection).ToArray();
            if (malformed != "missing")
                await channel.WritePacketAsync(row);
            if (malformed == "members")
            {
                Assert.Equal(0, await channelStreamRead(channel));
                return;
            }

            if (malformed == "multiple")
            {
                await channel.WritePacketAsync(row);
                Assert.Equal(0, await channelStreamRead(channel));
                return;
            }

            await channel.WritePacketAsync(Eof(0));
            if (tail)
                await channel.WritePacketAsync(new byte[] { 0, affected, 0, (byte)tailStatus, (byte)(tailStatus >> 8), 0, 0 });
        }

        // Independent wire fixture: result bitmaps reserve two bits at both nesting levels.
        internal static byte[] OracleXaCollection(string? format, byte[]? global, byte[]? branch, int count = 1, bool nullElement = false)
        {
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            if (count < 251)
                writer.Write((byte)count);
            else
            {
                writer.Write((byte)252);
                writer.Write((ushort)count);
            }

            var bitmap = new byte[(count + 9) / 8];
            if (nullElement)
                bitmap[0] = 4;
            writer.Write(bitmap);
            for (var i = 0; i < count; i++)
            {
                if (i == 0 && nullElement)
                    continue;
                writer.Write((byte)((format == null ? 4 : 0) | (global == null ? 8 : 0) | (branch == null ? 16 : 0)));
                foreach (var field in new[]
                {
                    format == null ? null : Encoding.ASCII.GetBytes(format),
                    global,
                    branch
                }

                )
                    if (field != null)
                    {
                        writer.Write((byte)field.Length);
                        writer.Write(field);
                    }
            }

            return bytes.ToArray();
        }

        public static IEnumerable<object[]> OwnedLobDrainCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var character in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var anonymous in new[]
                    {
                        false,
                        true
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            character,
                            anonymous
                        };
        }

        internal static async Task OwnedLobDrainPrepared(PacketChannel channel, byte id, byte code, bool anonymous)
        {
            await StatementCommand(channel, 22);
            await channel.WritePacketAsync(new byte[] { 0, id, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
            await channel.WritePacketAsync(anonymous ? ComplexColumn("", "", element: code) : Column("lob", code));
            await channel.WritePacketAsync(Eof());
        }

        internal static async Task OwnedLobDrainReply(PacketChannel channel, byte code, bool anonymous, bool binary, bool isNull)
        {
            channel.BeginResponse();
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(anonymous ? ComplexColumn("", "", element: code) : Column("lob", code));
            await channel.WritePacketAsync(Eof());
            var field = WithLength(InlineLob(new byte[] { 97 }));
            if (anonymous)
                field = new byte[]
                {
                    1,
                    0
                }.Concat(field).ToArray();
            await channel.WritePacketAsync(isNull ? binary ? new byte[] { 0, 4 } : new byte[] { 251 } : binary ? new byte[] { 0, 0 }.Concat(field).ToArray() : field);
            await channel.WritePacketAsync(Eof());
        }

        public static IEnumerable<object[]> OwnedLobResultCases()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var multiSend in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var character in new[]
                    {
                        false,
                        true
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            multiSend,
                            character
                        };
        }

        public static IEnumerable<object[]> PackageFinalRows()
        {
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var sequential in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var fault in new[]
                    {
                        "none",
                        "identity",
                        "text"
                    }

                    )
                        yield return new object[]
                        {
                            asynchronous,
                            sequential,
                            fault
                        };
        }

        internal static void AssertPiece(byte[] packet, byte statement, ushort index, byte piece, int offset, int count)
        {
            Assert.Equal(17 + count * 2, packet.Length);
            var length = count * 2;
            Assert.Equal(new byte[] { 162, statement, 0, 0, 0, (byte)index, (byte)(index >> 8), piece, 0, (byte)length, (byte)(length >> 8), 0, 0, 0, 0, 0, 0 }, packet.Take(17));
            var data = Enumerable.Range(offset, count).Select(i => (byte)(i % 251)).ToArray();
            Assert.Equal(Convert.ToHexString(data), Encoding.ASCII.GetString(packet, 17, count * 2));
        }

        public static IEnumerable<object[]> ExternalLobInterruptions()
        {
            foreach (var character in new[]
            {
                false,
                true
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var interruption in new[]
                    {
                        "cancel",
                        "close",
                        "handle",
                        "stream",
                        "timeout"
                    }

                    )
                        if (asynchronous || interruption != "cancel")
                            yield return new object[]
                            {
                                character,
                                asynchronous,
                                interruption
                            };
        }

        internal static async Task VerifyPooledReaderClose(bool oracle, bool asynchronous, bool batchReader)
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var server = LoopbackServer.Start(async client =>
            {
                var channel = new PacketChannel(client.GetStream());
                await channel.WritePacketAsync(ProtocolFixture.Load("initial-handshake-oceanbase").Payload, stop.Token);
                await channel.ReadPacketAsync(stop.Token);
                await channel.WritePacketAsync(oracle ? TimeZoneOk("+00:00") : Ok(status: 2), stop.Token);
                await ServerIdentity.ReplyAsync(channel, oracle, token: stop.Token);
                await Query(channel, "old reader");
                await channel.WritePacketAsync(new byte[] { 1 }, stop.Token);
                await channel.WritePacketAsync(Column("value", 3), stop.Token);
                await channel.WritePacketAsync(Eof(2), stop.Token);
                await channel.WritePacketAsync(new byte[] { 1, 49 }, stop.Token);
                await channel.WritePacketAsync(Eof(2), stop.Token);
                channel.BeginCommand();
                Assert.Equal(new byte[] { 31 }, await channel.ReadPacketAsync(stop.Token));
                await channel.WritePacketAsync(Ok(status: 2), stop.Token);
                if (oracle)
                    await ServerIdentity.ReplyOracleAutocommitAsync(channel, stop.Token);
                channel.BeginCommand();
                Assert.Equal(new byte[] { 14 }, await channel.ReadPacketAsync(stop.Token));
                await channel.WritePacketAsync(Ok(status: 2), stop.Token);
                channel.BeginCommand();
                await Query(channel, "new lease survives");
                await channel.WritePacketAsync(Ok(1, 2), stop.Token);
                Assert.Equal(0, await client.GetStream().ReadAsync(new byte[1], stop.Token));
            });
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Pooling=true;Max Pool Size=1;Pool Wait Timeout=1");
            DbDataReader? reader = null;
            Task? closing = null;
            Exception? failure = null;
            try
            {
                if (asynchronous)
                    await connection.OpenAsync(stop.Token);
                else
                    connection.Open();
                var session = connection.GetOpenSession();
                var generation = session.Generation;
                using var command = connection.CreateCommand();
                command.CommandText = "old reader";
                using var batch = connection.CreateBatch();
                BatchItem(batch, "old reader");
                reader = batchReader ? asynchronous ? await batch.ExecuteReaderAsync(CommandBehavior.CloseConnection, stop.Token) : batch.ExecuteReader(CommandBehavior.CloseConnection) : asynchronous ? await command.ExecuteReaderAsync(CommandBehavior.CloseConnection, stop.Token) : command.ExecuteReader(CommandBehavior.CloseConnection);
                Assert.True(asynchronous ? await reader.ReadAsync(stop.Token) : reader.Read());
                Assert.False(asynchronous ? await reader.ReadAsync(stop.Token) : reader.Read());
                Assert.False(asynchronous ? await reader.NextResultAsync(stop.Token) : reader.NextResult());
                if (batchReader)
                {
                    var gate = typeof(OceanBaseConnection).GetField("_gate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(connection)!;
                    lock (gate)
                    {
                        closing = Task.Run(async () =>
                        {
                            if (asynchronous)
                                await reader.DisposeAsync();
                            else
                                reader.Dispose();
                        });
                        Assert.True(SpinWait.SpinUntil(() => !session.IsReservedForOther(null), TimeSpan.FromSeconds(2)), "The old batch must release its reservation before closing the logical connection.");
                        connection.Close();
                        connection.Open();
                        Assert.Same(session, connection.GetOpenSession());
                        Assert.True(session.Generation > generation);
                    }

                    await closing.WaitAsync(stop.Token);
                }
                else
                {
                    if (asynchronous)
                        await connection.CloseAsync();
                    else
                        connection.Close();
                    if (asynchronous)
                        await connection.OpenAsync(stop.Token);
                    else
                        connection.Open();
                    Assert.Same(session, connection.GetOpenSession());
                    Assert.True(session.Generation > generation);
                    if (asynchronous)
                        await reader.DisposeAsync();
                    else
                        reader.Dispose();
                }

                Assert.Equal(ConnectionState.Open, connection.State);
                using var next = connection.CreateCommand();
                next.CommandText = "new lease survives";
                Assert.Equal(1, asynchronous ? await next.ExecuteNonQueryAsync(stop.Token) : next.ExecuteNonQuery());
                OceanBaseConnection.ClearPool(connection);
                if (asynchronous)
                    await connection.CloseAsync();
                else
                    connection.Close();
                await server.Completion.WaitAsync(stop.Token);
            }
            catch (Exception error)
            {
                failure = error;
                throw;
            }
            finally
            {
                var cleanupErrors = new List<Exception>();
                foreach (var cleanup in new Action[]
                {
                    () => reader?.Dispose(),
                    connection.Close,
                    () => OceanBaseConnection.ClearPool(connection),
                    () => stop.Cancel(),
                    server.Stop
                }

                )
                {
                    try
                    {
                        cleanup();
                    }
                    catch (Exception error)
                    {
                        cleanupErrors.Add(error);
                    }
                }

                foreach (var task in closing == null ? new[]
                {
                    server.Completion
                }

                : new[]
                {
                    closing,
                    server.Completion
                }

                )
                {
                    try
                    {
                        await task;
                    }
                    catch (OperationCanceledException)when (failure != null && stop.IsCancellationRequested)
                    {
                    }
                    catch (SocketException)when (failure != null && stop.IsCancellationRequested)
                    {
                    }
                    catch (ObjectDisposedException)when (failure != null && stop.IsCancellationRequested)
                    {
                    }
                    catch (Exception error)
                    {
                        cleanupErrors.Add(error);
                    }
                }

                if (cleanupErrors.Count != 0)
                {
                    if (failure != null)
                        cleanupErrors.Insert(0, failure);
                    throw new AggregateException(cleanupErrors);
                }
            }
        }

        public static IEnumerable<object[]> PooledLobPhases()
        {
            foreach (var character in new[]
            {
                false,
                true
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var phase in new[]
                    {
                        "handle",
                        "open",
                        "partial",
                        "complete",
                        "disposed"
                    }

                    )
                        yield return new object[]
                        {
                            character,
                            asynchronous,
                            phase
                        };
        }

        internal static async Task<PacketChannel> ResourceHandshake(TcpClient client, CancellationToken token)
        {
            var channel = new PacketChannel(client.GetStream());
            var greeting = (byte[])ProtocolFixture.Load("initial-handshake-oceanbase").Payload.Clone();
            greeting[Array.IndexOf(greeting, (byte)0, 1) + 20] |= 32;
            await channel.WritePacketAsync(greeting, token);
            await channel.ReadPacketAsync(token);
            await channel.WritePacketAsync(SessionVariablesOk(new NationalCharacterSet("utf8mb4", "utf8mb4", "utf8mb4").Variables("+00:00")), token);
            await ServerIdentity.ReplyAsync(channel, token: token);
            return channel;
        }

        internal static async Task ResourceTransportClosed(TcpClient client, CancellationToken token)
        {
            try
            {
                Assert.Equal(0, await client.GetStream().ReadAsync(new byte[1], token));
            }
            catch (IOException error)when (error.InnerException is SocketException socket && socket.SocketErrorCode == SocketError.ConnectionReset)
            {
            }
        }

        internal static async Task ResourceReplacement(PacketChannel channel, TcpClient client, CancellationToken token)
        {
            channel.BeginCommand();
            await Query(channel, "replacement is usable");
            await channel.WritePacketAsync(Ok(1), token);
            Assert.Equal(0, await client.GetStream().ReadAsync(new byte[1], token));
        }

        internal static async Task FinishResourceTest(Action[] cleanups, Task serving, CancellationTokenSource stop, Exception? failure, Task? pending = null, Exception? observedReadError = null)
        {
            var errors = new List<Exception>();
            foreach (var cleanup in cleanups)
            {
                try
                {
                    cleanup();
                }
                catch (Exception error)
                {
                    errors.Add(error);
                }
            }

            try
            {
                await serving;
            }
            catch (OperationCanceledException)when (failure != null && stop.IsCancellationRequested)
            {
            }
            catch (SocketException)when (failure != null && stop.IsCancellationRequested)
            {
            }
            catch (ObjectDisposedException)when (failure != null && stop.IsCancellationRequested)
            {
            }
            catch (Exception error)
            {
                errors.Add(error);
            }

            if (pending != null)
            {
                try
                {
                    await pending;
                }
                catch (Exception error)when (ReferenceEquals(error, observedReadError))
                {
                }
                catch (Exception error)
                {
                    errors.Add(error);
                }
            }

            if (errors.Count != 0)
            {
                if (failure != null)
                    errors.Insert(0, failure);
                throw new AggregateException(errors);
            }
        }

        public static IEnumerable<object[]> TransactionResponseLossRows()
        {
            foreach (var oracle in new[]
            {
                false,
                true
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var commit in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var partial in new[]
                        {
                            false,
                            true
                        }

                        )
                            yield return new object[]
                            {
                                oracle,
                                asynchronous,
                                commit,
                                partial
                            };
        }

        public static IEnumerable<object[]> PooledXaPhases()
        {
            foreach (var oracle in new[]
            {
                false,
                true
            }

            )
                foreach (var asynchronous in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var phase in new[]
                    {
                        "idle",
                        "active",
                        "ended",
                        "suspended",
                        "prepared",
                        "committed",
                        "rolledback"
                    }

                    )
                        yield return new object[]
                        {
                            oracle,
                            asynchronous,
                            phase
                        };
        }

        public static IEnumerable<object[]> PrimitiveWireValues()
        {
            yield return new object[]
            {
                (sbyte)-2,
                (ushort)1,
                new byte[]
                {
                    254
                }
            };
            yield return new object[]
            {
                byte.MaxValue,
                (ushort)0x8001,
                new byte[]
                {
                    255
                }
            };
            yield return new object[]
            {
                short.MinValue,
                (ushort)2,
                new byte[]
                {
                    0,
                    128
                }
            };
            yield return new object[]
            {
                ushort.MaxValue,
                (ushort)0x8002,
                new byte[]
                {
                    255,
                    255
                }
            };
            yield return new object[]
            {
                int.MinValue,
                (ushort)3,
                new byte[]
                {
                    0,
                    0,
                    0,
                    128
                }
            };
            yield return new object[]
            {
                uint.MaxValue,
                (ushort)0x8003,
                new byte[]
                {
                    255,
                    255,
                    255,
                    255
                }
            };
            yield return new object[]
            {
                long.MinValue,
                (ushort)8,
                new byte[]
                {
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    128
                }
            };
            yield return new object[]
            {
                ulong.MaxValue,
                (ushort)0x8008,
                new byte[]
                {
                    255,
                    255,
                    255,
                    255,
                    255,
                    255,
                    255,
                    255
                }
            };
            yield return new object[]
            {
                -1.5f,
                (ushort)4,
                new byte[]
                {
                    0,
                    0,
                    192,
                    191
                }
            };
            yield return new object[]
            {
                -1.5d,
                (ushort)5,
                new byte[]
                {
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    248,
                    191
                }
            };
        }

        internal static async Task<byte[]> StatementCommand(PacketChannel channel, byte code, bool deprecated = false)
        {
            channel.BeginCommand();
            var request = await ReadClientCommand(channel, deprecated);
            Assert.Equal(code, request[0]);
            return request;
        }

        internal static async Task Prepared(PacketChannel channel, byte id, ushort parameters, ushort columns = 0, bool deprecated = false)
        {
            await channel.WritePacketAsync(new byte[] { 0, id, 0, 0, 0, (byte)columns, (byte)(columns >> 8), (byte)parameters, (byte)(parameters >> 8), 0, 0, 0 });
            for (var i = 0; i < parameters; i++)
                await channel.WritePacketAsync(Column("p", 253));
            if (parameters > 0 && !deprecated)
                await channel.WritePacketAsync(Eof());
            for (var i = 0; i < columns; i++)
                await channel.WritePacketAsync(Column("n", 8));
            if (columns > 0 && !deprecated)
                await channel.WritePacketAsync(Eof());
        }

        public static IEnumerable<object[]> PrepareAsyncTargetAssets()
        {
            yield return new object[]
            {
                "netstandard2.1"
            };
            yield return new object[]
            {
                "net" + Environment.Version.Major + ".0"
            };
        }

        internal static async Task ProtocolCancellationObservation(bool asynchronous, bool close, Action beforeCancel)
        {
            var server = Server(async channel => Assert.Equal(0, await channelStreamRead(channel)));
            using var connection = new OceanBaseConnection(Configuration(server.Port));
            try
            {
                await connection.OpenAsync();
                using var command = connection.CreateCommand();
                command.CommandText = "private-diagnostics-write";
                using var wire = new ProtocolFaultStream(new byte[] { 1 });
                // Cancel inside the header read, after the response read has actually started.
                wire.AfterInputConsumed = () =>
                {
                    beforeCancel();
                    if (close)
                        connection.Close();
                    else
                        command.Cancel();
                };
                using (var lease = connection.GetOpenSession().Acquire())
                {
                    lease.Channel.ReplaceUnderlyingStream(wire);
                    lease.Complete();
                }

                var pending = asynchronous ? command.ExecuteNonQueryAsync() : Task.Run(() => command.ExecuteNonQuery());
                var error = await Assert.ThrowsAsync<OceanBaseException>(() => pending.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.True(error.IsExecutionOutcomeUnknown);
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        public static IEnumerable<object[]> ScalarProviderParameters()
        {
            yield return new object[]
            {
                "SByte",
                DbType.SByte,
                (sbyte)-1
            };
            yield return new object[]
            {
                "Byte",
                DbType.Byte,
                byte.MaxValue
            };
            yield return new object[]
            {
                "Int16",
                DbType.Int16,
                short.MinValue
            };
            yield return new object[]
            {
                "UInt16",
                DbType.UInt16,
                ushort.MaxValue
            };
            yield return new object[]
            {
                "Int32",
                DbType.Int32,
                int.MinValue
            };
            yield return new object[]
            {
                "UInt32",
                DbType.UInt32,
                uint.MaxValue
            };
            yield return new object[]
            {
                "Int64",
                DbType.Int64,
                long.MinValue
            };
            yield return new object[]
            {
                "UInt64",
                DbType.UInt64,
                ulong.MaxValue
            };
            yield return new object[]
            {
                "Single",
                DbType.Single,
                1.25f
            };
            yield return new object[]
            {
                "Double",
                DbType.Double,
                1.25d
            };
            yield return new object[]
            {
                "Boolean",
                DbType.Boolean,
                true
            };
            yield return new object[]
            {
                "String",
                DbType.String,
                "中文"
            };
            yield return new object[]
            {
                "Binary",
                DbType.Binary,
                new byte[]
                {
                    0,
                    128,
                    255
                }
            };
            yield return new object[]
            {
                "Date",
                DbType.Date,
                new DateTime(2026, 10, 19)
            };
            yield return new object[]
            {
                "DateTime",
                DbType.DateTime,
                new DateTime(2026, 10, 19, 12, 34, 56)
            };
            yield return new object[]
            {
                "Time",
                DbType.Time,
                TimeSpan.FromMinutes(-30)
            };
        }

        internal static byte[] SchemaColumn(string name, byte type, uint length, byte precision = 0, byte scale = 0, ushort charset = 45, ushort flags = 0, string originalName = "amount", string originalTable = "ledger")
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
            foreach (var text in new[]
            {
                "def",
                "租户库",
                "l",
                originalTable,
                name,
                originalName
            }

            )
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                writer.Write((byte)bytes.Length);
                writer.Write(bytes);
            }

            writer.Write((byte)12);
            writer.Write(charset);
            writer.Write(length);
            writer.Write(type);
            writer.Write(flags);
            writer.Write(scale);
            writer.Write(precision);
            writer.Write((byte)0);
            return stream.ToArray();
        }

        public static TheoryData<bool, bool, bool, bool> ParentCursorOffsetCases()
        {
            var data = new TheoryData<bool, bool, bool, bool>();
            foreach (var asynchronous in new[]
            {
                false,
                true
            }

            )
                foreach (var deprecated in new[]
                {
                    false,
                    true
                }

                )
                    foreach (var sequential in new[]
                    {
                        false,
                        true
                    }

                    )
                        foreach (var disable in new[]
                        {
                            false,
                            true
                        }

                        )
                            data.Add(asynchronous, deprecated, sequential, disable);
            return data;
        }

        internal static async Task ReadRefCursorPagesAndRelease(bool async, bool deprecated, bool sequential, int slowThreshold = 0, int commandFetchSize = 0, CommandBehavior behavior = CommandBehavior.Default, bool advanceWithoutRead = false, bool cursorOffset = false, bool invalidInitialTail = false, bool commandCursorOffset = false, bool? readerCursorOffset = null, bool function = false)
        {
            var server = Server(async channel =>
            {
                var execute = await StatementCommand(channel, 0xa1, deprecated);
                Assert.Equal(0, execute[5]);
                var request = new ByteCursor(execute);
                request.Skip(10);
                Assert.Equal(function ? "BEGIN ? := pkg.open_cursor(); END;" : "BEGIN pkg.open_cursor(?); END;", Encoding.UTF8.GetString(request.ReadLengthEncodedBytes()));
                await channel.WritePacketAsync(OracleExecuteHeader(1, 1, 4));
                await channel.WritePacketAsync(Column("c", 163));
                if (!deprecated)
                    await channel.WritePacketAsync(Eof());
                await channel.WritePacketAsync(Column("c", 163));
                if (!deprecated)
                    await channel.WritePacketAsync(Eof());
                await channel.WritePacketAsync(new byte[] { 0, 0, 91, 0, 0, 0 });
                await channel.WritePacketAsync(CursorTerminator(2, deprecated));
                await channel.WritePacketAsync(Ok());
                for (var page = 0; page < 2; page++)
                {
                    channel.BeginCommand();
                    Assert.Equal(cursorOffset ? new byte[] { 28, 91, 0, 0, 0, 2, 0, 0, 0, 2, 0, 0, 0, 0, 0, 1, 0, 0, 0 } : new byte[] { 28, 91, 0, 0, 0, 2, 0, 0, 0 }, await StatementCommand(channel, 28, deprecated));
                    await CursorMetadata(channel, 2, deprecated, omitTerminator: deprecated);
                    await channel.WritePacketAsync(CursorRow(page * 2 + 1));
                    if (page == 0)
                        await channel.WritePacketAsync(CursorRow(2));
                    await channel.WritePacketAsync(CursorTerminator(page == 0 ? (byte)66 : (byte)130, deprecated));
                    if (cursorOffset)
                        await channel.WritePacketAsync(Ok(invalidInitialTail ? (byte)99 : page == 0 ? (byte)2 : (byte)3));
                    if (invalidInitialTail)
                        return;
                }

                for (var i = 0; i < 2; i++)
                {
                    channel.BeginCommand();
                    var close = await StatementCommand(channel, 25, deprecated);
                    Assert.Equal(new byte[] { 25, i == 0 ? (byte)91 : (byte)42, 0, 0, 0 }, close);
                }

                channel.BeginCommand();
                await Query(channel, "after", deprecated);
                await channel.WritePacketAsync(Ok(1));
            }, deprecated, serverVersion: "4.3.5.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true;Slow Query Threshold=" + slowThreshold);
            try
            {
                await connection.OpenAsync();
                var command = (OceanBaseCommand)connection.CreateCommand();
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = "pkg.open_cursor";
                command.FetchSize = commandFetchSize;
                command.UseCursorOffset = commandCursorOffset;
                var parameter = new OceanBaseParameter
                {
                    ParameterName = "c",
                    Direction = function ? ParameterDirection.ReturnValue : ParameterDirection.Output,
                    OceanBaseDbType = OceanBaseDbType.RefCursor
                };
                command.Parameters.Add(parameter);
                Assert.Equal(0, async ? await command.ExecuteNonQueryAsync() : command.ExecuteNonQuery());
                using var cursor = Assert.IsType<OceanBaseRefCursor>(parameter.Value);
                command.UseCursorOffset = false;
                command.Dispose(); // The output cursor owns the parent statement after command disposal.
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                {
                    cursor.GetDataReader(0, default);
                });
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => cursor.GetDataReaderAsync(0, default, default));
                Assert.Throws<NotSupportedException>(() =>
                {
                    cursor.GetDataReader(2, CommandBehavior.SchemaOnly);
                });
                using var canceled = new CancellationTokenSource();
                canceled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cursor.GetDataReaderAsync(cancellationToken: canceled.Token));
                var readerBehavior = behavior | (sequential ? CommandBehavior.SequentialAccess : CommandBehavior.Default);
                var explicitOffset = readerCursorOffset ?? (cursorOffset && !commandCursorOffset ? true : (bool? )null);
                using var reader = explicitOffset.HasValue ? async ? await cursor.GetDataReaderAsync(2, explicitOffset.Value, readerBehavior, CancellationToken.None) : cursor.GetDataReader(2, explicitOffset.Value, readerBehavior) : async ? await cursor.GetDataReaderAsync(2, readerBehavior) : cursor.GetDataReader(2, readerBehavior);
                if (invalidInitialTail)
                {
                    for (var i = 1L; i <= 2; i++)
                    {
                        Assert.True(async ? await reader.ReadAsync() : reader.Read());
                        Assert.Equal(i, reader.GetInt64(0));
                    }

                    var error = await Assert.ThrowsAsync<OceanBaseException>(async () =>
                    {
                        if (async)
                            await reader.ReadAsync();
                        else
                            reader.Read();
                    });
                    Assert.False(error.IsExecutionOutcomeUnknown);
                    Assert.Equal(ConnectionState.Broken, connection.State);
                }
                else
                {
                    if (slowThreshold > 0)
                        await Task.Delay(30);
                    Assert.Equal("n", reader.GetName(0));
                    Assert.Equal(typeof(long), reader.GetFieldType(0));
                    if (!advanceWithoutRead)
                    {
                        var rows = (behavior & CommandBehavior.SingleRow) != 0 ? 1 : 3;
                        for (var i = 1L; i <= rows; i++)
                        {
                            Assert.True(async ? await reader.ReadAsync() : reader.Read());
                            Assert.Equal(i, reader.GetInt64(0));
                        }

                        Assert.False(async ? await reader.ReadAsync() : reader.Read());
                    }

                    Assert.False(async ? await reader.NextResultAsync() : reader.NextResult());
                    Assert.False(await reader.ReadAsync());
                    Assert.False(reader.NextResult());
                    Assert.Throws<InvalidOperationException>(() => cursor.GetDataReader());
                    cursor.Dispose();
                    using var after = connection.CreateCommand();
                    after.CommandText = "after";
                    Assert.Equal(1, await after.ExecuteNonQueryAsync());
                }
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal static OceanBaseCommand RefCursorCall(OceanBaseConnection connection, int count = 1)
        {
            var command = connection.CreateCommand();
            command.CommandType = CommandType.StoredProcedure;
            command.CommandText = "pkg.open_cursor";
            for (var i = 0; i < count; i++)
                command.Parameters.Add(new OceanBaseParameter { ParameterName = "c" + i, Direction = ParameterDirection.Output, OceanBaseDbType = OceanBaseDbType.RefCursor, Value = "old" });
            return (OceanBaseCommand)command;
        }

        internal static async Task RefCursorOutput(PacketChannel channel, int count = 1, byte[]? row = null, bool empty = false, bool error = false)
        {
            await channel.WritePacketAsync(OracleExecuteHeader((ushort)count, (ushort)count, 4));
            for (var i = 0; i < count; i++)
                await channel.WritePacketAsync(Column("c" + i, 163));
            await channel.WritePacketAsync(Eof());
            for (var i = 0; i < count; i++)
                await channel.WritePacketAsync(Column("c" + i, 163));
            await channel.WritePacketAsync(Eof());
            if (!empty)
                await channel.WritePacketAsync(row ?? new byte[] { 0, 0, 91, 0, 0, 0 });
            await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(error ? Error() : Ok());
        }

        internal static async Task RefCursorOldHandleAndCommandCannotUseOrCloseReopenedConnectionCore(bool asynchronous, bool prepared)
        {
            var oldServer = Server(async channel =>
            {
                if (prepared)
                {
                    await StatementCommand(channel, 22);
                    await Prepared(channel, 42, 1);
                }

                await StatementCommand(channel, 0xa1);
                await RefCursorOutput(channel);
                await AssertOracleExecuteTransportClosed(channel);
            }, serverVersion: "4.2.0");
            var newServer = Server(async channel =>
            {
                await Query(channel, "new");
                await channel.WritePacketAsync(Ok(1));
            });
            using var connection = new OceanBaseConnection(Configuration(oldServer.Port) + ";Use Oracle Prepare Execute=true;Pooling=true");
            try
            {
                if (asynchronous)
                    await connection.OpenAsync();
                else
                    connection.Open();
                using var command = RefCursorCall(connection);
                if (prepared)
                {
                    if (asynchronous)
                        await command.PrepareAsync();
                    else
                        command.Prepare();
                }

                if (asynchronous)
                    await command.ExecuteNonQueryAsync();
                else
                    command.ExecuteNonQuery();
                using var cursor = Assert.IsType<OceanBaseRefCursor>(command.Parameters[0].Value);
                connection.Close();
                await oldServer.Completion.WaitAsync(TimeSpan.FromSeconds(10));
                connection.ConnectionString = Configuration(newServer.Port);
                if (asynchronous)
                    await connection.OpenAsync();
                else
                    connection.Open();
                Assert.Throws<InvalidOperationException>(() =>
                {
                    cursor.GetDataReader();
                });
                cursor.Dispose();
                command.Dispose();
                Assert.Equal(ConnectionState.Open, connection.State);
                using var after = connection.CreateCommand();
                after.CommandText = "new";
                Assert.Equal(1, asynchronous ? await after.ExecuteNonQueryAsync() : after.ExecuteNonQuery());
            }
            finally
            {
                connection.Close();
                oldServer.Stop();
                newServer.Stop();
            }

            await newServer.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal static async Task RefCursorEarlyReaderOrCursorCloseDestroysUnreadSessionCore(bool disposeCursor, CommandBehavior behavior = CommandBehavior.Default)
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var server = Server(async channel =>
            {
                await StatementCommand(channel, 0xa1);
                await RefCursorOutput(channel);
                await StatementCommand(channel, 28);
                await CursorMetadata(channel, 2);
                await channel.WritePacketAsync(CursorRow(1));
                ready.SetResult();
                await AssertOracleExecuteTransportClosed(channel);
            }, serverVersion: "4.2.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync();
                using var command = RefCursorCall(connection);
                await command.ExecuteNonQueryAsync();
                using var cursor = Assert.IsType<OceanBaseRefCursor>(command.Parameters[0].Value);
                using var reader = await cursor.GetDataReaderAsync(behavior: behavior);
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.True(await reader.ReadAsync());
                if (disposeCursor)
                    cursor.Dispose();
                else
                    reader.Close();
                Assert.Equal(ConnectionState.Broken, connection.State);
                await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                connection.Close();
                server.Stop();
            }
        }

        internal static async Task RefCursorFetchCancellationOrTimeoutDoesNotReclassifyCompletedSqlCore(bool timeout, bool nextPage, CommandBehavior behavior = CommandBehavior.Default)
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var server = Server(async channel =>
            {
                await StatementCommand(channel, 0xa1);
                await RefCursorOutput(channel);
                await StatementCommand(channel, 28);
                if (nextPage)
                {
                    await CursorMetadata(channel, 2);
                    await channel.WritePacketAsync(CursorRow(1));
                    await channel.WritePacketAsync(CursorTerminator(66, false));
                    await StatementCommand(channel, 28);
                }

                ready.SetResult();
                await AssertOracleExecuteTransportClosed(channel);
            }, serverVersion: "4.2.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            using var cancellation = new CancellationTokenSource();
            try
            {
                await connection.OpenAsync();
                using var command = RefCursorCall(connection);
                command.CommandTimeout = timeout ? 1 : 10;
                await command.ExecuteNonQueryAsync();
                using var cursor = Assert.IsType<OceanBaseRefCursor>(command.Parameters[0].Value);
                async Task Fetch()
                {
                    using var reader = await cursor.GetDataReaderAsync(1, behavior, cancellation.Token);
                    Assert.True(await reader.ReadAsync());
                    await reader.ReadAsync(cancellation.Token);
                }

                var fetching = Fetch();
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
                if (!timeout)
                    cancellation.Cancel();
                var error = await Record.ExceptionAsync(() => fetching.WaitAsync(TimeSpan.FromSeconds(10)));
                if (timeout)
                    Assert.IsType<TimeoutException>(error);
                else
                    Assert.Equal(cancellation.Token, Assert.IsAssignableFrom<OperationCanceledException>(error).CancellationToken);
                Assert.Equal(ConnectionState.Broken, connection.State);
                await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                connection.Close();
                server.Stop();
            }
        }

        internal static async Task RefCursorBadFetchBreaksSessionWithoutClaimingSqlOutcomeUnknownCore(string kind, CommandBehavior behavior = CommandBehavior.Default)
        {
            var server = Server(async channel =>
            {
                await StatementCommand(channel, 0xa1);
                await RefCursorOutput(channel);
                await StatementCommand(channel, 28);
                if (kind == "error")
                {
                    if (behavior != CommandBehavior.Default)
                    {
                        await CursorMetadata(channel, 2);
                        await channel.WritePacketAsync(CursorRow(1));
                        await channel.WritePacketAsync(CursorTerminator(66, false));
                        await StatementCommand(channel, 28);
                    }

                    await channel.WritePacketAsync(Error());
                }
                else
                {
                    await CursorMetadata(channel, 2);
                    if (kind != "no-progress")
                        await channel.WritePacketAsync(CursorRow(1));
                    if (kind == "extra-row")
                        await channel.WritePacketAsync(CursorRow(2));
                    else
                        await channel.WritePacketAsync(CursorTerminator(66, false));
                    if (kind == "changed-metadata")
                    {
                        await StatementCommand(channel, 28);
                        await channel.WritePacketAsync(new byte[] { 1 });
                        await channel.WritePacketAsync(Column("changed", 8));
                    }
                }

                await AssertOracleExecuteTransportClosed(channel);
            }, serverVersion: "4.2.0");
            using var connection = new OceanBaseConnection(Configuration(server.Port) + ";Use Oracle Prepare Execute=true");
            try
            {
                await connection.OpenAsync();
                using var command = RefCursorCall(connection);
                await command.ExecuteNonQueryAsync();
                using var cursor = Assert.IsType<OceanBaseRefCursor>(command.Parameters[0].Value);
                var error = await Assert.ThrowsAsync<OceanBaseException>(async () =>
                {
                    using var reader = await cursor.GetDataReaderAsync(1, behavior);
                    while (await reader.ReadAsync())
                    {
                    }
                });
                Assert.False(error.IsExecutionOutcomeUnknown);
                Assert.Equal(ConnectionState.Broken, connection.State);
                await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                connection.Close();
                server.Stop();
            }
        }

        internal static readonly string[] RoutineNames =
        {
            "ROUTINE_CATALOG",
            "ROUTINE_SCHEMA",
            "ROUTINE_NAME",
            "PACKAGE_NAME",
            "OVERLOAD",
            "SUBPROGRAM_ID",
            "ROUTINE_TYPE"
        };
        internal static readonly string[] RoutineParameterNames = RoutineNames.Concat(new[] { "PARAMETER_NAME", "ORDINAL_POSITION", "PARAMETER_MODE", "DATA_TYPE", "DATA_LENGTH", "NUMERIC_PRECISION", "NUMERIC_SCALE", "DATETIME_PRECISION", "TYPE_OWNER", "TYPE_NAME", "TYPE_SUBNAME" }).ToArray();
        internal static byte[][] RoutinePackets(bool parameters, bool mysql, bool binary = false, string? fault = null, bool nativeNumbers = false)
        {
            var names = (string[])(parameters ? RoutineParameterNames : RoutineNames).Clone();
            if (fault == "name")
                names[2] = "WRONG_NAME";
            var packets = new[]
            {
                new[]
                {
                    (byte)names.Length
                }
            }.Concat(names.Select((x, i) => Column(x, nativeNumbers && (i == 5 || i == 8 || i >= 11 && i <= 14) ? (byte)246 : (byte)253))).Append(Eof()).ToList();
            for (var record = 0; record < 2; record++)
            {
                string? [] values =
                {
                    mysql ? "Db目标" : null,
                    mysql ? null : "Owner目标",
                    "Mixed_%'目标",
                    mysql ? null : "Pkg目标",
                    mysql ? null : (record + 2).ToString(),
                    mysql ? null : (record + 7).ToString(),
                    mysql ? record == 0 ? "FUNCTION" : "PROCEDURE" : null
                };
                if (parameters)
                    values = values.Concat(new[] { record == 0 ? null : "value目标", record == 0 ? "0" : "1", record == 0 ? "RETURN" : "INOUT", "NUMBER", "4294967295", "38", "-2", null, null, null, null }).ToArray();
                if (parameters && !mysql && record == 1)
                {
                    values[10] = "PL/SQL RECORD";
                    values[11] = values[12] = values[13] = null;
                    values[15] = "Owner目标";
                    values[16] = "Pkg目标";
                    values[17] = "Record目标";
                }

                if (fault == "fraction")
                    values[5] = "7.1";
                if (fault == "overflow")
                    values[5] = "2147483648";
                using var row = new MemoryStream();
                if (binary)
                {
                    row.WriteByte(0);
                    var nulls = new byte[(names.Length + 9) / 8];
                    for (var i = 0; i < values.Length; i++)
                        if (values[i] == null)
                            nulls[(i + 2) / 8] |= (byte)(1 << ((i + 2) % 8));
                    row.Write(nulls);
                }

                foreach (var value in values)
                {
                    if (value == null)
                    {
                        if (!binary)
                            row.WriteByte(251);
                        continue;
                    }

                    var bytes = Encoding.UTF8.GetBytes(value);
                    row.WriteByte((byte)bytes.Length);
                    row.Write(bytes);
                }

                packets.Add(row.ToArray());
            }

            packets.Add(Eof());
            return packets.ToArray();
        }

        internal static async Task Savepoint(DbTransaction transaction, string operation, string name, bool asynchronous, CancellationToken token = default)
        {
            if (asynchronous)
            {
                if (operation == "save")
                    await transaction.SaveAsync(name, token);
                else if (operation == "rollback")
                    await transaction.RollbackAsync(name, token);
                else
                    await transaction.ReleaseAsync(name, token);
            }
            else
            {
                if (operation == "save")
                    transaction.Save(name);
                else if (operation == "rollback")
                    transaction.Rollback(name);
                else
                    transaction.Release(name);
            }
        }

        internal static byte[] SequentialResponse(byte[] row, bool text, byte[]? terminal = null)
        {
            using var bytes = new MemoryStream();
            var packets = new[]
            {
                new byte[]
                {
                    1
                },
                Column("value", text ? (byte)253 : (byte)252, text ? (ushort)45 : (ushort)63),
                Eof(),
                row,
                terminal ?? Eof()
            };
            for (var i = 0; i < packets.Length; i++)
                bytes.Write(ResponseFrame(packets[i], (byte)(i + 1)));
            return bytes.ToArray();
        }

        internal static byte[] FrameHeader(int length, int sequence) => new byte[]
        {
            (byte)length,
            (byte)(length >> 8),
            (byte)(length >> 16),
            (byte)sequence
        };
        internal static LoopbackServer TimeZoneServer(Func<PacketChannel, Task> exchange, bool deprecated = false) => LoopbackServer.Start(async client =>
        {
            var channel = new PacketChannel(client.GetStream());
            var greeting = (byte[])ProtocolFixture.Load("initial-handshake-oceanbase").Payload.Clone();
            if (deprecated)
                greeting[Array.IndexOf(greeting, (byte)0, 1) + 20] |= 1;
            await channel.WritePacketAsync(greeting);
            await channel.ReadPacketAsync();
            await channel.WritePacketAsync(TimeZoneOk("+00:00"));
            await ServerIdentity.ReplyAsync(channel, deprecated: deprecated);
            channel.BeginCommand();
            await exchange(channel);
        });
        public sealed class ValidationGateStream : MemoryStream
        {
            internal readonly ManualResetEventSlim Entered = new ManualResetEventSlim();
            internal readonly ManualResetEventSlim Continue = new ManualResetEventSlim();
            internal readonly ManualResetEventSlim Released = new ManualResetEventSlim();
            internal ValidationGateStream() : base(new byte[] { 7 })
            {
            }

            public override bool CanRead
            {
                get
                {
                    Entered.Set();
                    if (!Continue.Wait(TimeSpan.FromSeconds(10)))
                        throw new TimeoutException("Parameter validation was not released.");
                    Released.Set();
                    return base.CanRead;
                }
            }

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (disposing)
                {
                    Entered.Dispose();
                    Continue.Dispose();
                    Released.Dispose();
                }
            }
        }

        internal static LoopbackServer CacheServer(bool oracle, Func<PacketChannel, Task> script) => LoopbackServer.Start(async client =>
        {
            var channel = new PacketChannel(client.GetStream());
            await channel.WritePacketAsync(ProtocolFixture.Load("initial-handshake-oceanbase").Payload);
            await channel.ReadPacketAsync();
            await channel.WritePacketAsync(TimeZoneOk("+00:00", status: (byte)(oracle ? 6 : 2)));
            await ServerIdentity.ReplyAsync(channel, oracle: oracle);
            await script(channel);
        });
        internal static async Task TemporaryLobCreateRequest(PacketChannel channel, bool character)
        {
            var request = new ByteCursor(await StatementCommand(channel, 0xa1));
            request.Skip(10);
            Assert.Equal("DECLARE lob_value " + (character ? "CLOB" : "BLOB") + "; BEGIN DBMS_LOB.CREATETEMPORARY(lob_value, FALSE, DBMS_LOB.SESSION); ? := lob_value; END;", Encoding.UTF8.GetString(request.ReadLengthEncodedBytes()));
            Assert.Equal(1u, request.ReadUInt32());
            Assert.Equal(1, request.ReadUInt8());
            Assert.Equal(1, request.ReadUInt8());
            Assert.Equal((ushort)6, request.ReadUInt16());
            request.Skip(16);
            Assert.False(request.HasRemaining);
        }

        internal static async Task TemporaryLobFreeRequest(PacketChannel channel, bool character, byte[] locator)
        {
            var request = new ByteCursor(await StatementCommand(channel, 0xa1));
            request.Skip(10);
            Assert.Equal("DECLARE lob_value " + (character ? "CLOB" : "BLOB") + " := ?; BEGIN DBMS_LOB.FREETEMPORARY(lob_value); ? := '1'; END;", Encoding.UTF8.GetString(request.ReadLengthEncodedBytes()));
            Assert.Equal(2u, request.ReadUInt32());
            Assert.Equal(2, request.ReadUInt8());
            Assert.Equal(1, request.ReadUInt8());
            Assert.Equal(character ? (ushort)211 : (ushort)210, request.ReadUInt16());
            Assert.Equal((ushort)6, request.ReadUInt16());
            Assert.Equal(locator, request.ReadLengthEncodedBytes());
            request.Skip(16);
            Assert.False(request.HasRemaining);
        }

        internal static byte[] Error() => new byte[]
        {
            255,
            40,
            4,
            35,
            52,
            50,
            48,
            48,
            48,
            115,
            101,
            99,
            114,
            101,
            116
        };
        internal static async Task Query(PacketChannel channel, string expected, bool deprecated = false)
        {
            var request = await ReadClientCommand(channel, deprecated);
            Assert.Equal(3, request[0]);
            Assert.Equal(expected, Encoding.UTF8.GetString(request, 1, request.Length - 1));
        }

        internal static byte[] ZonedPayload(sbyte hour = 5, sbyte minute = 30, uint nanos = 123456789, byte scale = 9, string? name = "Asia/Kolkata", string? abbreviation = "IST")
        {
            var timestamp = NanosPayload(nanos, scale);
            var zone = Encoding.UTF8.GetBytes(name ?? "");
            var abbr = Encoding.UTF8.GetBytes(abbreviation ?? "");
            var data = new byte[16 + zone.Length + abbr.Length];
            timestamp.CopyTo(data, 0);
            data[12] = unchecked((byte)hour);
            data[13] = unchecked((byte)minute);
            data[14] = (byte)zone.Length;
            zone.CopyTo(data, 15);
            data[15 + zone.Length] = (byte)abbr.Length;
            abbr.CopyTo(data, 16 + zone.Length);
            return data;
        }

        // Read another packet only to prove the transport was destroyed, without assuming FIN over RST.
        internal static async Task<int> channelStreamRead(PacketChannel channel)
        {
            try
            {
                return (await channel.ReadPacketAsync()).Length;
            }
            catch (ProtocolException)
            {
                return 0;
            }
            catch (IOException)
            {
                return 0;
            }
        }

        internal static Task RunSync(Action action)
        {
            action();
            return Task.CompletedTask;
        }

        internal static async Task TransactionBegin(PacketChannel channel, string level = "READ COMMITTED")
        {
            await Query(channel, "SET SESSION TRANSACTION ISOLATION LEVEL " + level);
            await channel.WritePacketAsync(Ok());
            channel.BeginCommand();
            await Query(channel, "set autocommit = 0");
            await channel.WritePacketAsync(Ok(status: 4));
            channel.BeginCommand();
        }

        internal static async Task TransactionEnd(PacketChannel channel, bool commit)
        {
            await Query(channel, commit ? "COMMIT" : "ROLLBACK");
            await channel.WritePacketAsync(Ok(status: 4));
            channel.BeginCommand();
            await Query(channel, "set autocommit = 1");
            await channel.WritePacketAsync(Ok());
            channel.BeginCommand();
        }

        internal static ResultColumn ValueColumn(byte type, OceanBaseCompatibilityMode mode, byte precision = 10, byte scale = 0, ushort charset = 45, ushort flags = 0) => ResultColumn.Parse(ValueColumnPacket(type, precision, scale, charset, flags), mode);
        internal static byte[] ValueColumnPacket(byte type, byte precision = 10, byte scale = 0, ushort charset = 45, ushort flags = 0)
        {
            var packet = Column("v", type, charset, flags);
            var length = (uint)(precision + ((flags & 32) == 0 ? 1 : 0) + (scale > 0 ? 1 : 0));
            var offset = packet.Length - 10;
            for (var i = 0; i < 4; i++)
                packet[offset + i] = (byte)(length >> (8 * i));
            packet[packet.Length - 3] = scale;
            packet[packet.Length - 2] = precision;
            return packet;
        }

        internal const string WideDecimalText = "123456789012345678901234567890123456789012345.12345678901234567890";
        internal static readonly OceanBaseXid XaId = new OceanBaseXid(-2, new byte[] { 0, 39, 255 }, Array.Empty<byte>());
        internal const string XaIdentity = "0x0027ff,X'',0xfffffffe";
        // A05 remains closed: these fixtures supply only the post-authentication MySQL fact.
        internal static void SetXaMySql(OceanBaseConnection connection)
        {
            var session = connection.GetOpenSession();
            var info = session.Info!;
            typeof(PhysicalSession).GetField("_info", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, new ConnectResult(info.ServerVersion, info.ConnectionId, OceanBaseCompatibilityMode.MySql, info.Capabilities, info.ServerStatus, info.ObCapabilityFlag, info.SessionVariables));
        }

        internal static async Task XaReply(PacketChannel channel, string sql, byte[]? response = null)
        {
            await Query(channel, sql);
            await channel.WritePacketAsync(response ?? Ok(status: 2));
            channel.BeginCommand();
        }

        internal static Task XaStart(OceanBaseXaResource resource, bool async, OceanBaseXaStartMode mode = OceanBaseXaStartMode.New)
        {
            if (async)
                return resource.StartAsync(XaId, mode);
            resource.Start(XaId, mode);
            return Task.CompletedTask;
        }

        internal static Task XaEnd(OceanBaseXaResource resource, bool async, OceanBaseXaEndMode mode = OceanBaseXaEndMode.Success)
        {
            if (async)
                return resource.EndAsync(XaId, mode);
            resource.End(XaId, mode);
            return Task.CompletedTask;
        }

        internal static Task XaCommit(OceanBaseXaResource resource, bool async, bool onePhase = false)
        {
            if (async)
                return resource.CommitAsync(XaId, onePhase);
            resource.Commit(XaId, onePhase);
            return Task.CompletedTask;
        }

        internal static Task XaRollback(OceanBaseXaResource resource, bool async)
        {
            if (async)
                return resource.RollbackAsync(XaId);
            resource.Rollback(XaId);
            return Task.CompletedTask;
        }

        internal static async Task XaRecoveryReply(PacketChannel channel, bool terminate, params byte[][] rows)
        {
            await Query(channel, "XA RECOVER");
            await channel.WritePacketAsync(new byte[] { 4 });
            await channel.WritePacketAsync(Column("formatID", 8));
            await channel.WritePacketAsync(Column("gtrid_length", 3));
            await channel.WritePacketAsync(Column("bqual_length", 3));
            await channel.WritePacketAsync(Column("data", 252, charset: 63, flags: 128));
            await channel.WritePacketAsync(Eof(2));
            foreach (var row in rows)
                await channel.WritePacketAsync(row);
            if (terminate)
            {
                await channel.WritePacketAsync(Eof(2));
                channel.BeginCommand();
            }
        }

        internal static byte[] XaRecoveryRow(string format, string globalLength, string branchLength, byte[] data)
        {
            var result = new System.Collections.Generic.List<byte>();
            foreach (var field in new[]
            {
                Encoding.ASCII.GetBytes(format),
                Encoding.ASCII.GetBytes(globalLength),
                Encoding.ASCII.GetBytes(branchLength),
                data
            }

            )
            {
                result.Add((byte)field.Length);
                result.AddRange(field);
            }

            return result.ToArray();
        }

        internal static ResultColumn YearColumn(OceanBaseCompatibilityMode mode = OceanBaseCompatibilityMode.MySql, uint length = 4, byte scale = 0) => ResultColumn.Parse(SchemaColumn("y", 13, length, scale: scale), mode);
        internal static void UseInternalMySqlFixture(OceanBaseConnection connection)
        {
            // A05 still rejects untrusted MySQL authentication; this isolates post-auth mode behavior.
            var session = connection.GetOpenSession();
            var info = session.Info!;
            typeof(PhysicalSession).GetField("_info", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, new ConnectResult(info.ServerVersion, info.ConnectionId, OceanBaseCompatibilityMode.MySql, info.Capabilities, info.ServerStatus, info.ObCapabilityFlag, info.SessionVariables));
        }

        internal static async Task VerifyZeroDateReader(bool asynchronous, bool binary, byte code, bool sequential)
        {
            var dateOnly = code == 10;
            var normal = dateOnly ? "2024-02-29" : "2024-02-29 01:02:03.123456";
            var partial = dateOnly ? "2024-00-12" : "2024-00-12 01:02:03.123456";
            var zero = dateOnly ? "0000-00-00" : "0000-00-00 00:00:00.000000";
            var normalWire = dateOnly ? new byte[]
            {
                4,
                232,
                7,
                2,
                29
            }

            : new byte[]
            {
                11,
                232,
                7,
                2,
                29,
                1,
                2,
                3,
                64,
                226,
                1,
                0
            };
            var partialWire = (byte[])normalWire.Clone();
            partialWire[3] = 0;
            partialWire[4] = 12;
            var server = Server(async channel =>
            {
                if (binary)
                {
                    await StatementCommand(channel, 22);
                    await Prepared(channel, 109, 0);
                    await StatementCommand(channel, 23);
                }
                else
                    await Query(channel, "mixed");
                await channel.WritePacketAsync(new byte[] { 1 });
                await channel.WritePacketAsync(ValueColumnPacket(code, scale: dateOnly ? (byte)0 : (byte)6));
                await channel.WritePacketAsync(Eof());
                var texts = new[]
                {
                    normal,
                    partial,
                    zero
                };
                var binaries = new[]
                {
                    normalWire,
                    partialWire,
                    new byte[]
                    {
                        0
                    }
                };
                for (var i = 0; i < texts.Length; i++)
                {
                    var field = binary ? binaries[i] : WithLength(Encoding.UTF8.GetBytes(texts[i]));
                    if (binary)
                    {
                        var row = new byte[field.Length + 2];
                        field.CopyTo(row, 2);
                        field = row;
                    }

                    await channel.WritePacketAsync(field);
                }

                await channel.WritePacketAsync(binary ? new byte[] { 0, 4 } : new byte[] { 251 });
                await channel.WritePacketAsync(Eof());
                if (binary)
                    await StatementCommand(channel, 25);
                await StatementCommand(channel, 22);
                await Prepared(channel, 110, 1);
                var execute = await StatementCommand(channel, 23);
                Assert.Equal(new byte[] { 0, 1, dateOnly ? (byte)10 : (byte)12, 0, 0 }, execute.AsSpan(10).ToArray());
                await channel.WritePacketAsync(Ok(1));
                await StatementCommand(channel, 25);
            });
            using var connection = new OceanBaseConnection(Configuration(server.Port));
            try
            {
                await connection.OpenAsync();
                UseInternalMySqlFixture(connection);
                object zeroValue;
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "mixed";
                    if (binary)
                    {
                        if (asynchronous)
                            await command.PrepareAsync();
                        else
                            command.Prepare();
                    }

                    using var reader = asynchronous ? await command.ExecuteReaderAsync(sequential ? CommandBehavior.SequentialAccess : CommandBehavior.Default) : command.ExecuteReader(sequential ? CommandBehavior.SequentialAccess : CommandBehavior.Default);
                    var providerType = dateOnly ? typeof(OceanBaseDate) : typeof(OceanBaseDateTime);
                    Assert.Equal(typeof(DateTime), reader.GetFieldType(0));
                    Assert.Equal(providerType, reader.GetProviderSpecificFieldType(0));
                    Assert.Equal(providerType, Assert.Single(reader.GetColumnSchema())["ProviderSpecificDataType"]);
                    Assert.Equal(providerType, reader.GetSchemaTable()!.Rows[0]["ProviderSpecificDataType"]);
                    Assert.True(asynchronous ? await reader.ReadAsync() : reader.Read());
                    Assert.IsType<DateTime>(reader.GetValue(0));
                    Assert.IsType(providerType, reader.GetProviderSpecificValue(0));
                    Assert.True(asynchronous ? await reader.ReadAsync() : reader.Read());
                    Assert.False(reader.IsDBNull(0));
                    Assert.Throws<InvalidCastException>(() => reader.GetValue(0));
                    Assert.Throws<InvalidCastException>(() => reader.GetDateTime(0));
                    Assert.IsType(providerType, reader.GetProviderSpecificValue(0));
                    Assert.True(asynchronous ? await reader.ReadAsync() : reader.Read());
                    zeroValue = reader.GetProviderSpecificValue(0);
                    if (dateOnly)
                        Assert.Equal(default(OceanBaseDate), reader.GetFieldValue<OceanBaseDate>(0));
                    else
                        Assert.Equal(new OceanBaseDateTime(default(OceanBaseDate)), await reader.GetFieldValueAsync<OceanBaseDateTime>(0));
                    var values = new object[1];
                    Assert.Equal(1, reader.GetProviderSpecificValues(values));
                    Assert.Equal(zeroValue, values[0]);
                    Assert.Throws<InvalidCastException>(() => reader.GetFieldValue<DateTime>(0));
                    Assert.Throws<InvalidCastException>(() => reader.GetValues(values));
                    Assert.True(asynchronous ? await reader.ReadAsync() : reader.Read());
                    Assert.True(reader.IsDBNull(0));
                    Assert.Equal(DBNull.Value, reader.GetProviderSpecificValue(0));
                    Assert.Equal(DBNull.Value, reader.GetValue(0));
                    Assert.Equal(providerType, reader.GetProviderSpecificFieldType(0));
                    Assert.Equal(typeof(DateTime), reader.GetFieldType(0));
                    Assert.False(asynchronous ? await reader.ReadAsync() : reader.Read());
                }

                using var insert = connection.CreateCommand();
                insert.CommandText = "select :t";
                insert.Parameters.Add(new OceanBaseParameter { ParameterName = "t", Value = zeroValue });
                Assert.Equal(1, asynchronous ? await insert.ExecuteNonQueryAsync() : insert.ExecuteNonQuery());
            }
            finally
            {
                connection.Close();
                server.Stop();
            }

            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal static async Task<byte[]> ReadClientCommand(PacketChannel channel, bool deprecated = false)
        {
            var request = await channel.ReadPacketAsync();
            while (request[0] == 3)
            {
                var sql = Encoding.UTF8.GetString(request, 1, request.Length - 1);
                if (sql == SessionTimeZoneSql)
                    await TimeZoneReply(channel, deprecated: deprecated);
                else if (sql == NationalCharacterSetSql)
                    await NationalCharacterSetReply(channel, deprecated: deprecated);
                else
                    break;
                channel.BeginCommand();
                request = await channel.ReadPacketAsync();
            }

            return request;
        }

        internal const string SessionTimeZoneSql = "SELECT SESSIONTIMEZONE FROM DUAL";
        internal static async Task TimeZoneReply(PacketChannel channel, string zone = "+00:00", bool deprecated = false)
        {
            await channel.WritePacketAsync(new byte[] { 1 });
            await channel.WritePacketAsync(Column("SESSIONTIMEZONE", 253));
            if (!deprecated)
                await channel.WritePacketAsync(Eof());
            await channel.WritePacketAsync(WithLength(Encoding.UTF8.GetBytes(zone)));
            await channel.WritePacketAsync(deprecated ? TimeZoneOk(null, 254) : Eof());
        }

        internal static Socket RefusedEndpoint()
        {
            return FastRefused.Bind();
        }

        internal static int PortOf(Socket socket) => ((IPEndPoint)socket.LocalEndPoint!).Port;
        internal static TcpListener UnusedFallback()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return listener;
        }

        internal const string NationalCharacterSetSql = "SELECT @@NCHARACTER_SET_CONNECTION, @@CHARACTER_SET_RESULTS, @@CHARACTER_SET_CONNECTION FROM DUAL";
        internal static async Task NationalCharacterSetReply(PacketChannel channel, string? national = "utf8mb4", string? results = "utf8mb4", string? connection = "utf8mb4", bool deprecated = false)
        {
            await channel.WritePacketAsync(new byte[] { 3 });
            for (var i = 0; i < 3; i++)
                await channel.WritePacketAsync(Column("charset", 253));
            if (!deprecated)
                await channel.WritePacketAsync(Eof());
            var bytes = new System.Collections.Generic.List<byte>();
            foreach (var name in new[]
            {
                national,
                results,
                connection
            }

            )
                bytes.AddRange(name == null ? new byte[] { 251 } : WithLength(Encoding.UTF8.GetBytes(name)));
            await channel.WritePacketAsync(bytes.ToArray());
            await channel.WritePacketAsync(deprecated ? TimeZoneOk(null, 254) : Eof());
        }

        internal static byte[] SessionVariablesOk(System.Collections.Generic.Dictionary<string, string> values, byte header = 0, byte status = 6)
        {
            using var state = new MemoryStream();
            foreach (var pair in values)
            {
                var name = Encoding.UTF8.GetBytes(pair.Key);
                var value = Encoding.UTF8.GetBytes(pair.Value);
                state.WriteByte(0);
                state.WriteByte((byte)(2 + name.Length + value.Length));
                state.WriteByte((byte)name.Length);
                state.Write(name);
                state.WriteByte((byte)value.Length);
                state.Write(value);
            }

            using var stream = new MemoryStream();
            stream.Write(new byte[] { header, 0, 0, status, 64, 0, 0, 0 });
            stream.Write(WithLength(state.ToArray()));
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

            return SessionVariablesOk(new NationalCharacterSet("utf8mb4", "utf8mb4", "utf8mb4").Variables(zone), header, status);
        }

        internal static string Configuration(int port) => $"Server=127.0.0.1;Port={port};User ID=u;Password=secret;TLS Mode=Disabled;Connection Timeout=5";
        internal static LoopbackServer Server(Func<PacketChannel, Task> exchange, bool deprecateEof = false, bool reportTimeZone = true, string nationalCharacterSet = "utf8mb4", bool lobLocators = false, string serverVersion = "4.4.2.2", bool multiStatements = false, bool oracle = true) => LoopbackServer.Start(async client =>
        {
            var channel = new PacketChannel(client.GetStream());
            var greeting = (byte[])ProtocolFixture.Load("initial-handshake-oceanbase").Payload.Clone();
            if (deprecateEof)
                greeting[Array.IndexOf(greeting, (byte)0, 1) + 20] |= 1;
            if (lobLocators)
                greeting[Array.IndexOf(greeting, (byte)0, 1) + 20] |= 32;
            if (multiStatements)
                greeting[41] |= 1;
            if (multiStatements)
                Assert.True(InitialHandshakePacket.Parse(greeting).Capabilities.HasFlag(CapabilityFlags.ClientMultiStatements));
            await channel.WritePacketAsync(greeting);
            var authentication = await channel.ReadPacketAsync();
            if (deprecateEof)
                Assert.Equal(1, authentication[3] & 1);
            if (multiStatements)
                Assert.Equal(1, authentication[2] & 1);
            await channel.WritePacketAsync(oracle ? reportTimeZone ? SessionVariablesOk(new NationalCharacterSet(nationalCharacterSet, "utf8mb4", "utf8mb4").Variables("+00:00")) : Ok() : Ok(status: 2));
            await ServerIdentity.ReplyAsync(channel, oracle: oracle, version: serverVersion, deprecated: deprecateEof);
            await exchange(channel);
        });
        internal static byte[] Ok(byte affected = 0, byte status = 6) => new byte[]
        {
            0,
            affected,
            0,
            status,
            0,
            0,
            0
        };
        internal static byte[] Eof(byte status = 6) => new byte[]
        {
            254,
            0,
            0,
            status,
            0
        };
        internal static byte[] Column(string name, byte type = 9, ushort charset = 45, ushort flags = 0)
        {
            using var bytes = new MemoryStream();
            foreach (var value in new[]
            {
                "def",
                "",
                "",
                "",
                name,
                name
            }

            )
            {
                var encoded = Encoding.UTF8.GetBytes(value);
                bytes.WriteByte((byte)encoded.Length);
                bytes.Write(encoded, 0, encoded.Length);
            }

            bytes.Write(new byte[] { 12, (byte)charset, (byte)(charset >> 8), 255, 0, 0, 0, type, (byte)flags, (byte)(flags >> 8), 0, 0, 0 }, 0, 13);
            return bytes.ToArray();
        }

        public sealed class AddressResolver : IOceanBaseAddressResolver, IDisposable
        {
            internal Func<CancellationToken, string> Sync = _ => throw new InvalidOperationException("Wrong resolver method.");
            internal Func<CancellationToken, Task<string>> Async = _ => throw new InvalidOperationException("Wrong resolver method.");
            internal int Calls;
            internal int DisposeCount;
            public void Dispose() => DisposeCount++;
            public string Resolve(CancellationToken token)
            {
                Interlocked.Increment(ref Calls);
                return Sync(token);
            }

            public Task<string> ResolveAsync(CancellationToken token)
            {
                Interlocked.Increment(ref Calls);
                return Async(token);
            }

            internal static AddressResolver Returning(string addresses) => new AddressResolver
            {
                Sync = _ => addresses,
                Async = _ => Task.FromResult(addresses)
            };
        }

        internal static byte[] WithLength(byte[] value)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            var length = value.Length;
            if (length < 251)
                writer.Write((byte)length);
            else if (length <= ushort.MaxValue)
            {
                writer.Write((byte)252);
                writer.Write((ushort)length);
            }
            else if (length <= 0xFFFFFF)
            {
                writer.Write((byte)253);
                writer.Write((byte)length);
                writer.Write((byte)(length >> 8));
                writer.Write((byte)(length >> 16));
            }
            else
            {
                writer.Write((byte)254);
                writer.Write((ulong)length);
            }

            writer.Write(value);
            return stream.ToArray();
        }
    }
}
