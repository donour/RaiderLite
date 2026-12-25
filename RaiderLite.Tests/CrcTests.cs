using RaiderLite.Core.Checksums;
using RaiderLite.Core.Model;

namespace RaiderLite.Tests;

public class CrcTests
{
    public CrcTests()
    {
        CoreSettings.Current = new CoreSettings { UserLevel = 5 };
    }

    private static string Definition(string tables, string make = "Lotus", string extra = "") => $"""
        <roms><rom>
          <romid><xmlid>R</xmlid><make>{make}</make><noRamOffset/></romid>
          {extra}
          {tables}
        </rom></roms>
        """;

    private static string Byte(string name, int address, string attributes = "") =>
        $"""<table name="{name}" type="1D" storageaddress="0x{address:X}" storagetype="uint8" {attributes}/>""";

    private static string Bytes(string name, int address, int count) =>
        $"""<table name="{name}" type="1D" sizex="{count}" storageaddress="0x{address:X}" storagetype="uint8"/>""";

    private static readonly string Cvn = """<table name="ecu: cvn" type="1D" storageaddress="0xFE" storagetype="uint16" endian="big"/>""";

    private static byte[] Image(int size = 256, int seed = 1)
    {
        var image = new byte[size];
        new Random(seed).NextBytes(image);
        return image;
    }

    private static Rom Load(string tables, byte[]? image = null, string make = "Lotus", string extra = "") =>
        TestData.LoadInline(Definition(tables, make, extra), image ?? Image());

    private static ushort Crc(Rom rom, CrcRegion region) => Crc16.Compute(rom.Binary.AsSpan(region.Start, region.Length));

    // ----- the CRC itself -----

    [Fact]
    public void MatchesTheStandardCheckValue()
    {
        Assert.Equal(0xBB3D, Crc16.Compute("123456789"u8));
        Assert.Equal(0, Crc16.Compute([]));
        Assert.Equal(0xBB3D, Crc16.Compute("6789"u8, Crc16.Compute("12345"u8)));
    }

