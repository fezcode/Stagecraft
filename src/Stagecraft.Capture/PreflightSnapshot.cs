using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Stagecraft.Capture;

/// <summary>
/// Writes a single <see cref="RawBgraFrame"/> as a standard 32-bit RGBA PNG file (<c>preflight.png</c>)
/// for privacy preflight inspection (spec 00 §6.1, spec 02 §5.6).
/// </summary>
public static class PreflightSnapshot
{
    static readonly byte[] PngSignature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
    static readonly uint[] CrcTable = BuildCrcTable();

    public static void SavePng(RawBgraFrame frame, string filePath)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var fs = File.Create(filePath);
        WritePng(frame, fs);
    }

    public static void WritePng(RawBgraFrame frame, Stream output)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(output);

        output.Write(PngSignature);

        // 1. IHDR chunk (width, height, bitDepth=8, colorType=6 RGBA, compression=0, filter=0, interlace=0)
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[0..4], (uint)frame.Width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[4..8], (uint)frame.Height);
        ihdr[8] = 8; // 8 bits per channel
        ihdr[9] = 6; // RGBA
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(output, "IHDR"u8, ihdr);

        // 2. IDAT chunk (zlib-compressed scanlines with filter byte 0 per row, converting BGRA -> RGBA)
        using var idatBuffer = new MemoryStream();
        using (var zlib = new ZLibStream(idatBuffer, CompressionLevel.Fastest, leaveOpen: true))
        {
            var rowStride = 1 + frame.Width * 4;
            var rowBytes = new byte[rowStride];
            rowBytes[0] = 0; // filter type 0 (None)

            for (var y = 0; y < frame.Height; y++)
            {
                var srcRow = y * frame.Width * 4;
                for (var x = 0; x < frame.Width; x++)
                {
                    var srcIdx = srcRow + x * 4;
                    var dstIdx = 1 + x * 4;
                    rowBytes[dstIdx] = frame.Pixels[srcIdx + 2];     // R
                    rowBytes[dstIdx + 1] = frame.Pixels[srcIdx + 1]; // G
                    rowBytes[dstIdx + 2] = frame.Pixels[srcIdx];     // B
                    rowBytes[dstIdx + 3] = frame.Pixels[srcIdx + 3]; // A
                }
                zlib.Write(rowBytes, 0, rowStride);
            }
        }

        WriteChunk(output, "IDAT"u8, idatBuffer.GetBuffer().AsSpan(0, (int)idatBuffer.Length));

        // 3. IEND chunk
        WriteChunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
        output.Flush();
    }

    static void WriteChunk(Stream output, ReadOnlySpan<byte> typeAscii, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBytes, (uint)data.Length);
        output.Write(lenBytes);
        output.Write(typeAscii);
        if (!data.IsEmpty)
        {
            output.Write(data);
        }

        var crc = ComputeCrc32(typeAscii, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    static uint ComputeCrc32(ReadOnlySpan<byte> typeAscii, ReadOnlySpan<byte> data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in typeAscii)
        {
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        }
        foreach (var b in data)
        {
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        }
        return c ^ 0xFFFFFFFFu;
    }

    static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            table[n] = c;
        }
        return table;
    }
}
