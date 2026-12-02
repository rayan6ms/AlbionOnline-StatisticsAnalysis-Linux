namespace StatisticsAnalysisTool.Protocol18.Photon;

public static class CrcCalculator
{
    public static uint Calculate(byte[] bytes, int length)
    {
        return Calculate(bytes.AsSpan(0, length));
    }

    public static uint Calculate(ReadOnlySpan<byte> bytes)
    {
        return Calculate(bytes, bytes.Length, 0);
    }

    private static readonly uint[] CrcTable = CreateTable();

    private static uint[] CreateTable()
    {
        const uint polynomial = 0xEDB88320u;
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint crc = i;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1u) != 0u ? (crc >> 1) ^ polynomial : crc >> 1;
            }

            table[i] = crc;
        }

        return table;
    }

    public static uint Calculate(ReadOnlySpan<byte> bytes, int zeroedOffset, int zeroedLength)
    {
        if (zeroedOffset < 0 || zeroedLength < 0 || zeroedOffset > bytes.Length - zeroedLength)
        {
            throw new ArgumentOutOfRangeException(nameof(zeroedOffset));
        }

        uint[] table = CrcTable;
        uint result = uint.MaxValue;
        int zeroedEnd = zeroedOffset + zeroedLength;

        for (int i = 0; i < zeroedOffset; i++)
        {
            result = (result >> 8) ^ table[(byte) (result ^ bytes[i])];
        }

        for (int i = 0; i < zeroedLength; i++)
        {
            result = (result >> 8) ^ table[(byte) result];
        }

        for (int i = zeroedEnd; i < bytes.Length; i++)
        {
            result = (result >> 8) ^ table[(byte) (result ^ bytes[i])];
        }

        return result;
    }
}
