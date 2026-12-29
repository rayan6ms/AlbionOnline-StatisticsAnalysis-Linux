using StatisticsAnalysisTool.Protocol18.Photon;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Runtime.InteropServices;
using System.Text;

namespace StatisticsAnalysisTool.Protocol18;

public static class Protocol18Deserializer
{
    private const byte MaxSlimCustomTypeCode = 228;
    private const int MaxRecursionDepth = 64;
    private const int MaxNestedArrayDepth = 16;
    private const int MaxDictionaryCacheEntries = 4096;

    private static readonly object BoxedFalse = false;
    private static readonly object BoxedTrue = true;
    private static readonly object BoxedShortZero = (short) 0;
    private static readonly object BoxedIntZero = 0;
    private static readonly object BoxedLongZero = 0L;
    private static readonly object BoxedFloatZero = 0f;
    private static readonly object BoxedDoubleZero = 0d;
    private static readonly object BoxedByteZero = (byte) 0;

    private static readonly ConcurrentDictionary<(Type KeyType, Type ValueType), Type> DictionaryTypeCache = new();
    private static readonly ConcurrentDictionary<Type, Func<int, IDictionary>> DictionaryFactoryCache = new();

    private static readonly byte[] BoolMasks =
    [
        1,
        2,
        4,
        8,
        16,
        32,
        64,
        128
    ];

    private delegate TResult ReaderDeserializer<TResult>(ref Protocol18Reader input);
    private delegate TResult StatefulReaderDeserializer<TState, TResult>(ref Protocol18Reader input, TState state);

    public static object? Deserialize(Protocol18Stream input)
    {
        return DeserializeFromStream(input, Deserialize);
    }

    public static object? Deserialize(ReadOnlySpan<byte> input)
    {
        Protocol18Reader reader = new(input);
        return Deserialize(ref reader);
    }

    public static object? Deserialize(Protocol18Stream input, byte typeCode)
    {
        return DeserializeFromStream(input, typeCode, Deserialize);
    }

    public static object? Deserialize(ReadOnlySpan<byte> input, byte typeCode)
    {
        Protocol18Reader reader = new(input);
        return Deserialize(ref reader, typeCode);
    }

    public static OperationRequest DeserializeOperationRequest(Protocol18Stream input)
    {
        return DeserializeFromStream(input, DeserializeOperationRequest);
    }

    public static OperationRequest DeserializeOperationRequest(ReadOnlySpan<byte> input)
    {
        Protocol18Reader reader = new(input);
        return DeserializeOperationRequest(ref reader);
    }

    public static OperationResponse DeserializeOperationResponse(Protocol18Stream input)
    {
        return DeserializeFromStream(input, DeserializeOperationResponse);
    }

    public static OperationResponse DeserializeOperationResponse(ReadOnlySpan<byte> input)
    {
        Protocol18Reader reader = new(input);
        return DeserializeOperationResponse(ref reader);
    }

    public static EventData DeserializeEventData(Protocol18Stream input)
    {
        return DeserializeFromStream(input, DeserializeEventData);
    }

    public static EventData DeserializeEventData(ReadOnlySpan<byte> input)
    {
        Protocol18Reader reader = new(input);
        return DeserializeEventData(ref reader);
    }

    public static short DeserializeShort(Protocol18Stream input)
    {
        return DeserializeFromStream(input, DeserializeShort);
    }

    public static short DeserializeShort(ReadOnlySpan<byte> input)
    {
        Protocol18Reader reader = new(input);
        return DeserializeShort(ref reader);
    }

    private static TResult DeserializeFromStream<TResult>(
        Protocol18Stream input,
        ReaderDeserializer<TResult> deserialize)
    {
        Protocol18Reader reader = new(input.RemainingSpan);

        try
        {
            return deserialize(ref reader);
        }
        finally
        {
            input.Advance(reader.Position);
        }
    }

