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

    [Theory]
    [InlineData(0)] [InlineData(3)] [InlineData(91)] [InlineData(92)] [InlineData(100_003)]
    public void Packing_loses_nothing(int length)
    {
        var data = new byte[length];
        new Random(5).NextBytes(data);
        Assert.Equal(data, BsrpFile.Join(BsrpFile.Split(data)));
        var file = new BsrpFile { ["BSOR"] = data, ["LGHT"] = "{}"u8.ToArray() };
        foreach (bool small in new[] { false, true }) Assert.True(BsrpFile.Read(file.Pack(small)).HasSame(file));
    }

    [Fact]
    public void Old_files_are_packed_and_a_replaced_one_is_left_alone()
    {
        string folder = Directory.CreateTempSubdirectory("highsaber-pack").FullName;
        try
        {
            var files = new HighSaber.Server.Scores.ReplayFiles(folder);
            var file = new BsrpFile { ["BSOR"] = Fixtures.Bsor(Fixtures.Replay()) };
            File.WriteAllBytes(Path.Combine(folder, "7.bsrp"), file.Write());
            Assert.Null(files.Packed(7));
            Assert.True(files.Pack(7) is { } sizes && sizes.After < sizes.Before);
            Assert.True(files.Load(7)!.HasSame(file));
            Assert.NotNull(files.Packed(7));
            Assert.Null(files.Pack(7));
            files.Delete(7);
            Assert.Null(files.Pack(7));
        }
        finally { Directory.Delete(folder, true); }
    }
}

public class TrickTests
{
    static byte[] Json(string text) => System.Text.Encoding.UTF8.GetBytes(text);
    const string Good = """{"left":[{"t":[1,1.1,1.2],"p":[0,1,0,0,0,0,1, 0.5,1.2,0.3,0,0.7071,0,0.7071, 0,1,0,0,0,0,1]}],"right":[]}""";

    [Fact]
    public void Keeps_a_thrown_saber_as_it_was_recorded()
    {
        var hands = HighSaber.Server.Bsrp.Tricks.Read(Json(Good))!;
        Assert.Single(hands.Left);
        Assert.Empty(hands.Right);
        Assert.Equal([1f, 1.1f, 1.2f], hands.Left[0].T);
        Assert.Equal(21, hands.Left[0].P.Length);
    }

    [Theory]
    [InlineData("""{"left":[{"t":[1,0.5],"p":[0,0,0,0,0,0,1,0,0,0,0,0,0,1]}]}""")]
    [InlineData("""{"left":[{"t":[1,2],"p":[0,0,0,0,0,0,1]}]}""")]
    [InlineData("""{"left":[{"t":[1,2],"p":[0,0,0,0,0,0,1,999,0,0,0,0,0,1]}]}""")]
    [InlineData("""{"left":[{"t":[1,2],"p":[0,0,0,0,0,0,1,0,0,0,0,0,0,"x"]}]}""")]
    [InlineData("""{"left":"no"}""")]
    [InlineData("""[]""")]
    [InlineData("""not json""")]
    [InlineData("""{"left":[],"right":[]}""")]
    public void Anything_else_is_left_out(string text) => Assert.Null(HighSaber.Server.Bsrp.Tricks.Read(Json(text)));
}
