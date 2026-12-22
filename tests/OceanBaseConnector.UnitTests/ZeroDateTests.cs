using System;
using System.Data;
using System.Data.Common;
using System.Reflection;
using System.Threading.Tasks;
using OceanBaseConnector.Internal.Session;
using System.Text;
using OceanBaseConnector.Internal.Protocol;
using Xunit;

namespace OceanBaseConnector.UnitTests
{
    [Trait("Category", "Slow")] public sealed class TextCommandTests_ZeroDateTests: TextCommandTests {         [Theory]
        [InlineData(10, "OceanBaseDate")]
        [InlineData(12, "OceanBaseDateTime")]
        [InlineData(7, "OceanBaseDateTime")]
        public void ZeroDateProviderMetadataIsStableForEveryRowAndNull(byte code, string name)
        {
            var column = ValueColumn(code, OceanBaseCompatibilityMode.MySql);
            Assert.Equal(typeof(DateTime), column.FieldType);
            Assert.Equal("OceanBaseConnector." + name, column.ProviderSpecificFieldType.FullName);
            Assert.Equal(column.ProviderSpecificFieldType, new ResultDbColumn(column, 0)["ProviderSpecificDataType"]);
            Assert.Equal(DBNull.Value, column.Decode(null));
            Assert.Equal(DBNull.Value, column.DecodeBinary(null));
        }

        [Theory]
        [InlineData("OceanBaseDate")]
        [InlineData("OceanBaseDateTime")]
        public void ZeroDatePublicValuesHaveSharedTargetIdentity(string name)
            => Assert.NotNull(typeof(OceanBaseConnection).Assembly.GetType("OceanBaseConnector." + name));

        [Theory]
        [InlineData(10, "0000-00-00")]
        [InlineData(10, "2024-00-12")]
        [InlineData(12, "2024-02-00 01:02:03")]
        [InlineData(7, "0000-00-00 00:00:00")]
        public void ZeroDateStandardAccessThrowsConversionException(byte code, string text)
            => Assert.Throws<InvalidCastException>(() => ValueColumn(code, OceanBaseCompatibilityMode.MySql).Decode(Encoding.UTF8.GetBytes(text)));

        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(2024, 0, 12)]
        [InlineData(2024, 2, 0)]
        [InlineData(0, 2, 29)]
        [InlineData(2024, 2, 29)]
        public void ZeroDateValuesRetainAllComponentsWithoutNormalization(int year, int month, int day)
        {
            var date = new OceanBaseDate(year, month, day);
            Assert.Equal(year, date.Year); Assert.Equal(month, date.Month); Assert.Equal(day, date.Day);
            Assert.Equal($"{year:D4}-{month:D2}-{day:D2}", date.ToString());
            var valid = year != 0 && month != 0 && day != 0;
            Assert.Equal(valid, date.IsValidDate);
            var value = new OceanBaseDateTime(date, 23, 59, 58, 123456);
            Assert.Equal(valid, value.IsValidDateTime);
            Assert.Equal(date + " 23:59:58.123456", value.ToString());
            if (valid)
            {
                Assert.Equal(DateTimeKind.Unspecified, value.ToDateTime().Kind);
                Assert.Equal(new DateTime(year, month, day, 23, 59, 58).AddTicks(1234560), value.ToDateTime());
                Assert.Equal(date, new OceanBaseDate(date.ToDateTime()));
                Assert.Equal(value, new OceanBaseDateTime(value.ToDateTime()));
            }
            else { Assert.Throws<InvalidCastException>(() => date.ToDateTime()); Assert.Throws<InvalidCastException>(() => value.ToDateTime()); }
            Assert.False(default(OceanBaseDate).IsValidDate); Assert.False(default(OceanBaseDateTime).IsValidDateTime);
        }