    private static TResult DeserializeFromStream<TState, TResult>(
        Protocol18Stream input,
        TState state,
        StatefulReaderDeserializer<TState, TResult> deserialize)
    {
        Protocol18Reader reader = new(input.RemainingSpan);

        try
        {
            return deserialize(ref reader, state);
        }
        finally
        {
            input.Advance(reader.Position);
        }
    }

    private static object? Deserialize(ref Protocol18Reader input)
    {
        return Deserialize(ref input, ReadByte(ref input));
    }

    private static object? Deserialize(ref Protocol18Reader input, byte typeCode)
    {
        input.EnterDepth(MaxRecursionDepth);
        try
        {
            if (typeCode >= (byte) Protocol18Type.CustomTypeSlim && typeCode <= MaxSlimCustomTypeCode)
            {
                return DeserializeCustomType(ref input, typeCode);
            }

            return (Protocol18Type) typeCode switch
            {
                Protocol18Type.Boolean => DeserializeBoolean(ref input),
                Protocol18Type.Byte => ReadByte(ref input),
                Protocol18Type.Short => DeserializeShort(ref input),
                Protocol18Type.Float => DeserializeFloat(ref input),
                Protocol18Type.Double => DeserializeDouble(ref input),
                Protocol18Type.String => DeserializeString(ref input),
                Protocol18Type.Null => null,
                Protocol18Type.CompressedInt => ReadCompressedInt32(ref input),
                Protocol18Type.CompressedLong => ReadCompressedInt64(ref input),
                Protocol18Type.Int1 => ReadInt1(ref input, signNegative: false),
                Protocol18Type.Int1Negative => ReadInt1(ref input, signNegative: true),
                Protocol18Type.Int2 => ReadInt2(ref input, signNegative: false),
                Protocol18Type.Int2Negative => ReadInt2(ref input, signNegative: true),
                Protocol18Type.Long1 => ReadLong1(ref input, signNegative: false),
                Protocol18Type.Long1Negative => ReadLong1(ref input, signNegative: true),
                Protocol18Type.Long2 => ReadLong2(ref input, signNegative: false),
                Protocol18Type.Long2Negative => ReadLong2(ref input, signNegative: true),
                Protocol18Type.Custom => DeserializeCustomType(ref input),
                Protocol18Type.Dictionary => DeserializeDictionary(ref input),
                Protocol18Type.Hashtable => DeserializeHashtable(ref input),
                Protocol18Type.ObjectArray => DeserializeObjectArray(ref input),
                Protocol18Type.OperationRequest => DeserializeOperationRequest(ref input),
                Protocol18Type.OperationResponse => DeserializeOperationResponse(ref input),
                Protocol18Type.EventData => DeserializeEventData(ref input),
                Protocol18Type.BooleanFalse => BoxedFalse,
                Protocol18Type.BooleanTrue => BoxedTrue,
                Protocol18Type.ShortZero => BoxedShortZero,
                Protocol18Type.IntZero => BoxedIntZero,
                Protocol18Type.LongZero => BoxedLongZero,
                Protocol18Type.FloatZero => BoxedFloatZero,
                Protocol18Type.DoubleZero => BoxedDoubleZero,
                Protocol18Type.ByteZero => BoxedByteZero,
                Protocol18Type.Array => DeserializeArrayInArray(ref input),
                Protocol18Type.BooleanArray => DeserializeBooleanArray(ref input),
                Protocol18Type.ByteArray => DeserializeByteArray(ref input),
                Protocol18Type.ShortArray => DeserializeShortArray(ref input),
                Protocol18Type.FloatArray => DeserializeFloatArray(ref input),
                Protocol18Type.DoubleArray => DeserializeDoubleArray(ref input),
                Protocol18Type.StringArray => DeserializeStringArray(ref input),
                Protocol18Type.CompressedIntArray => DeserializeCompressedIntArray(ref input),
                Protocol18Type.CompressedLongArray => DeserializeCompressedLongArray(ref input),
                Protocol18Type.CustomTypeArray => DeserializeCustomTypeArray(ref input),
                Protocol18Type.DictionaryArray => DeserializeDictionaryArray(ref input),
                Protocol18Type.HashtableArray => DeserializeHashtableArray(ref input),
                _ => throw new ArgumentException($"Protocol18 type code {typeCode} is not supported."),
            };
        }
        finally
        {
            input.ExitDepth();
        }
    }

