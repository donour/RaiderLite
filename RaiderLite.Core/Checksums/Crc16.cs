namespace RaiderLite.Core.Checksums;

/// <summary>
/// CRC-16/ARC: polynomial 0x8005 reflected (0xA001), starting at 0, no final XOR. It is the CRC
/// Lotus T4e and T6 ECUs calculate over their calibration.
/// </summary>
public static class Crc16
{
    private static readonly ushort[] Table = BuildTable();

    // The table entry with a given high byte: every one of the 256 high bytes occurs exactly once,
    // which is what lets the CRC be run backwards.
    private static readonly byte[] IndexByHighByte = BuildReverse();

    private static ushort[] BuildTable()
    {
        var table = new ushort[256];
        for (int i = 0; i < table.Length; i++)
        {
            int c = i;
            for (int bit = 0; bit < 8; bit++)
                c = (c & 1) != 0 ? (c >> 1) ^ 0xA001 : c >> 1;
            table[i] = (ushort)c;
        }
        return table;
    }

    private static byte[] BuildReverse()
    {
        var reverse = new byte[256];
        for (int i = 0; i < 256; i++)
            reverse[Table[i] >> 8] = (byte)i;
        return reverse;
    }

    /// <summary>The CRC of <paramref name="data"/>, continuing from <paramref name="crc"/>.</summary>
    public static ushort Compute(ReadOnlySpan<byte> data, ushort crc = 0)
    {
        foreach (byte b in data)
            crc = (ushort)(Table[(crc ^ b) & 0xFF] ^ (crc >> 8));
        return crc;
    }

    /// <summary>The CRC before <paramref name="data"/>, given the one after it: undoes <see cref="Compute"/>.</summary>
    public static ushort Rewind(ReadOnlySpan<byte> data, ushort crc)
    {
        for (int i = data.Length - 1; i >= 0; i--)
        {
            byte index = IndexByHighByte[crc >> 8];
            crc = (ushort)(((crc ^ Table[index]) << 8) | (index ^ data[i]));
        }
        return crc;
    }

    /// <summary>
    /// The two bytes to store at <paramref name="offset"/> in <paramref name="data"/> to make its CRC
    /// <paramref name="desired"/>. There is always exactly one such pair, whatever the bytes are now.
    /// </summary>
    public static (byte First, byte Second) SolvePair(ReadOnlySpan<byte> data, int offset, ushort desired)
    {
        ushort before = Compute(data[..offset]);
        ushort after = Rewind(data[(offset + 2)..], desired);
        // The two bytes only enter the CRC XORed with the 16 bits before them, so running back over
        // two zero bytes gives that combination, and removing `before` leaves the bytes themselves.
        ReadOnlySpan<byte> zeros = [0, 0];
        int pair = Rewind(zeros, after) ^ before;
        return ((byte)pair, (byte)(pair >> 8));
    }
}
