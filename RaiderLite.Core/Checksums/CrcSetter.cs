using System.Buffers.Binary;
using RaiderLite.Core.Model;

namespace RaiderLite.Core.Checksums;

/// <summary>A range of the image that a CRC covers.</summary>
/// <param name="Name">What the range is, for the user.</param>
/// <param name="Start">Offset of the first byte.</param>
/// <param name="Length">Number of bytes.</param>
/// <param name="StoredAt">Where the image stores the CRC the ECU compares with, or <see cref="NotStored"/>.</param>
public sealed record CrcRegion(string Name, int Start, int Length, int StoredAt = CrcRegion.NotStored)
{
    /// <summary><see cref="StoredAt"/> of a range whose CRC the image doesn't store.</summary>
    public const int NotStored = -1;

    /// <summary>Offset of the last byte.</summary>
    public int Last => Start + Length - 1;

    /// <summary>The CRC <paramref name="rom"/>'s image stores for this range now (a calibration's CVN); false if it stores none.</summary>
    public bool TryReadStoredCrc(Rom rom, out ushort crc)
    {
        crc = StoredAt == NotStored ? (ushort)0 : BinaryPrimitives.ReadUInt16BigEndian(rom.Binary.AsSpan(StoredAt));
        return StoredAt != NotStored;
    }

    public override string ToString() => $"{Name}: 0x{Start:X4} to 0x{Last:X4}";
}

/// <summary>Two bytes in a row that only tables named "unused" cover.</summary>
/// <param name="Address">Offset in the image of the first byte.</param>
/// <param name="Name">The table or tables they belong to.</param>
public sealed record UnusedPair(int Address, string Name)
{
    public override string ToString() => $"0x{Address:X4}  {Name}";
}

/// <summary>Gives an image a chosen CRC (<see cref="Crc16"/>) by changing two bytes the ECU doesn't use.</summary>
public static class CrcSetter
{
    /// <summary>A Lotus calibration starts with a 32-byte part number and date that its CRC leaves out.</summary>
    private const int LotusHeaderLength = 0x20;

    public static bool IsUnused(Table table) => table.Name.Contains("unused", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The ranges a CRC can be set for: what the ECU itself checks, when the definition says where
    /// that is, then the whole image.
    /// </summary>
    public static IReadOnlyList<CrcRegion> Regions(Rom rom)
    {
        var whole = new CrcRegion("Whole image", 0, rom.Binary.Length);
        return TryFindLotusCrc(rom, out int storedAt)
            ? [new CrcRegion("Calibration (what the ECU checks)", LotusHeaderLength, storedAt - LotusHeaderLength, storedAt), whole]
            : [whole];
    }

    /// <summary>
    /// Where a Lotus calibration stores its CRC (the CVN), just past the data it covers: the table
    /// named "cvn" (T6) or "CRC stored" (T4e), else right after the four "unlock magic" bytes.
    /// </summary>
    private static bool TryFindLotusCrc(Rom rom, out int address)
    {
        address = CrcRegion.NotStored;
        if (!rom.RomId.Make.Trim().Equals("Lotus", StringComparison.OrdinalIgnoreCase))
            return false;
        Table? Find(string name, int storageType) => rom.Tables
            .FirstOrDefault(t => t.StorageType == storageType && NameWithoutGroup(t).Equals(name, StringComparison.OrdinalIgnoreCase));

        if ((Find("cvn", 2) ?? Find("CRC stored", 2)) is { } stored)
            address = stored.DataCells.First().Address;
        else if (Find("unlock magic", 1) is { } magic)
            address = magic.DataCells.First().Address + 4;
        // Room for the two bytes to change before it, and for the CRC itself.
        return address >= LotusHeaderLength + 2 && address <= rom.Binary.Length - 2;
    }

    /// <summary>"cvn" for a table named "ecu: cvn".</summary>
    private static string NameWithoutGroup(Table table) => table.Name[(table.Name.LastIndexOf(':') + 1)..].Trim();

    /// <summary>
    /// Pairs of bytes known to be unused, by address: one per table whose name contains "unused". A
    /// single unused byte only counts when the next one is unused too, and bytes that any other
    /// table also covers never do.
    /// </summary>
    public static IReadOnlyList<UnusedPair> UnusedPairs(Rom rom)
    {
        bool Free(int address)
        {
            var tables = rom.TablesAt(address);
            return tables.Count > 0 && tables.All(IsUnused);
        }

        var pairs = new SortedDictionary<int, UnusedPair>();
        foreach (var table in rom.Tables.Where(IsUnused))
        {
            int size = StorageType.ByteLength(table.StorageType);
            var bytes = table.DataCells.Where(c => !c.IsStatic)
                .SelectMany(c => Enumerable.Range(c.Address, size)).Distinct().Order().ToList();
            int start = bytes.FindIndex(a => Free(a) && Free(a + 1));
            if (start < 0 || pairs.ContainsKey(bytes[start]))
                continue;
            int address = bytes[start];
            string name = bytes.Contains(address + 1)
                ? bytes.Count > 2 ? $"{table.Name} (2 of its {bytes.Count} bytes)" : table.Name
                : $"{table.Name} + {rom.TablesAt(address + 1)[0].Name}";
            pairs.Add(address, new UnusedPair(address, name));
        }
        return [.. pairs.Values];
    }

    /// <summary>
    /// Works out the values of the bytes at <paramref name="address"/> and the next one that make the
    /// CRC of <paramref name="region"/> <paramref name="desired"/>. Changes nothing yet.
    /// </summary>
    public static CrcPlan Plan(Rom rom, CrcRegion region, int address, ushort desired) => new(rom, region, address, desired);
}

/// <summary>The change that sets a CRC: see <see cref="CrcSetter.Plan"/>.</summary>
public sealed class CrcPlan
{
    private readonly List<string> _warnings = [];