    private static OperationRequest DeserializeOperationRequest(ref Protocol18Reader input)
    {
        byte operationCode = ReadByte(ref input);
        Dictionary<byte, object> parameters = DeserializeParameterTable(ref input);

        return new OperationRequest(operationCode, parameters);
    }

    private static OperationResponse DeserializeOperationResponse(ref Protocol18Reader input)
    {
        byte operationCode = ReadByte(ref input);
        short returnCode = DeserializeShort(ref input);
        string debugMessage = Deserialize(ref input, ReadByte(ref input)) as string ?? string.Empty;
        Dictionary<byte, object> parameters = DeserializeParameterTable(ref input);

        return new OperationResponse(operationCode, returnCode, debugMessage, parameters);
    }

    private static EventData DeserializeEventData(ref Protocol18Reader input)
    {
        byte code = ReadByte(ref input);
        Dictionary<byte, object> parameters = DeserializeParameterTable(ref input);

        return new EventData(code, parameters);
    }

    private static short DeserializeShort(ref Protocol18Reader input)
    {
        return BinaryPrimitives.ReadInt16LittleEndian(input.ReadSpan(sizeof(short)));
    }

    private static bool DeserializeBoolean(ref Protocol18Reader input)
    {
        return ReadByte(ref input) != 0;
    }

    private static float DeserializeFloat(ref Protocol18Reader input)
    {
        return BinaryPrimitives.ReadSingleLittleEndian(input.ReadSpan(sizeof(float)));
    }

    private static double DeserializeDouble(ref Protocol18Reader input)
    {
        return BinaryPrimitives.ReadDoubleLittleEndian(input.ReadSpan(sizeof(double)));
    }

    private static string DeserializeString(ref Protocol18Reader input)
    {
        int stringLength = checked((int) ReadCompressedUInt32(ref input));
        if (stringLength == 0)
        {
            return string.Empty;
        }

        return Encoding.UTF8.GetString(input.ReadSpan(stringLength));
    }

    private static byte[] DeserializeByteArray(ref Protocol18Reader input)
    {
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        if (arrayLength == 0)
        {
            return [];
        }

        ReadOnlySpan<byte> source = input.ReadSpan(arrayLength);
        return source.ToArray();
    }

    private static short[] DeserializeShortArray(ref Protocol18Reader input)
    {
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        if (arrayLength == 0)
        {
            return [];
        }

        int byteLength = checked(arrayLength * sizeof(short));
        ReadOnlySpan<byte> source = input.ReadSpan(byteLength);
        var array = new short[arrayLength];
        if (BitConverter.IsLittleEndian)
        {
            source.CopyTo(MemoryMarshal.AsBytes(array.AsSpan()));
        }
        else
        {
            for (int i = 0; i < arrayLength; i++)
            {
                array[i] = BinaryPrimitives.ReadInt16LittleEndian(source.Slice(i * sizeof(short), sizeof(short)));
            }
        }

        return array;
    }

    private static float[] DeserializeFloatArray(ref Protocol18Reader input)
    {
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        if (arrayLength == 0)
        {
            return [];
        }

        int byteLength = checked(arrayLength * sizeof(float));
        ReadOnlySpan<byte> source = input.ReadSpan(byteLength);
        var array = new float[arrayLength];
        if (BitConverter.IsLittleEndian)
        {
            source.CopyTo(MemoryMarshal.AsBytes(array.AsSpan()));
        }
        else
        {
            for (int i = 0; i < arrayLength; i++)
            {
                array[i] = BinaryPrimitives.ReadSingleLittleEndian(source.Slice(i * sizeof(float), sizeof(float)));
            }
        }

        return array;
    }

