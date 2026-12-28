using System;
using System.IO;
using System.IO.Compression;

namespace OceanBaseConnector.Internal.Protocol
{
    internal static class ZlibBlock
    {
        private const int HeaderSize = 2;
        private const int ChecksumSize = 4;

        internal static ArraySegment<byte> Compress(byte[] data, int count)
        {
            if (count < 100) return new ArraySegment<byte>(data, 0, count);
            using var output = new MemoryStream(count);
            output.WriteByte(0x78);
            output.WriteByte(0x9C);
            using (var deflater = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                deflater.Write(data, 0, count);
            }
            var checksum = Adler32(data, 0, count);
            output.WriteByte((byte)(checksum >> 24));
            output.WriteByte((byte)(checksum >> 16));
            output.WriteByte((byte)(checksum >> 8));
            output.WriteByte((byte)checksum);
            if (output.Length >= count) return new ArraySegment<byte>(data, 0, count);
            return new ArraySegment<byte>(output.GetBuffer(), 0, (int)output.Length);
        }

        internal static byte[] Decompress(byte[] data, int expectedLength)
        {
            if (expectedLength <= 0 || expectedLength > PacketChannel.MaxFramePayload)
                throw new ProtocolException("Invalid decompressed block length.");
            if (data.Length < HeaderSize + ChecksumSize)
                throw new ProtocolException("Invalid zlib compressed block.");
            var cmf = data[0];
            var flg = data[1];
            if ((cmf & 0x0F) != 8 || (cmf >> 4) > 7 || ((cmf << 8) + flg) % 31 != 0 || (flg & 0x20) != 0)
                throw new ProtocolException("Invalid zlib compressed block header.");
            try
            {
                var output = new byte[expectedLength];
                using (var input = new MemoryStream(data, HeaderSize, data.Length - HeaderSize - ChecksumSize, writable: false))
                using (var inflater = new DeflateStream(input, CompressionMode.Decompress))
                {
                    var size = 0;
                    while (size < output.Length)
                    {
                        var read = inflater.Read(output, size, output.Length - size);
                        if (read == 0) break;
                        size += read;
                    }
                    // ponytail: DeflateStream treats EOF as the end of DEFLATE and ignores trailing
                    // bytes, matching MySqlConnector/MySql.Data. Strict BFINAL/trailing rejection
                    // would need a dedicated DEFLATE validator.
                    if (size != expectedLength || inflater.Read(new byte[1], 0, 1) != 0)
                        throw new ProtocolException("Compressed block length or output is invalid.");
                }
                var checksum = Adler32(output, 0, output.Length);
                var offset = data.Length - ChecksumSize;
                if (data[offset] != (byte)(checksum >> 24) ||
                    data[offset + 1] != (byte)(checksum >> 16) ||
                    data[offset + 2] != (byte)(checksum >> 8) ||
                    data[offset + 3] != (byte)checksum)
                    throw new ProtocolException("Invalid zlib compressed block checksum.");
                return output;
            }
            catch (InvalidDataException error)
            {
                throw new ProtocolException("Invalid zlib compressed block.", error);
            }
        }

        private static uint Adler32(byte[] data, int offset, int count)
        {
            const uint modulus = 65521;
            uint first = 1;
            uint second = 0;
            var end = offset + count;
            for (var i = offset; i < end; i++)
            {
                first += data[i];
                if (first >= modulus) first -= modulus;
                second += first;
                if (second >= modulus) second -= modulus;
            }
            return (second << 16) | first;
        }
    }
}
