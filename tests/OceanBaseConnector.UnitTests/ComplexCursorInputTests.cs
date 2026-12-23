using System;
using OceanBaseConnector.Internal.Protocol;
using OceanBaseConnector.Internal.Values;
using Xunit;

namespace OceanBaseConnector.UnitTests;

public sealed class ComplexCursorInputTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ComplexCursorMemberInputIsRejectedBeforeEncoding(bool nullCursor)
    {
        var layout = new ComplexType(false,
            new ComplexType(163),
            new ComplexType(0));
        var values = new object?[] { nullCursor ? null : new object(), 7 };

        var error = Assert.Throws<NotSupportedException>(
            () => ComplexValueCodec.EncodeParameter(layout, values, OceanBaseCompatibilityMode.Oracle, validateOnly: true));

        Assert.Contains("result-only", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PreparedParametersRejectNamedComplexCursorInputType()
    {
        var type = new OceanBaseComplexType(null, "OWNER", "CURSOR_TYPE", false,
            new[]
            {
                new OceanBaseComplexMember("C", null, "REF CURSOR", null, new ComplexType(163)),
                new OceanBaseComplexMember("N", null, "NUMBER", null, new ComplexType(0))
            });
        var parameter = new OceanBaseParameter
        {
            ParameterName = "p",
            ComplexType = type,
            Value = new OceanBaseComplexValue(type, new object?[] { null, 7 })
        };

        var error = Assert.Throws<NotSupportedException>(
            () => PreparedParameters.Encode(new[] { parameter }, OceanBaseCompatibilityMode.Oracle, validateOnly: true));

        Assert.Contains("result-only", error.Message, StringComparison.Ordinal);
    }
}