    private static double[] DeserializeDoubleArray(ref Protocol18Reader input)
    {
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        if (arrayLength == 0)
        {
            return [];
        }

        int byteLength = checked(arrayLength * sizeof(double));
        ReadOnlySpan<byte> source = input.ReadSpan(byteLength);
        var array = new double[arrayLength];
        if (BitConverter.IsLittleEndian)
        {
            source.CopyTo(MemoryMarshal.AsBytes(array.AsSpan()));
        }
        else
        {
            for (int i = 0; i < arrayLength; i++)
            {
                array[i] = BinaryPrimitives.ReadDoubleLittleEndian(source.Slice(i * sizeof(double), sizeof(double)));
            }
        }

        return array;
    }

    private static bool[] DeserializeBooleanArray(ref Protocol18Reader input)
    {
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        if (arrayLength == 0)
        {
            return [];
        }

        int fullByteCount = arrayLength / 8;
        int requiredBytes = fullByteCount + ((arrayLength & 7) != 0 ? 1 : 0);
        input.EnsureRemaining(requiredBytes);

        var array = new bool[arrayLength];
        int index = 0;

        for (int i = 0; i < fullByteCount; i++)
        {
            byte value = ReadByte(ref input);
            array[index++] = (value & 1) == 1;
            array[index++] = (value & 2) == 2;
            array[index++] = (value & 4) == 4;
            array[index++] = (value & 8) == 8;
            array[index++] = (value & 16) == 16;
            array[index++] = (value & 32) == 32;
            array[index++] = (value & 64) == 64;
            array[index++] = (value & 128) == 128;
        }

        if (index < arrayLength)
        {
            byte value = ReadByte(ref input);
            int bitIndex = 0;
            while (index < arrayLength)
            {
                array[index++] = (value & BoolMasks[bitIndex]) == BoolMasks[bitIndex];
                bitIndex++;
            }
        }

        return array;
    }

    private static string[] DeserializeStringArray(ref Protocol18Reader input)
    {
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        input.EnsureRemaining(arrayLength);
        var array = new string[arrayLength];
        for (int i = 0; i < arrayLength; i++)
        {
            array[i] = DeserializeString(ref input);
        }

        return array;
    }

    private static int[] DeserializeCompressedIntArray(ref Protocol18Reader input)
    {
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        input.EnsureRemaining(arrayLength);
        var array = new int[arrayLength];
        for (int i = 0; i < arrayLength; i++)
        {
            array[i] = ReadCompressedInt32(ref input);
        }

        return array;
    }

    private static long[] DeserializeCompressedLongArray(ref Protocol18Reader input)
    {
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        input.EnsureRemaining(arrayLength);
        var array = new long[arrayLength];
        for (int i = 0; i < arrayLength; i++)
        {
            array[i] = ReadCompressedInt64(ref input);
        }

        return array;
    }

    private static object[] DeserializeObjectArray(ref Protocol18Reader input)
    {
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        input.EnsureRemaining(arrayLength);
        var array = new object[arrayLength];
        for (int i = 0; i < arrayLength; i++)
        {
            array[i] = Deserialize(ref input)!;
        }

        return array;
    }

    private static Hashtable[] DeserializeHashtableArray(ref Protocol18Reader input)
    {
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        input.EnsureRemaining(arrayLength);
        var array = new Hashtable[arrayLength];
        for (int i = 0; i < arrayLength; i++)
        {
            array[i] = DeserializeHashtable(ref input);
        }

        return array;
    }

    private static IDictionary[] DeserializeDictionaryArray(ref Protocol18Reader input)
    {
        Type dictionaryType = DeserializeDictionaryType(ref input, out Protocol18Type keyTypeCode, out Protocol18Type valueTypeCode);
        Func<int, IDictionary> factory = GetDictionaryFactory(dictionaryType);
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        input.EnsureRemaining(arrayLength);
        var array = (IDictionary[]) Array.CreateInstance(dictionaryType, arrayLength);

        for (int i = 0; i < arrayLength; i++)
        {
            int size = checked((int) ReadCompressedUInt32(ref input));
            ValidateDictionaryCapacity(ref input, size, keyTypeCode, valueTypeCode);
            IDictionary dictionary = factory(size);
            DeserializeDictionaryElements(ref input, dictionary, size, keyTypeCode, valueTypeCode);
            array[i] = dictionary;
        }

        return array;
    }

