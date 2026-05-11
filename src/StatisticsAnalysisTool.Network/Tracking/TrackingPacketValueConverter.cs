namespace StatisticsAnalysisTool.Network.Tracking;

internal static class TrackingPacketValueConverter
{
    public static int ToInt(object value)
    {
        return value switch
        {
            byte x => x,
            short x => x,
            int x => x,
            long x => checked((int) x),
            float x => checked((int) x),
            double x => checked((int) x),
            _ => 0
        };
    }

    public static long ToLong(object value)
    {
        return value switch
        {
            byte x => x,
            short x => x,
            int x => x,
            long x => x,
            float x => checked((long) x),
            double x => checked((long) x),
            _ => 0
        };
    }

    public static double ToDouble(object value)
    {
        return value switch
        {
            byte x => x,
            short x => x,
            int x => x,
            long x => x,
            float x => x,
            double x => x,
            _ => 0
        };
    }

    public static bool ToBool(object value)
    {
        return value switch
        {
            bool x => x,
            byte x => x != 0,
            short x => x != 0,
            int x => x != 0,
            long x => x != 0,
            _ => false
        };
    }

    public static Guid? ToGuid(object value)
    {
        return value switch
        {
            Guid guid => guid,
            byte[] bytes when bytes.Length == 16 => new Guid(bytes),
            string text when Guid.TryParse(text, out var guid) => guid,
            _ => null
        };
    }

    public static IReadOnlyList<Guid> ToGuids(object value)
    {
        if (value is byte[] bytes)
        {
            if (bytes.Length == 0 || bytes.Length % 16 != 0)
            {
                return [];
            }

            var values = new Guid[bytes.Length / 16];
            for (var index = 0; index < values.Length; index++)
            {
                values[index] = new Guid(bytes.AsSpan(index * 16, 16));
            }

            return values;
        }

        if (value is object[] objects)
        {
            return objects
                .SelectMany(ToGuids)
                .ToArray();
        }

        var guid = ToGuid(value);
        return guid is null ? [] : [guid.Value];
    }
}
