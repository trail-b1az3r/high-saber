using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace HighSaber.Server.Bsrp;

public sealed class BsrpException(string message) : Exception(message);

/// <summary>Beat Saber Replay Plus: a list of named, checksummed sections. Layout in docs/BSRP.md.</summary>
public sealed class BsrpFile
{
    public const string Info = "INFO", Bsor = "BSOR", Environment = "ENVR", Lights = "LGHT", MapObjects = "MAPO", Sabers = "REES", SaberTricks = "TRIK";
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
                1 => Inflate(stored, (int)rawLength, id, s => new ZLibStream(s, CompressionMode.Decompress)),
                2 => Inflate(stored, (int)rawLength, id, s => new BrotliStream(s, CompressionMode.Decompress)),
                3 => Join(Inflate(stored, (int)rawLength, id, s => new BrotliStream(s, CompressionMode.Decompress))),
                _ => throw new BsrpException($"Section {id} is not valid."),
            };
            if (Crc32(raw) != crc) throw new BsrpException($"Section {id} is damaged.");
            if (result[id] != null) throw new BsrpException($"Section {id} appears twice.");
            result[id] = raw;
        }
        return result;
    }

    /// <summary>For files that leave this server: every reader of BSRP knows zlib.</summary>
    public byte[] Write() => Write(0, (_, raw) => (1, Deflate(raw)));

    const byte Small = 1;

    /// <summary>For storage: about a quarter smaller than <see cref="Write()"/>. Making it as small as it gets takes seconds.</summary>
    public byte[] Pack(bool small) => Write(small ? Small : (byte)0, (id, raw) => id == Bsor ? ((byte)3, Brotli(Split(raw), small)) : ((byte)2, Brotli(raw, small)));

    public static bool IsSmall(ReadOnlySpan<byte> start) => HasMagic(start) && (start[5] & Small) != 0;

    public bool HasSame(BsrpFile other) => sections.Count == other.sections.Count && sections.All(s => other[s.Id] is { } data && data.AsSpan().SequenceEqual(s.Data));

    /// <summary>The recording as Brotli of <see cref="Split"/>, or null when the file has it in another form.</summary>
    public static byte[]? StoredRecording(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeaderSize || !HasMagic(file)) return null;
        for (int at = HeaderSize; at + SectionHeaderSize <= file.Length;)
        {
            var header = file.Slice(at, SectionHeaderSize);
            long length = BinaryPrimitives.ReadUInt32LittleEndian(header[9..]);
            at += SectionHeaderSize;
            if (length > file.Length - at) return null;
            if (header.StartsWith("BSOR"u8)) return header[4] == 3 ? file.Slice(at, (int)length).ToArray() : null;
            at += (int)length;
        }
        return null;
    }

    byte[] Write(byte flags, Func<string, byte[], (byte Method, byte[] Data)> pack)
    {
        using var output = new MemoryStream();
        Span<byte> header = stackalloc byte[SectionHeaderSize];
        "BSRP"u8.CopyTo(header);
        header[4] = Version;
        header[5] = flags;
        BinaryPrimitives.WriteUInt16LittleEndian(header[6..], (ushort)sections.Count);
        output.Write(header[..HeaderSize]);
        foreach (var (id, raw) in sections)
        {
            var (method, packed) = pack(id, raw);
            bool compress = packed.Length < raw.Length;
            byte[] stored = compress ? packed : raw;
            Encoding.ASCII.GetBytes(id, header);
            header[4] = compress ? method : (byte)0;
            BinaryPrimitives.WriteUInt32LittleEndian(header[5..], (uint)raw.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(header[9..], (uint)stored.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(header[13..], Crc32(raw));
            output.Write(header);
            output.Write(stored);
        }
        return output.ToArray();
    }

    static byte[] Inflate(ReadOnlySpan<byte> stored, int rawLength, string id, Func<Stream, Stream> open)
    {
        try
        {
            // Grows with the data that really comes out, so a small file can't claim a huge buffer
            using var unpacked = open(new MemoryStream(stored.ToArray()));
            using var raw = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = unpacked.Read(buffer)) > 0)
            {
                if (raw.Length + read > rawLength) throw new BsrpException($"Section {id} is longer than it says.");
                raw.Write(buffer, 0, read);
            }
            if (raw.Length != rawLength) throw new BsrpException($"Section {id} is shorter than it says.");
            return raw.ToArray();
        }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException) { throw new BsrpException($"Section {id} is damaged."); }
    }

    static byte[] Brotli(byte[] raw, bool small)
    {
        var packed = new byte[BrotliEncoder.GetMaxCompressedLength(raw.Length)];
        if (!BrotliEncoder.TryCompress(raw, packed, out int length, small ? 11 : 9, 22)) throw new BsrpException("A section could not be packed.");
        return packed[..length];
    }

    // One frame of a recording: 23 numbers of 4 bytes. A saber hardly moves between two frames
    const int Frame = 23;

    /// <summary>
    /// Sorts a recording so that it packs better, without losing anything: each number becomes its difference to the one a frame earlier,
    /// then all first bytes of a column are put together, then all second ones, and so on.
    /// </summary>
    internal static byte[] Split(ReadOnlySpan<byte> raw)
    {
        int words = raw.Length / 4, at = 0;
        var values = new uint[words];
        for (int i = 0; i < words; i++)
            values[i] = unchecked(BinaryPrimitives.ReadUInt32LittleEndian(raw[(i * 4)..]) - (i >= Frame ? BinaryPrimitives.ReadUInt32LittleEndian(raw[((i - Frame) * 4)..]) : 0));
        var split = new byte[raw.Length];
        for (int column = 0; column < Frame; column++)
            for (int shift = 24; shift >= 0; shift -= 8)
                for (int i = column; i < words; i += Frame) split[at++] = (byte)(values[i] >> shift);
        raw[(words * 4)..].CopyTo(split.AsSpan(at));
        return split;
    }

    /// <summary>Undoes <see cref="Split"/>. The website has the same in replay.js.</summary>
    internal static byte[] Join(ReadOnlySpan<byte> split)
    {
        int words = split.Length / 4, at = 0;
        var values = new uint[words];
        for (int column = 0; column < Frame; column++)
            for (int shift = 24; shift >= 0; shift -= 8)
                for (int i = column; i < words; i += Frame) values[i] |= (uint)split[at++] << shift;
        var raw = new byte[split.Length];
        for (int i = 0; i < words; i++)
        {
            if (i >= Frame) values[i] = unchecked(values[i] + values[i - Frame]);
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 4), values[i]);
        }
        split[at..].CopyTo(raw.AsSpan(at));
        return raw;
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