    private static Array? DeserializeArrayInArray(ref Protocol18Reader input)
    {
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        input.EnsureRemaining(arrayLength);
        Array? result = null;
        Type? resultType = null;

        for (int i = 0; i < arrayLength; i++)
        {
            object? value = Deserialize(ref input);
            if (value is not Array nestedArray)
            {
                continue;
            }

            if (result == null)
            {
                resultType = nestedArray.GetType();
                result = Array.CreateInstance(resultType, arrayLength);
            }

            if (resultType != null && resultType.IsAssignableFrom(nestedArray.GetType()))
            {
                result.SetValue(nestedArray, i);
            }
        }

        return result;
    }

    private static Hashtable DeserializeHashtable(ref Protocol18Reader input)
    {
        int size = checked((int) ReadCompressedUInt32(ref input));
        input.EnsureRemaining(checked(size * 2));
        var output = new Hashtable(size);

        for (int i = 0; i < size; i++)
        {
            object? key = Deserialize(ref input);
            object? value = Deserialize(ref input);
            if (key != null)
            {
                output[key] = value;
            }
        }

        return output;
    }

    private static IDictionary DeserializeDictionary(ref Protocol18Reader input)
    {
        Type dictionaryType = DeserializeDictionaryType(ref input, out Protocol18Type keyTypeCode, out Protocol18Type valueTypeCode);
        int size = checked((int) ReadCompressedUInt32(ref input));
        ValidateDictionaryCapacity(ref input, size, keyTypeCode, valueTypeCode);
        IDictionary dictionary = GetDictionaryFactory(dictionaryType)(size);
        DeserializeDictionaryElements(ref input, dictionary, size, keyTypeCode, valueTypeCode);
        return dictionary;
    }

    private static void ValidateDictionaryCapacity(
        ref Protocol18Reader input,
        int size,
        Protocol18Type keyTypeCode,
        Protocol18Type valueTypeCode)
    {
        if (size == 0)
        {
            return;
        }

        int minKeyBytes = GetMinSerializedSize(keyTypeCode);
        if (minKeyBytes == 0 && size > 1)
        {
            throw new InvalidDataException($"Protocol18 dictionary with zero-length key type '{keyTypeCode}' cannot contain {size} entries.");
        }

        int minEntryBytes = minKeyBytes + GetMinSerializedSize(valueTypeCode);
        if (minEntryBytes > 0)
        {
            input.EnsureRemaining(checked(size * minEntryBytes));
        }
    }

    private static int GetMinSerializedSize(Protocol18Type typeCode)
    {
        return typeCode switch
        {
            Protocol18Type.Null or
            Protocol18Type.BooleanFalse or
            Protocol18Type.BooleanTrue or
            Protocol18Type.ShortZero or
            Protocol18Type.IntZero or
            Protocol18Type.LongZero or
            Protocol18Type.FloatZero or
            Protocol18Type.DoubleZero or
            Protocol18Type.ByteZero => 0,
            Protocol18Type.Short => sizeof(short),
            Protocol18Type.Float => sizeof(float),
            Protocol18Type.Double => sizeof(double),
            Protocol18Type.Int2 or Protocol18Type.Int2Negative or Protocol18Type.Long2 or Protocol18Type.Long2Negative => sizeof(ushort),
            _ => 1,
        };
    }

    private static void DeserializeDictionaryElements(ref Protocol18Reader input, IDictionary dictionary, int size, Protocol18Type keyTypeCode, Protocol18Type valueTypeCode)
    {
        for (int i = 0; i < size; i++)
        {
            object? key = keyTypeCode == Protocol18Type.Unknown
                ? Deserialize(ref input)
                : Deserialize(ref input, (byte) keyTypeCode);
            object? value = valueTypeCode == Protocol18Type.Unknown
                ? Deserialize(ref input)
                : Deserialize(ref input, (byte) valueTypeCode);

            if (key != null)
            {
                dictionary.Add(key, value);
            }
        }
    }