        [Fact]
        public void ZeroDateValuesRejectInvalidComponentsZonesAndPrecisionLoss()
        {
            foreach (var tuple in new[] { (-1, 1, 1), (10000, 1, 1), (2024, -1, 1), (2024, 13, 1), (2024, 1, -1), (2024, 0, 32), (2023, 2, 29), (2024, 2, 30), (0, 2, 30) })
                Assert.ThrowsAny<ArgumentException>(() => new OceanBaseDate(tuple.Item1, tuple.Item2, tuple.Item3));
            Assert.Throws<ArgumentOutOfRangeException>(() => new OceanBaseDateTime(default, hour: 24));
            Assert.Throws<ArgumentOutOfRangeException>(() => new OceanBaseDateTime(default, minute: 60));
            Assert.Throws<ArgumentOutOfRangeException>(() => new OceanBaseDateTime(default, second: 60));
            Assert.Throws<ArgumentOutOfRangeException>(() => new OceanBaseDateTime(default, microsecond: 1000000));
            Assert.Throws<ArgumentOutOfRangeException>(() => new OceanBaseDateTime(default, scale: 7));
            Assert.Throws<ArgumentException>(() => new OceanBaseDateTime(default, microsecond: 1, scale: 5));
            Assert.Throws<ArgumentException>(() => new OceanBaseDate(new DateTime(2024, 1, 1, 1, 0, 0)));
            foreach (var kind in new[] { DateTimeKind.Local, DateTimeKind.Utc })
            {
                var zoned = DateTime.SpecifyKind(new DateTime(2024, 1, 1), kind);
                Assert.Throws<ArgumentException>(() => new OceanBaseDate(zoned));
                Assert.Throws<ArgumentException>(() => new OceanBaseDateTime(zoned));
            }
            Assert.Throws<ArgumentException>(() => new OceanBaseDateTime(new DateTime(2024, 1, 1).AddTicks(1)));
        }

        [Theory]
        [InlineData(10, "0000-00-00", new byte[] { 0 }, 0)]
        [InlineData(10, "2024-00-12", new byte[] { 4, 232, 7, 0, 12 }, 0)]
        [InlineData(10, "0000-02-29", new byte[] { 4, 0, 0, 2, 29 }, 0)]
        [InlineData(10, "2024-02-29", new byte[] { 4, 232, 7, 2, 29 }, 0)]
        [InlineData(12, "0000-00-00 00:00:00", new byte[] { 0 }, 6)]
        [InlineData(12, "0000-00-00 01:02:03.123456", new byte[] { 11, 0, 0, 0, 0, 1, 2, 3, 64, 226, 1, 0 }, 6)]
        [InlineData(12, "2024-02-00 01:02:03", new byte[] { 7, 232, 7, 2, 0, 1, 2, 3 }, 3)]
        [InlineData(12, "2024-02-29 01:02:03.123", new byte[] { 11, 232, 7, 2, 29, 1, 2, 3, 120, 224, 1, 0 }, 3)]
        [InlineData(12, "2024-02-29 01:02:03.123", new byte[] { 11, 232, 7, 2, 29, 1, 2, 3, 120, 224, 1, 0 }, 6)]
        [InlineData(7, "0000-00-00 00:00:00", new byte[] { 0 }, 0)]
        public void ZeroDateCodecAndParameterWriteBackKeepExactFields(byte code, string text, byte[] wire, byte scale)
        {
            var column = ValueColumn(code, OceanBaseCompatibilityMode.MySql, scale: scale);
            var a = column.DecodeProviderDate(Encoding.ASCII.GetBytes(text), false);
            var b = column.DecodeProviderDate(column.ReadBinaryField(new ByteCursor(wire)), true);
            Assert.Equal(a, b);
            if (code != 10) Assert.Equal(scale, ((OceanBaseDateTime)a).Scale);
            var parameter = new OceanBaseParameter { Value = a };
            Assert.Equal(code == 10 ? DbType.Date : DbType.DateTime, parameter.DbType);
            var encoded = PreparedParameters.Encode(new[] { parameter });
            Assert.Equal(new byte[] { 0, 1, code == 10 ? (byte)10 : (byte)12, 0 }, encoded.AsSpan(0, 4).ToArray());
            Assert.Equal(wire, encoded.AsSpan(4).ToArray());
            Assert.Throws<ArgumentException>(() => PreparedParameters.Encode(new[] { parameter }, OceanBaseCompatibilityMode.Oracle));
            parameter.DbType = code == 10 ? DbType.DateTime : DbType.Date;
            Assert.Throws<ArgumentException>(() => PreparedParameters.Encode(new[] { parameter }));
        }

        [Theory]
        [InlineData(10, "2023-02-29")]
        [InlineData(10, "2024-02-29 ")]
        [InlineData(10, "2024-02-29T00:00:00Z")]
        [InlineData(10, "0000-13-00")]
        [InlineData(12, "0000-00-00 24:00:00")]
        [InlineData(12, "0000-00-00 00:00:00.")]
        [InlineData(12, "0000-00-00 00:00:00.1234567")]
        [InlineData(12, "0000-00-00 00:00:00.123456 ")]
        [InlineData(12, "0000-00-00T00:00:00")]
        [InlineData(12, "0000-00-00 00:00:00Z")]
        public void ZeroDateMalformedTextIsNeverTreatedAsNull(byte code, string text)
        {
            var column = ValueColumn(code, OceanBaseCompatibilityMode.MySql, scale: code == 10 ? (byte)0 : (byte)6);
            Assert.ThrowsAny<FormatException>(() => column.DecodeProviderDate(Encoding.UTF8.GetBytes(text), false));
        }

