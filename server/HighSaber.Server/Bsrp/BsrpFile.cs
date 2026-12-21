using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace HighSaber.Server.Bsrp;

public sealed class BsrpException(string message) : Exception(message);

/// <summary>Beat Saber Replay Plus: a list of named, checksummed sections. Layout in docs/BSRP.md.</summary>
public sealed class BsrpFile
{
    public const string Info = "INFO", Bsor = "BSOR", Environment = "ENVR", Lights = "LGHT", MapObjects = "MAPO";
    public const byte Version = 1;
    public const int MaxSectionBytes = 128 * 1024 * 1024, MaxTotalBytes = 192 * 1024 * 1024, MaxSections = 64;
    const int HeaderSize = 8, SectionHeaderSize = 17;

    readonly List<(string Id, byte[] Data)> sections = [];

    public IEnumerable<string> SectionIds => sections.Select(s => s.Id);

    public byte[]? this[string id]
    {
        get => sections.FirstOrDefault(s => s.Id == id).Data;
        set
        {
            if (id.Length != 4 || id.Any(c => c is < ' ' or > '~')) throw new BsrpException("A section id is 4 ASCII characters.");
            int index = sections.FindIndex(s => s.Id == id);
            if (value == null) { if (index >= 0) sections.RemoveAt(index); }
            else if (index >= 0) sections[index] = (id, value);
            else sections.Add((id, value));
        }
    }

    public static bool HasMagic(ReadOnlySpan<byte> file) => file.StartsWith("BSRP"u8);

    public static BsrpFile Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeaderSize || !HasMagic(file)) throw new BsrpException("Not a BSRP file.");
        if (file[4] != Version) throw new BsrpException($"BSRP version {file[4]} is not supported.");
        int count = BinaryPrimitives.ReadUInt16LittleEndian(file[6..]);
        if (count > MaxSections) throw new BsrpException("Too many sections.");

        var result = new BsrpFile();
        int position = HeaderSize;
        long total = 0;
        for (int i = 0; i < count; i++)
        {
            if (file.Length - position < SectionHeaderSize) throw new BsrpException("The file is cut short.");
            var header = file.Slice(position, SectionHeaderSize);
            string id = Encoding.ASCII.GetString(header[..4]);
            byte compression = header[4];
            uint rawLength = BinaryPrimitives.ReadUInt32LittleEndian(header[5..]);
            uint storedLength = BinaryPrimitives.ReadUInt32LittleEndian(header[9..]);
            uint crc = BinaryPrimitives.ReadUInt32LittleEndian(header[13..]);
            position += SectionHeaderSize;

            total += rawLength;
            if (rawLength > MaxSectionBytes || total > MaxTotalBytes) throw new BsrpException($"Section {id} is too large.");
            if (storedLength > (uint)(file.Length - position)) throw new BsrpException("The file is cut short.");
            var stored = file.Slice(position, (int)storedLength);
            position += (int)storedLength;

            byte[] raw = compression switch
            {
                0 when storedLength == rawLength => stored.ToArray(),
                1 => Inflate(stored, (int)rawLength, id),
                _ => throw new BsrpException($"Section {id} is not valid."),
            };
            if (Crc32(raw) != crc) throw new BsrpException($"Section {id} is damaged.");
            if (result[id] != null) throw new BsrpException($"Section {id} appears twice.");
            result[id] = raw;
        }
        return result;
    }

    public byte[] Write()
    {
        using var output = new MemoryStream();
        Span<byte> header = stackalloc byte[SectionHeaderSize];
        "BSRP"u8.CopyTo(header);
        header[4] = Version;
        header[5] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(header[6..], (ushort)sections.Count);
        output.Write(header[..HeaderSize]);
        foreach (var (id, raw) in sections)
        {
            byte[] packed = Deflate(raw);
            bool compress = packed.Length < raw.Length;
            byte[] stored = compress ? packed : raw;
            Encoding.ASCII.GetBytes(id, header);
            header[4] = (byte)(compress ? 1 : 0);
            BinaryPrimitives.WriteUInt32LittleEndian(header[5..], (uint)raw.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(header[9..], (uint)stored.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(header[13..], Crc32(raw));
            output.Write(header);
            output.Write(stored);
        }
        return output.ToArray();
    }

    static byte[] Inflate(ReadOnlySpan<byte> stored, int rawLength, string id)
    {
        try
        {
            // Grows with the data that really comes out, so a small file can't claim a huge buffer
            using var zlib = new ZLibStream(new MemoryStream(stored.ToArray()), CompressionMode.Decompress);
            using var raw = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = zlib.Read(buffer)) > 0)
            {
                if (raw.Length + read > rawLength) throw new BsrpException($"Section {id} is longer than it says.");
                raw.Write(buffer, 0, read);
            }
            if (raw.Length != rawLength) throw new BsrpException($"Section {id} is shorter than it says.");
            return raw.ToArray();
        }
        catch (InvalidDataException) { throw new BsrpException($"Section {id} is damaged."); }
    }

    static byte[] Deflate(byte[] raw)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(raw);
        return output.ToArray();
    }

    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    internal static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint c = uint.MaxValue;
        foreach (byte b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return ~c;
    }
}
