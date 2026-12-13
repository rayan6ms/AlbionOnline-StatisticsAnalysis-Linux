namespace StatisticsAnalysisTool.Network.Tracking;

internal static class TrackingPacketValueConverter
{
    public static int ToInt(object value)
    {
        return value switch
        {
            byte x => x,
            short x => x,
            ushort x => x,
            int x => x,
            uint x when x <= int.MaxValue => (int) x,
            long x when x is >= int.MinValue and <= int.MaxValue => (int) x,
            float x when !float.IsNaN(x) && !float.IsInfinity(x) && x is >= int.MinValue and <= int.MaxValue => (int) x,
            double x when !double.IsNaN(x) && !double.IsInfinity(x) && x is >= int.MinValue and <= int.MaxValue => (int) x,
            _ => 0
        };
    }

    public static long ToLong(object value)
    {
        return value switch
        {
            byte x => x,
            short x => x,
            ushort x => x,
            int x => x,
            uint x => x,
            long x => x,
            float x when !float.IsNaN(x) && !float.IsInfinity(x) => (long) x,
            double x when !double.IsNaN(x) && !double.IsInfinity(x) => (long) x,
            _ => 0
        };
    }

    public static double ToDouble(object value)
    {
        return value switch
        {
            byte x => x,
            short x => x,
            ushort x => x,
            int x => x,
            uint x => x,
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
        switch (value)
        {
            case Guid guid:
                return guid;
            case byte[] bytes when bytes.Length == 16:
                return new Guid(bytes);
            case string text when Guid.TryParse(text, out var guid):
                return guid;
            case System.Collections.IEnumerable enumerable:
            {
                var bytes = enumerable.OfType<byte>().ToArray();
                return bytes.Length == 16 ? new Guid(bytes) : null;
            }
            default:
                return null;
        }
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
            if (objects.Length > 0 && objects.Length % 16 == 0 && objects.All(x => x is byte))
            {
                var rawBytes = new byte[objects.Length];
                for (var index = 0; index < objects.Length; index++)
                {
                    rawBytes[index] = (byte) objects[index];
                }

                return ToGuids(rawBytes);
            }

            return objects
                .SelectMany(ToGuids)
                .ToArray();
        }

        var guid = ToGuid(value);
        return guid is null ? [] : [guid.Value];
    }
}
