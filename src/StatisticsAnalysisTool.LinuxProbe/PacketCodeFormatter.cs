using StatisticsAnalysisTool.Network;

namespace StatisticsAnalysisTool.LinuxProbe;

internal static class PacketCodeFormatter
{
    public static string FormatOperation(short code)
    {
        return FormatCode<OperationCodes>(code);
    }

    public static string FormatEvent(short code)
    {
        return FormatCode<EventCodes>(code);
    }

    private static string FormatCode<TEnum>(short code)
        where TEnum : struct, Enum
    {
        var name = Enum.GetName<TEnum>((TEnum)Enum.ToObject(typeof(TEnum), code));
        return string.IsNullOrWhiteSpace(name) ? code.ToString() : $"{name}({code})";
    }
}
