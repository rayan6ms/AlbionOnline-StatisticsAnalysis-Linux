using System.Buffers;

namespace StatisticsAnalysisTool.PhotonPackageParser;

internal sealed class PhotonFragmentAssembly : IDisposable
{
    private int[]? _fragmentOffsets;
    private int[]? _fragmentLengths;
    private byte[]? _totalPayload;
    private bool _payloadTransferred;

    public PhotonFragmentAssembly(int totalLength, int fragmentCount, long timestamp)
    {
        TotalLength = totalLength;
        FragmentCount = fragmentCount;
        _totalPayload = ArrayPool<byte>.Shared.Rent(totalLength);
        _fragmentOffsets = ArrayPool<int>.Shared.Rent(fragmentCount);
        _fragmentLengths = ArrayPool<int>.Shared.Rent(fragmentCount);
        Array.Fill(_fragmentOffsets, -1, 0, fragmentCount);
        LastSeenTimestamp = timestamp;
    }

    public int TotalLength { get; }

    public int FragmentCount { get; }

    public int ReceivedFragmentCount { get; private set; }

    public int ReceivedByteCount { get; private set; }

    public int MissingFragmentCount => FragmentCount - ReceivedFragmentCount;

    public byte[] TotalPayload => _totalPayload!;

    public byte[] DetachPayload()
    {
        _payloadTransferred = true;
        return _totalPayload!;
    }

    public void Dispose()
    {
        if (!_payloadTransferred && _totalPayload is not null)
        {
            ArrayPool<byte>.Shared.Return(_totalPayload);
        }

        _totalPayload = null;
        if (_fragmentOffsets is not null)
        {
            ArrayPool<int>.Shared.Return(_fragmentOffsets);
            _fragmentOffsets = null;
        }

        if (_fragmentLengths is not null)
        {
            ArrayPool<int>.Shared.Return(_fragmentLengths);
            _fragmentLengths = null;
        }
    }

    public long LastSeenTimestamp { get; private set; }

    public bool IsComplete => ReceivedFragmentCount == FragmentCount && ReceivedByteCount == TotalLength;

    public bool IsCompatible(int totalLength, int fragmentCount)
    {
        return TotalLength == totalLength && FragmentCount == fragmentCount;
    }

    public bool TryAddFragment(int fragmentNumber, int fragmentOffset, ReadOnlySpan<byte> payload, long timestamp)
    {
        if (fragmentNumber < 0 || fragmentNumber >= FragmentCount || fragmentOffset < 0 || payload.Length <= 0)
        {
            return false;
        }

        if (fragmentOffset > TotalLength || payload.Length > TotalLength - fragmentOffset)
        {
            return false;
        }

        LastSeenTimestamp = timestamp;

        int existingOffset = _fragmentOffsets![fragmentNumber];
        if (existingOffset >= 0)
        {
            return existingOffset == fragmentOffset && _fragmentLengths![fragmentNumber] == payload.Length;
        }

        int fragmentEnd = fragmentOffset + payload.Length;
        if (fragmentNumber > 0)
        {
            int previousOffset = _fragmentOffsets[fragmentNumber - 1];
            if (previousOffset >= 0 && previousOffset + _fragmentLengths![fragmentNumber - 1] > fragmentOffset)
            {
                return false;
            }
        }

        if (fragmentNumber < FragmentCount - 1)
        {
            int nextOffset = _fragmentOffsets[fragmentNumber + 1];
            if (nextOffset >= 0 && fragmentEnd > nextOffset)
            {
                return false;
            }
        }

        payload.CopyTo(_totalPayload.AsSpan(fragmentOffset, payload.Length));
        _fragmentOffsets[fragmentNumber] = fragmentOffset;
        _fragmentLengths![fragmentNumber] = payload.Length;
        ReceivedFragmentCount++;
        ReceivedByteCount += payload.Length;
        return true;
    }
}