    private static Type DeserializeDictionaryType(ref Protocol18Reader input, out Protocol18Type keyTypeCode, out Protocol18Type valueTypeCode)
    {
        keyTypeCode = (Protocol18Type) ReadByte(ref input);
        valueTypeCode = (Protocol18Type) ReadByte(ref input);

        Type keyType = keyTypeCode == Protocol18Type.Unknown
            ? typeof(object)
            : GetAllowedDictionaryKeyType(keyTypeCode);

        Type valueType = valueTypeCode switch
        {
            Protocol18Type.Unknown => typeof(object),
            Protocol18Type.Dictionary => DeserializeDictionaryType(ref input),
            Protocol18Type.Array => GetDictionaryArrayType(ref input),
            Protocol18Type.ObjectArray => typeof(object[]),
            Protocol18Type.HashtableArray => typeof(Hashtable[]),
            _ => GetClrArrayType(valueTypeCode),
        };

        if (valueTypeCode == Protocol18Type.Array)
        {
            valueTypeCode = Protocol18Type.Unknown;
        }

        return GetCachedDictionaryType(keyType, valueType);
    }

    private static Type DeserializeDictionaryType(ref Protocol18Reader input)
    {
        input.EnterDepth(MaxRecursionDepth);
        try
        {
            Protocol18Type keyTypeCode = (Protocol18Type) ReadByte(ref input);
            Protocol18Type valueTypeCode = (Protocol18Type) ReadByte(ref input);

            Type keyType = keyTypeCode == Protocol18Type.Unknown
                ? typeof(object)
                : GetAllowedDictionaryKeyType(keyTypeCode);

            Type valueType = valueTypeCode switch
            {
                Protocol18Type.Unknown => typeof(object),
                Protocol18Type.Dictionary => DeserializeDictionaryType(ref input),
                Protocol18Type.Array => GetDictionaryArrayType(ref input),
                _ => GetClrArrayType(valueTypeCode),
            };

            return GetCachedDictionaryType(keyType, valueType);
        }
        finally
        {
            input.ExitDepth();
        }
    }

    private static Type GetCachedDictionaryType(Type keyType, Type valueType)
    {
        var key = (keyType, valueType);
        if (DictionaryTypeCache.TryGetValue(key, out Type? cached))
        {
            return cached;
        }

        Type created = typeof(Dictionary<,>).MakeGenericType(keyType, valueType);
        if (DictionaryTypeCache.Count < MaxDictionaryCacheEntries)
        {
            DictionaryTypeCache.TryAdd(key, created);
        }

        return created;
    }

    private static Func<int, IDictionary> GetDictionaryFactory(Type dictionaryType)
    {
        if (DictionaryFactoryCache.TryGetValue(dictionaryType, out Func<int, IDictionary>? cached))
        {
            return cached;
        }

        if (DictionaryFactoryCache.Count < MaxDictionaryCacheEntries)
        {
            var ctor = dictionaryType.GetConstructor([typeof(int)])
                ?? throw new InvalidOperationException($"Could not create dictionary type '{dictionaryType}'.");
            var capacityParam = Expression.Parameter(typeof(int), "capacity");
            var body = Expression.Convert(Expression.New(ctor, capacityParam), typeof(IDictionary));
            var compiled = Expression.Lambda<Func<int, IDictionary>>(body, capacityParam).Compile();
            DictionaryFactoryCache.TryAdd(dictionaryType, compiled);
            return compiled;
        }

        return capacity => (IDictionary) (Activator.CreateInstance(dictionaryType, capacity)
            ?? throw new InvalidOperationException($"Could not create dictionary type '{dictionaryType}'."));
    }