        [Fact]
        public void ZeroDateMetadataAndFractionsCannotBeTruncated()
        {
            Assert.Throws<NotSupportedException>(() => ValueColumn(10, OceanBaseCompatibilityMode.MySql, scale: 1).Decode(null));
            var column = ValueColumn(12, OceanBaseCompatibilityMode.MySql, scale: 3);
            Assert.Throws<FormatException>(() => column.DecodeProviderDate(Encoding.ASCII.GetBytes("2024-01-01 00:00:00.1234"), false));
            Assert.Throws<FormatException>(() => column.DecodeProviderDate(new byte[] { 232, 7, 1, 1, 0, 0, 0, 1, 0, 0, 0 }, true));
            Assert.Throws<ProtocolException>(() => column.DecodeProviderDate(new byte[] { 232, 7, 1 }, true));
            Assert.Throws<ProtocolException>(() => ValueColumn(10, OceanBaseCompatibilityMode.MySql).DecodeProviderDate(new byte[7], true));
            var parameter = new OceanBaseParameter { Value = new OceanBaseDateTime(default, microsecond: 1), Scale = 3 };
            Assert.Throws<ArgumentException>(() => PreparedParameters.Encode(new[] { parameter }));
            parameter.Value = default(OceanBaseDateTime); parameter.Scale = 7;
            Assert.Throws<NotSupportedException>(() => PreparedParameters.Encode(new[] { parameter }));
        }

        [Theory]
        [InlineData(false, false, 10)]
        [InlineData(true, false, 10)]
        [InlineData(false, true, 10)]
        [InlineData(true, true, 10)]
        [InlineData(false, false, 12)]
        [InlineData(true, false, 12)]
        [InlineData(false, true, 12)]
        [InlineData(true, true, 12)]
        [InlineData(false, false, 7)]
        [InlineData(true, false, 7)]
        [InlineData(false, true, 7)]
        [InlineData(true, true, 7)]
        public async Task ZeroDateInternalMySqlReaderKeepsMixedRowsAndWriteBack(bool asynchronous, bool binary, byte code)
            => await VerifyZeroDateReader(asynchronous, binary, code, false);

        [Theory]
        [InlineData(false, false, 10)]
        [InlineData(true, false, 10)]
        [InlineData(false, true, 10)]
        [InlineData(true, true, 10)]
        [InlineData(false, false, 12)]
        [InlineData(true, false, 12)]
        [InlineData(false, true, 12)]
        [InlineData(true, true, 12)]
        [InlineData(false, false, 7)]
        [InlineData(true, false, 7)]
        [InlineData(false, true, 7)]
        [InlineData(true, true, 7)]
        public async Task SequentialZeroDateReaderKeepsProviderValuesAndExactWriteBack(bool asynchronous, bool binary, byte code)
            => await VerifyZeroDateReader(asynchronous, binary, code, true);

        [Fact]
        public void ZeroDateBinaryRangesAndBoundaryDatesStayExact()
        {
            var column = ValueColumn(12, OceanBaseCompatibilityMode.MySql, scale: 6);
            foreach (var wire in new[] { new byte[] { 255, 255, 1, 1 }, new byte[] { 232, 7, 2, 30 }, new byte[] { 232, 7, 1, 1, 24, 0, 0 } })
                Assert.Throws<FormatException>(() => column.DecodeProviderDate(wire, true));
            Assert.Throws<ProtocolException>(() => column.DecodeProviderDate(new byte[] { 232, 7, 1, 1, 0, 0, 0, 255, 255, 255, 255 }, true));
            Assert.Throws<FormatException>(() => column.DecodeProviderDate(new byte[] { 255 }, false));
            var minimum = new OceanBaseDateTime(DateTime.MinValue);
            Assert.True(minimum.IsValidDateTime); Assert.Equal(DateTime.MinValue, minimum.ToDateTime());
            var maximum = new OceanBaseDateTime(DateTime.MaxValue.AddTicks(-9));
            Assert.Equal(DateTime.MaxValue.Ticks - 9, maximum.ToDateTime().Ticks);
            Assert.Equal("9999-12-31 23:59:59.999999", maximum.ToString());
            Assert.Equal("0000-00-00 00:00:00", default(OceanBaseDateTime).ToString());
        }
}
}
