using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using OceanBaseConnector.Internal.Protocol;
using OceanBaseConnector.UnitTests.TestInfrastructure;
using Xunit;

namespace OceanBaseConnector.UnitTests
{
    [Trait("Category", "Slow")] public sealed class TextCommandTests_MySqlProcedureTests: TextCommandTests { 
        [Theory]
        [InlineData("CREATE PROCEDURE p() BEGIN SELECT 1; SELECT 2; END")]
        [InlineData("# comment\nCREATE /* comment */ FUNCTION f() RETURNS INT BEGIN RETURN 1; END")]
        [InlineData("CREATE TRIGGER t BEFORE INSERT ON tab FOR EACH ROW BEGIN SET @n=1; END")]
        [InlineData("CREATE DEFINER = CURRENT_USER PROCEDURE p() BEGIN SELECT 1; END")]
        [InlineData("CREATE DEFINER=CURRENT_USER() FUNCTION f() RETURNS INT BEGIN RETURN 1; END")]
        [InlineData("CREATE DEFINER='u''name'@`host` PROCEDURE p() BEGIN SELECT 1; END")]
        [InlineData("CREATE DEFINER='u\\'name'@'host' PROCEDURE p() BEGIN SELECT 1; END")]
        public async Task MySqlRoutineDefinitionUsesServerStatementGrammar(string sql)
        {
            var server = MySqlProcedureServer(async channel =>
            {
                await Query(channel, sql); await channel.WritePacketAsync(Ok(status: 2));
            });
            using var connection = new OceanBaseConnection(Configuration(server.Port));
            try
            {
                await connection.OpenAsync(); using var command = connection.CreateCommand(); command.CommandText = sql;
                Assert.Equal(0, await command.ExecuteNonQueryAsync());
            }
            finally { connection.Close(); server.Stop(); }
            await server.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Theory]
        [MemberData(nameof(MySqlProcedureCases))]
        public Task MySqlProcedureStreamsResultsAndPublishesOutputsOnlyAfterPrivateSelectCompletes(bool async, bool deprecated, bool sequential, bool close)
            => MySqlProcedureResultsCore(async, deprecated, sequential, close);
}
}
