// Frozen numeric conversions from upstream e7fb96ed; other numeric conversions are source-shaped test hosts.
namespace StatisticsAnalysisTool.Common;
internal static class PricePacketConversions
{
    public static short ObjectToShort(this object value)
    {
        return value switch
        {
            byte byteValue => byteValue,
            short shortValue => shortValue,
            ushort ushortValue when ushortValue <= short.MaxValue => (short) ushortValue,
            int intValue when intValue is >= short.MinValue and <= short.MaxValue => (short) intValue,
            long longValue when longValue is >= short.MinValue and <= short.MaxValue => (short) longValue,
            _ => 0
        };
    }
}
