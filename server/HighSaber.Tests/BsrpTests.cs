using System.Buffers.Binary;
using HighSaber.Server.Bsrp;

namespace HighSaber.Tests;

public class BsrpTests
{
    static BsrpFile Sample() => new() { ["INFO"] = "{}"u8.ToArray(), ["BSOR"] = new byte[5000], ["ZZZZ"] = [1, 2, 3] };

    [Fact]
    public void Keeps_every_section_known_or_not()
    {
        var read = BsrpFile.Read(Sample().Write());
        Assert.Equal(["INFO", "BSOR", "ZZZZ"], read.SectionIds);
        Assert.Equal(new byte[5000], read["BSOR"]);
        Assert.Equal([1, 2, 3], read["ZZZZ"]!);
        Assert.Null(read["LGHT"]);
    }

    [Fact]
    public void Crc_is_the_common_crc32() => Assert.Equal(0xCBF43926u, BsrpFile.Crc32("123456789"u8));

    [Fact]
    public void Refuses_a_file_cut_short_anywhere()
    {
        var file = Sample().Write();
        for (int length = 0; length < file.Length; length++) Assert.Throws<BsrpException>(() => BsrpFile.Read(file.AsSpan(0, length)));
    }

    [Fact]
    public void Any_flipped_bit_is_an_error_or_harmless()
    {
        var file = Sample().Write();
        for (int i = 0; i < file.Length * 8; i++)
        {
            var changed = file.ToArray();
            changed[i / 8] ^= (byte)(1 << i % 8);
            try { BsrpFile.Read(changed); } catch (BsrpException) { }
        }
    }

    [Fact]
    public void Refuses_changed_data()
    {
        var file = Sample().Write();
        file[^1] ^= 1;
        Assert.Throws<BsrpException>(() => BsrpFile.Read(file));
    }

    [Theory]
    [InlineData(100)] // More comes out than it says
    [InlineData(6000)] // Less comes out
    [InlineData(int.MaxValue)] // Would need 2 GB
    public void Refuses_a_wrong_size(int claimed)
    {
        var file = new BsrpFile { ["BSOR"] = new byte[5000] }.Write();
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8 + 5), claimed);
        Assert.Throws<BsrpException>(() => BsrpFile.Read(file));
    }

    [Fact]
    public void Refuses_another_version()
    {
        var file = Sample().Write();
        file[4] = 2;
        Assert.Contains("version 2", Assert.Throws<BsrpException>(() => BsrpFile.Read(file)).Message);
    }
}