    [Fact]
    public void RewindUndoesCompute()
    {
        var data = Image();
        foreach (ushort start in new ushort[] { 0, 1, 0x8000, 0xF7CA, 0xFFFF })
            Assert.Equal(start, Crc16.Rewind(data, Crc16.Compute(data, start)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    [InlineData(253)]
    [InlineData(254)]
    public void AnyPairOfBytesReachesAnyCrc(int offset)
    {
        var data = Image();
        for (int desired = 0; desired <= 0xFFFF; desired += 257)
        {
            (data[offset], data[offset + 1]) = Crc16.SolvePair(data, offset, (ushort)desired);
            Assert.Equal(desired, Crc16.Compute(data));
        }
    }

    // ----- what the CRC covers -----

    [Fact]
    public void LotusCalibrationIsCoveredFromItsHeaderToTheStoredCrc()
    {
        var regions = CrcSetter.Regions(Load(Cvn));
        Assert.Equal(2, regions.Count);
        Assert.Equal((0x20, 0xFE - 0x20, 0xFE), (regions[0].Start, regions[0].Length, regions[0].StoredAt));
        Assert.Equal(0xFD, regions[0].Last);
        Assert.Equal((0, 256, CrcRegion.NotStored), (regions[1].Start, regions[1].Length, regions[1].StoredAt));
    }

    [Fact]
    public void StoredCrcIsAlsoFoundByItsT4eNameOrTheUnlockMagic()
    {
        Assert.Equal(0xF2, CrcSetter.Regions(Load("""<table name="ecu: CRC stored" type="1D" storageaddress="0xF2" storagetype="uint16"/>"""))[0].StoredAt);
        Assert.Equal(0xFE, CrcSetter.Regions(Load(Bytes("ecu: unlock magic", 0xFA, 4)))[0].StoredAt);
    }

    [Fact]
    public void StoredCrcIsReadFromTheImageAsItIsNow()
    {
        var image = Image();
        (image[0xFE], image[0xFF]) = (0xF7, 0xCA);
        var rom = Load(Cvn, image);
        var regions = CrcSetter.Regions(rom);
        Assert.Equal(0xF7CA, Stored(regions[0]));
        Assert.Equal(-1, Stored(regions[1]));
        int Stored(CrcRegion region) => region.TryReadStoredCrc(rom, out ushort crc) ? crc : -1;

        // Setting the CRC leaves it alone; editing its table changes it.
        CrcSetter.Plan(rom, regions[0], 0x40, 0x1234).Apply();
        Assert.Equal(0xF7CA, Stored(regions[0]));
        rom.GetTable("ecu: cvn")!.Cells[0].SetBinValue(0x1234);
        Assert.Equal(0x1234, Stored(regions[0]));
    }

    [Theory]
    [InlineData("Subaru", "ecu: cvn", "uint16")]
    [InlineData("Lotus", "ecu: cvn", "uint8")]
    [InlineData("Lotus", "ecu: cvn enable", "uint16")]
    public void OtherImagesOnlyOfferTheWholeImage(string make, string name, string type)
    {
        var rom = Load($"""<table name="{name}" type="1D" storageaddress="0xF0" storagetype="{type}"/>""", make: make);
        var region = Assert.Single(CrcSetter.Regions(rom));
        Assert.Equal((0, 256), (region.Start, region.Length));
    }

    // ----- known unused bytes -----

    [Fact]
    public void ListsPairsThatOnlyUnusedTablesCover()
    {
        var rom = Load(
            Bytes("sensor: Unused", 0x80, 16) +
            Byte("unused: a", 0x40) + Byte("unused: b", 0x41) + Byte("unused: c", 0x42) +
            Byte("unused: alone", 0x50) + Byte("next to it", 0x51) +
            Bytes("unused: two", 0x60, 2) +
            """<table name="unused: word" type="1D" storageaddress="0x70" storagetype="uint16"/>""" +
            Byte("used", 0x90));
        Assert.Equal(
        [
            new UnusedPair(0x40, "unused: a + unused: b"),
            new UnusedPair(0x41, "unused: b + unused: c"),
            new UnusedPair(0x60, "unused: two"),
            new UnusedPair(0x70, "unused: word"),
            new UnusedPair(0x80, "sensor: Unused (2 of its 16 bytes)"),
        ], CrcSetter.UnusedPairs(rom));
    }

    [Fact]
    public void UnusedBytesAnotherTableCoversAreSkipped()
    {
        // The first two bytes belong to a used table too, so the pair starts after them.
        var rom = Load(Bytes("unused: array", 0x40, 6) + Bytes("used", 0x3E, 4));
        Assert.Equal(0x42, Assert.Single(CrcSetter.UnusedPairs(rom)).Address);
        Assert.Empty(CrcSetter.UnusedPairs(Load(Bytes("unused: array", 0x40, 2) + Byte("used", 0x41))));
        Assert.Empty(CrcSetter.UnusedPairs(Load(Byte("unused: last byte", 0xFF))));
    }

    // ----- setting it -----

    [Fact]
    public void SetsTheCrcByChangingOnlyTheTwoBytes()
    {
        var original = Image();
        var rom = Load(Cvn + Bytes("unused: array", 0x40, 8), (byte[])original.Clone());
        foreach (var region in CrcSetter.Regions(rom))
        {
            var plan = CrcSetter.Plan(rom, region, 0x40, 0xF7CA);
            Assert.True(plan.CanApply);
            Assert.Equal(Crc(rom, region), plan.Current);
            plan.Apply();
            Assert.Equal(0xF7CA, Crc(rom, region));
            Assert.Equal(plan.NewBytes, rom.Binary[0x40..0x42]);
        }
        Assert.All(Enumerable.Range(0, 256).Where(i => i is not (0x40 or 0x41)), i => Assert.Equal(original[i], rom.Binary[i]));
        // The table over the bytes shows them.
        Assert.Equal(rom.Binary[0x40..0x48].Select(b => (double)b), rom.GetTable("unused: array")!.Cells.Select(c => c.BinValue));
        Assert.True(rom.IsDirty);
    }

    [Theory]
    [InlineData(0x40)]
    [InlineData(0xC0)]
    public void UndoAndRedoWorkWithAndWithoutATable(int address)
    {
        var original = Image();
        var rom = Load(Cvn + Bytes("unused: array", 0x40, 8), (byte[])original.Clone());
        var region = CrcSetter.Regions(rom)[0];
        rom.GetTable("unused: array")!.Cells[0].SetBinValue(original[0x40] ^ 1);
        CrcSetter.Plan(rom, region, address, 0x1234).Apply();
        var changed = (byte[])rom.Binary.Clone();
        Assert.Equal("Set CRC", rom.History.UndoName);

        rom.History.Undo();
        rom.History.Undo();
        Assert.Equal(original, rom.Binary);
        Assert.False(rom.GetTable("unused: array")!.IsChanged);
        rom.History.Redo();
        rom.History.Redo();
        Assert.Equal(changed, rom.Binary);
        Assert.Equal(0x1234, Crc(rom, region));
        Assert.Equal(changed[0x40], rom.GetTable("unused: array")!.Cells[0].BinValue);
    }

    [Fact]
    public void SettingTheSameCrcAgainChangesNothing()
    {
        var rom = Load(Cvn);
        var region = CrcSetter.Regions(rom)[0];
        var plan = CrcSetter.Plan(rom, region, 0x40, Crc(rom, region));
        Assert.Equal(plan.OldBytes, plan.NewBytes);
        plan.Apply();
        Assert.False(rom.History.CanUndo);
        Assert.False(rom.IsDirty);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0x00)]
    [InlineData(0x1F)]
    [InlineData(0xFD)]
    [InlineData(0xFE)]
    [InlineData(int.MaxValue)]
    public void BothBytesMustBeInsideTheRange(int address)
    {
        var rom = Load(Cvn);
        var plan = CrcSetter.Plan(rom, CrcSetter.Regions(rom)[0], address, 0x1234);
        Assert.Contains("0x0020 to 0x00FC", plan.Error, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(plan.Apply);
        Assert.False(rom.IsDirty);
    }

    [Fact]
    public void FirstAndLastPairsOfTheRangeWork()
    {
        var rom = Load(Cvn);
        foreach (var region in CrcSetter.Regions(rom))
        {
            foreach (int address in new[] { region.Start, region.Last - 1 })
            {
                CrcSetter.Plan(rom, region, address, 0xABCD).Apply();
                Assert.Equal(0xABCD, Crc(rom, region));
            }
        }
    }

    [Fact]
    public void ProtectedBytesAreRefused()
    {
        CoreSettings.Current = new CoreSettings { UserLevel = 1 };
        var rom = Load(Cvn + Byte("unused: expert", 0x40, "userlevel=\"4\"") + Byte("unused: b", 0x41));
        var region = CrcSetter.Regions(rom)[0];
        Assert.Contains("unused: expert", CrcSetter.Plan(rom, region, 0x40, 0x1234).Error, StringComparison.Ordinal);
        Assert.Null(CrcSetter.Plan(rom, region, 0x41, 0x1234).Error);

        var made = CrcSetter.Plan(rom, region, 0x41, 0x1234);
        rom.ReadOnlyReason = "locked revision";
        Assert.Contains("locked revision", CrcSetter.Plan(rom, region, 0x41, 0x1234).Error, StringComparison.Ordinal);
        Assert.Throws<ImageReadOnlyException>(made.Apply);
        Assert.False(rom.IsDirty);
    }

    [Fact]
    public void APlanForAnImageThatHasSinceChangedIsRefused()
    {
        var rom = Load(Cvn + Byte("used", 0x50));
        var plan = CrcSetter.Plan(rom, CrcSetter.Regions(rom)[0], 0x40, 0x1234);
        rom.GetTable("used")!.Cells[0].SetBinValue(rom.Binary[0x50] ^ 1);
        Assert.Throws<InvalidOperationException>(plan.Apply);
    }

    [Fact]
    public void WarnsAboutUsedAndUnknownBytesAndTheStoredCrc()
    {
        var image = Image();
        (image[0xFE], image[0xFF]) = (0xF7, 0xCA);
        var rom = Load(Cvn + Bytes("unused: array", 0x40, 2) + Byte("ac: fan speed", 0x50), image);
        var region = CrcSetter.Regions(rom)[0];
        IReadOnlyList<string> Warnings(int address, ushort crc) => CrcSetter.Plan(rom, region, address, crc).Warnings;

        Assert.Empty(Warnings(0x40, 0xF7CA));
        Assert.Contains("0xF7CA", Assert.Single(Warnings(0x40, 0x1234)), StringComparison.Ordinal);
        var warnings = Warnings(0x50, 0xF7CA);
        Assert.Equal(2, warnings.Count);
        Assert.Contains("ac: fan speed", warnings[0], StringComparison.Ordinal);
        Assert.Contains("0x0051 is", warnings[1], StringComparison.Ordinal);
    }

    [Fact]
    public void WarnsWhenSavingRecalculatesChecksums()
    {
        var rom = Load(Bytes("unused: array", 0x40, 2), extra: """<checksum type="bytexor" start="0x0" end="0x10" xorloc="0xF"/>""");
        var plan = CrcSetter.Plan(rom, CrcSetter.Regions(rom)[0], 0x40, 0x1234);
        Assert.Contains("checksums", Assert.Single(plan.Warnings), StringComparison.Ordinal);
    }

    // ----- writing bytes directly -----

    [Fact]
    public void WriteBytesKeepsBoschSubtractTablesInSync()
    {
        const string table = """<table name="T" type="1D" sizex="4" storageaddress="0x40" storagetype="uint8" dataLayout="bosch_subtract"/>""";
        var rom = Load(table);
        rom.WriteBytes(0x43, [7]);
        var fresh = Load(table, (byte[])rom.Binary.Clone());
        Assert.Equal(fresh.GetTable("T")!.Cells.Select(c => c.BinValue), rom.GetTable("T")!.Cells.Select(c => c.BinValue));
    }

    [Fact]
    public void WriteBytesStaysInsideTheImage()
    {
        var rom = Load(Cvn);
        Assert.Throws<ArgumentOutOfRangeException>(() => rom.WriteBytes(-1, [1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => rom.WriteBytes(0xFF, [1, 2]));
        Assert.False(rom.History.CanUndo);
    }
}