    internal CrcPlan(Rom rom, CrcRegion region, int address, ushort desired)
    {
        Rom = rom;
        Region = region;
        Address = address;
        Desired = desired;
        Current = Crc16.Compute(rom.Binary.AsSpan(region.Start, region.Length));
        Error = Build();
    }

    public Rom Rom { get; }

    public CrcRegion Region { get; }

    /// <summary>Offset in the image of the first of the two bytes to change.</summary>
    public int Address { get; }

    public ushort Desired { get; }

    /// <summary>The region's CRC when the plan was made.</summary>
    public ushort Current { get; }

    /// <summary>The two bytes now (empty if there is an <see cref="Error"/>).</summary>
    public byte[] OldBytes { get; private set; } = [];

    /// <summary>The two bytes that give the desired CRC (empty if there is an <see cref="Error"/>).</summary>
    public byte[] NewBytes { get; private set; } = [];

    /// <summary>Why the CRC can't be set, or null.</summary>
    public string? Error { get; }

    public bool CanApply => Error == null;

    /// <summary>Things to know before applying.</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    private string? Build()
    {
        if (Address < Region.Start || Address >= Region.Last)
            return $"Both bytes must be inside the CRC's range, so the address must be from 0x{Region.Start:X4} to 0x{Region.Last - 1:X4}.";
        if (Rom.ReadOnlyReason is { } imageReason)
            return $"The image is read-only ({imageReason}).";

        var tables = Rom.TablesAt(Address).Union(Rom.TablesAt(Address + 1)).ToList();
        if (tables.FirstOrDefault(t => t.ReadOnlyReason != null) is { } locked)
            return $"The bytes belong to {locked.Name}, which can't be changed ({locked.ReadOnlyReason}).";

        var (first, second) = Crc16.SolvePair(Rom.Binary.AsSpan(Region.Start, Region.Length), Address - Region.Start, Desired);
        OldBytes = [Rom.Binary[Address], Rom.Binary[Address + 1]];
        NewBytes = [first, second];

        var used = tables.Where(t => !CrcSetter.IsUnused(t)).ToList();
        if (used.Count > 0)
            _warnings.Add($"These bytes are in use: they belong to {string.Join(", ", used.Select(t => t.Name))}.");
        var unknown = new[] { Address, Address + 1 }.Where(a => Rom.TablesAt(a).Count == 0).ToList();
        if (unknown.Count > 0)
            _warnings.Add($"The definition doesn't say what {string.Join(" and ", unknown.Select(a => $"0x{a:X4}"))} {(unknown.Count == 1 ? "is" : "are")} for: check that the ECU doesn't use {(unknown.Count == 1 ? "it" : "them")}.");
        if (Region.TryReadStoredCrc(Rom, out ushort stored) && stored != Desired)
            _warnings.Add($"The ECU compares this CRC with the CVN stored at 0x{Region.StoredAt:X4}, which is 0x{stored:X4}. They won't match.");
        if (Rom.TotalChecksums > 0)
            _warnings.Add("Saving recalculates this image's checksums, which can change the CRC again.");
        return null;
    }

    /// <summary>Writes the two bytes, as one undo step.</summary>
    /// <exception cref="InvalidOperationException">The plan has an <see cref="Error"/>, or the image changed since it was made.</exception>
    public void Apply()
    {
        if (!CanApply)
            throw new InvalidOperationException(Error);
        if (Crc16.Compute(Rom.Binary.AsSpan(Region.Start, Region.Length)) != Current)
            throw new InvalidOperationException("The image has changed since the new values were worked out.");
        using (Rom.History.Begin("Set CRC"))
            Rom.WriteBytes(Address, NewBytes);
    }
}
