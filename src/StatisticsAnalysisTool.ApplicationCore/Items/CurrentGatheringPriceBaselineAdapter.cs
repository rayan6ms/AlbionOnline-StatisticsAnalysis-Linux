using System.Security.Cryptography;
using System.Text.Json;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public sealed record CurrentPriceCatalogKey(int Index, string? UniqueName);

/// <summary>Frozen certificate from a sealed owned prefix. It certifies the seed only, not later legacy price events.</summary>
public sealed class CurrentGatheringPriceBaselineCertificate
{
    internal CurrentGatheringPriceBaselineCertificate(CurrentPriceReplayRecovery source, GatheringPriceBaseline baseline,
        IReadOnlyList<CurrentPriceCatalogKey> catalog)
    { Source = source; Baseline = baseline; Catalog = catalog; }
    public CurrentPriceReplayRecovery Source { get; }
    public GatheringPriceBaseline Baseline { get; }
    public IReadOnlyList<CurrentPriceCatalogKey> Catalog { get; }
}

/// <summary>Fixture-only pre-capture seed. Rejects incompatible name/quality/list states instead of normalizing current prices.</summary>
public static class CurrentGatheringPriceBaselineAdapter
{
    internal static string Fingerprint(IEnumerable<CurrentPriceCatalogKey> catalog)
        => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(catalog.Select(x => new { x.Index, x.UniqueName }))));

    internal static CurrentGatheringPriceBaselineCertificate Certify(CurrentPriceReplayRecovery source,
        CurrentItemUserDataCatalog catalog, DateTimeOffset captureStartedAt)
    {
        var keys = Array.AsReadOnly(catalog.Items.Select(x => new CurrentPriceCatalogKey(x.Metadata.Index, x.Metadata.UniqueName)).ToArray());
        if (source.ContractVersion != CurrentEstimatedPriceIngress.ContractVersion || !ServerUserDataSwitchSequence.IsKnown(source.Scope.Server)
            || source.CatalogFingerprint != Fingerprint(keys) || source.Checkpoint.Gaps != CurrentPriceReplayGap.None
            || source.Checkpoint.RequiresRecovery || source.Checkpoint.CaptureStartedAt is not { } prefixCapture
            || prefixCapture >= captureStartedAt || source.Checkpoint.LastSnapshotCaptureSequence < source.Checkpoint.LastEventCaptureSequence
            || source.ItemAssignments is null || source.ItemAssignments.Count != keys.Count)
            throw new InvalidOperationException("A baseline requires a complete gap-free owned prefix sealed before a distinct capture.");
        var rows = new List<GatheringPriceObservation>();
        var byName = new Dictionary<string, CurrentPriceRecoveryQuality[]>(StringComparer.Ordinal);
        for (var ordinal = 0; ordinal < keys.Count; ordinal++)
        {
            var assignment = source.ItemAssignments[ordinal];
            if (assignment.CatalogOrdinal != ordinal || assignment.ValueOrdinal < 0 || assignment.ValueOrdinal >= source.Values.Count)
                throw new InvalidOperationException("The baseline must retain every exact item assignment.");
            var key = keys[ordinal];
            if (string.IsNullOrWhiteSpace(key.UniqueName))
                throw new InvalidOperationException("The Gathering seed format cannot represent blank catalog names.");
            var values = assignment.ValueOrdinal is { } index ? source.Values[index].Values.ToArray() : [];
            if (values.Any(x => x.Timestamp.Kind != DateTimeKind.Utc || new DateTimeOffset(x.Timestamp) > captureStartedAt
                || x.MarketValueInternal <= 0 || !Enum.IsDefined(x.Quality)) || values.Select(x => x.Quality).Distinct().Count() != values.Length)
                throw new InvalidOperationException("The Gathering seed cannot normalize unknown time, nonpositive values or duplicate/undefined qualities.");
            if (byName.TryGetValue(key.UniqueName, out var prior))
            {
                if (!prior.SequenceEqual(values))
                    throw new InvalidOperationException("Name-keyed Gathering prices cannot represent distinct assigned lists for duplicate item names.");
                continue;
            }
            byName.Add(key.UniqueName, values);
            rows.AddRange(values.Select(x => new GatheringPriceObservation(key.UniqueName, x.Quality, x.MarketValueInternal, new(x.Timestamp))));
        }
        return new(source, new(source.Scope.Server, captureStartedAt, Array.AsReadOnly(rows.ToArray())), keys);
    }

    /// <summary>The supplied catalog is the actual caller-owned Gathering provider contract, in source order. No production registration.</summary>
    public static Task<bool> SeedAsync(GatheringSessionHost host, CurrentGatheringPriceBaselineCertificate certificate,
        IReadOnlyList<CurrentPriceCatalogKey> gatheringCatalog, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host); ArgumentNullException.ThrowIfNull(certificate); ArgumentNullException.ThrowIfNull(gatheringCatalog);
        cancellationToken.ThrowIfCancellationRequested();
        if (!certificate.Catalog.SequenceEqual(gatheringCatalog) || Fingerprint(gatheringCatalog) != certificate.Source.CatalogFingerprint)
            throw new ArgumentException("The Gathering seed must use the certified ordered raw catalog.", nameof(gatheringCatalog));
        return host.SeedPricesAsync(certificate.Baseline, cancellationToken);
    }
}