    private static Type GetDictionaryArrayType(ref Protocol18Reader input)
    {
        Protocol18Type typeCode = (Protocol18Type) ReadByte(ref input);
        int nestedArrayDepth = 0;

        while (typeCode == Protocol18Type.Array)
        {
            nestedArrayDepth++;
            if (nestedArrayDepth > MaxNestedArrayDepth)
            {
                throw new InvalidDataException($"Protocol18 nested array depth exceeded maximum of {MaxNestedArrayDepth}.");
            }

            typeCode = (Protocol18Type) ReadByte(ref input);
        }

        Type arrayType = GetClrArrayType(typeCode).MakeArrayType();
        for (int i = 0; i < nestedArrayDepth; i++)
        {
            arrayType = arrayType.MakeArrayType();
        }

        return arrayType;
    }

    private static Type GetAllowedDictionaryKeyType(Protocol18Type typeCode)
    {
        return typeCode switch
        {
            Protocol18Type.Byte or Protocol18Type.ByteZero => typeof(byte),
            Protocol18Type.Short or Protocol18Type.ShortZero => typeof(short),
            Protocol18Type.Float or Protocol18Type.FloatZero => typeof(float),
            Protocol18Type.Double or Protocol18Type.DoubleZero => typeof(double),
            Protocol18Type.String => typeof(string),
            Protocol18Type.CompressedInt or Protocol18Type.Int1 or Protocol18Type.Int1Negative or Protocol18Type.Int2 or Protocol18Type.Int2Negative or Protocol18Type.IntZero => typeof(int),
            Protocol18Type.CompressedLong or Protocol18Type.Long1 or Protocol18Type.Long1Negative or Protocol18Type.Long2 or Protocol18Type.Long2Negative or Protocol18Type.LongZero => typeof(long),
            _ => throw new InvalidDataException($"Protocol18 type '{typeCode}' is not valid as a dictionary key."),
        };
    }

    private static Type GetClrArrayType(Protocol18Type typeCode)
    {
        return typeCode switch
        {
            Protocol18Type.Boolean or Protocol18Type.BooleanFalse or Protocol18Type.BooleanTrue => typeof(bool),
            Protocol18Type.Byte or Protocol18Type.ByteZero => typeof(byte),
            Protocol18Type.Short or Protocol18Type.ShortZero => typeof(short),
            Protocol18Type.Float or Protocol18Type.FloatZero => typeof(float),
            Protocol18Type.Double or Protocol18Type.DoubleZero => typeof(double),
            Protocol18Type.String => typeof(string),
            Protocol18Type.CompressedInt or Protocol18Type.Int1 or Protocol18Type.Int1Negative or Protocol18Type.Int2 or Protocol18Type.Int2Negative or Protocol18Type.IntZero => typeof(int),
            Protocol18Type.CompressedLong or Protocol18Type.Long1 or Protocol18Type.Long1Negative or Protocol18Type.Long2 or Protocol18Type.Long2Negative or Protocol18Type.LongZero => typeof(long),
            Protocol18Type.Hashtable => typeof(Hashtable),
            Protocol18Type.OperationRequest => typeof(OperationRequest),
            Protocol18Type.OperationResponse => typeof(OperationResponse),
            Protocol18Type.EventData => typeof(EventData),
            Protocol18Type.BooleanArray => typeof(bool[]),
            Protocol18Type.ByteArray => typeof(byte[]),
            Protocol18Type.ShortArray => typeof(short[]),
            Protocol18Type.FloatArray => typeof(float[]),
            Protocol18Type.DoubleArray => typeof(double[]),
            Protocol18Type.StringArray => typeof(string[]),
            Protocol18Type.ObjectArray => typeof(object[]),
            Protocol18Type.HashtableArray => typeof(Hashtable[]),
            Protocol18Type.CompressedIntArray => typeof(int[]),
            Protocol18Type.CompressedLongArray => typeof(long[]),
            _ => throw new InvalidDataException($"Protocol18 type '{typeCode}' cannot be mapped to a CLR array type."),
        };
    }

    private static Dictionary<byte, object> DeserializeParameterTable(ref Protocol18Reader input)
    {
        int size = ReadByte(ref input);
        var parameters = new Dictionary<byte, object>(size);
        for (int i = 0; i < size; i++)
        {
            byte key = ReadByte(ref input);
            byte valueTypeCode = ReadByte(ref input);
            parameters[key] = Deserialize(ref input, valueTypeCode)!;
        }

        return parameters;
    }

