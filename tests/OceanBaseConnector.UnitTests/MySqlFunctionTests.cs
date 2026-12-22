using System;
using System.Data;
using System.Text;
using System.Threading.Tasks;
using OceanBaseConnector.Internal.Protocol;
using Xunit;

namespace OceanBaseConnector.UnitTests
{
    [Trait("Category", "Slow")] public sealed class TextCommandTests_MySqlFunctionTests: TextCommandTests {         [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public Task MySqlFunctionReturnValueUsesSetAndPublishesAfterPrivateSelect(bool asynchronous)
            => MySqlFunctionReturnValueCore(asynchronous);
}
}