    private static Protocol18CustomType DeserializeCustomType(ref Protocol18Reader input, byte slimTypeCode = 0)
    {
        byte typeCode = slimTypeCode == 0
            ? ReadByte(ref input)
            : (byte) (slimTypeCode - (byte) Protocol18Type.CustomTypeSlim);
        int length = checked((int) ReadCompressedUInt32(ref input));
        byte[] data = ReadBytes(ref input, length);

        return new Protocol18CustomType(typeCode, data);
    }

    private static Protocol18CustomType[] DeserializeCustomTypeArray(ref Protocol18Reader input)
    {
        int arrayLength = checked((int) ReadCompressedUInt32(ref input));
        byte typeCode = ReadByte(ref input);
        input.EnsureRemaining(arrayLength);
        var array = new Protocol18CustomType[arrayLength];

        for (int i = 0; i < arrayLength; i++)
        {
            int length = checked((int) ReadCompressedUInt32(ref input));
            byte[] data = ReadBytes(ref input, length);
            array[i] = new Protocol18CustomType(typeCode, data);
        }

        return array;
    }

    private static int ReadInt1(ref Protocol18Reader input, bool signNegative)
    {
        int value = ReadByte(ref input);
        return signNegative ? -value : value;
    }

    private static int ReadInt2(ref Protocol18Reader input, bool signNegative)
    {
        int value = ReadUShort(ref input);
        return signNegative ? -value : value;
    }

    private static long ReadLong1(ref Protocol18Reader input, bool signNegative)
    {
        long value = ReadByte(ref input);
        return signNegative ? -value : value;
    }

    private static long ReadLong2(ref Protocol18Reader input, bool signNegative)
    {
        long value = ReadUShort(ref input);
        return signNegative ? -value : value;
    }

    private static int ReadCompressedInt32(ref Protocol18Reader input)
    {
        return DecodeZigZag32(ReadCompressedUInt32(ref input));
    }

    private static long ReadCompressedInt64(ref Protocol18Reader input)
    {
        return DecodeZigZag64(ReadCompressedUInt64(ref input));
    }

    private static uint ReadCompressedUInt32(ref Protocol18Reader input)
    {
        uint value = 0;
        int shift = 0;

        while (shift != 35)
        {
            byte current = ReadByte(ref input);
            value |= (uint) (current & 0x7F) << shift;
            shift += 7;

            if ((current & 0x80) == 0)
            {
                return value;
            }
        }

        return value;
    }

    private static ulong ReadCompressedUInt64(ref Protocol18Reader input)
    {
        ulong value = 0;
        int shift = 0;

        while (shift != 70)
        {
            byte current = ReadByte(ref input);
            value |= (ulong) (current & 0x7F) << shift;
            shift += 7;

            if ((current & 0x80) == 0)
            {
                return value;
            }
        }

        return value;
    }

    private static ushort ReadUShort(ref Protocol18Reader input)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(input.ReadSpan(sizeof(ushort)));
    }

    private static byte ReadByte(ref Protocol18Reader input)
    {
        return input.ReadByte();
    }

    private static byte[] ReadBytes(ref Protocol18Reader input, int length)
    {
        if (length == 0)
        {
            return [];
        }

        return input.ReadSpan(length).ToArray();
    }

    private static int DecodeZigZag32(uint value)
    {
        return (int) ((value >> 1) ^ (0u - (value & 1u)));
    }

    private static long DecodeZigZag64(ulong value)
    {
        return (long) ((value >> 1) ^ (0UL - (value & 1UL)));
    }
}

internal sealed class Protocol18CustomType(byte typeCode, byte[] data)
{
    public byte TypeCode { get; } = typeCode;

    public byte[] Data { get; } = data;

    public override string ToString()
    {
        return $"Protocol18CustomType({TypeCode}, {Data.Length} bytes)";
    }
}
