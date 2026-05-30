using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public sealed record DashboardMobsPresentationContext(Func<DashboardMobCatalog?> Catalog, TimeZoneInfo Zone,
    Func<CultureInfo> Culture, Func<CultureInfo> DateCulture, Func<string?> ConfiguredCultureTag,
    Func<string, string> Translate, Func<string, string> GameTranslate);
public enum DashboardMobDetailGroup { Overview, Combat, Aggro, Spawn }
public sealed record DashboardMobRowSnapshot(Guid Id, DashboardMobItem Item, bool IsExpanded);
public sealed record DashboardMobsPresentationSnapshot(DashboardMobsSnapshot Statistics,
    IReadOnlyList<DashboardMobRowSnapshot> Rows, Guid? SelectedRowId);

/// <summary>
/// Serialized nonvisual WPF cache/row boundary. IDs stand for row object identity;
/// native selection/focus/virtualization still require platform acceptance.
/// </summary>
public sealed class DashboardMobsPresentation(DashboardMobsPresentationContext context)
{
    private DashboardMobCatalog? _catalog;
    private Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private int _count, _hash;
    private bool _hasHash;
    private double _hours = 1;
    private DashboardStatisticEntry[] _current = [], _previous = [];
    private string _search = "", _type = "", _faction = "";
    private DashboardMobsSnapshot? _stats;
    private DashboardMobRowSnapshot[] _rows = [];
    private Guid? _selected;

    public DashboardMobsPresentationSnapshot? Current => _stats is null ? null : new(_stats, Array.AsReadOnly(_rows), _selected);

    private bool EnsureCatalog()
    {
        var source = context.Catalog();
        if (source?.HasDashboardMetadata != true) throw new InvalidOperationException("Full current Dashboard mob metadata is required.");
        var raw = source.Entries;
        if (_count > 0 && _count == raw.Count) return false;
        var unique = raw.Where(x => !string.IsNullOrWhiteSpace(x.UniqueName))
            .GroupBy(x => x.UniqueName!, StringComparer.OrdinalIgnoreCase).Select(x => x.First()).ToArray();
        _catalog = source; // retain the full raw catalog's visual-name ambiguity
        _count = unique.Length;
        _names = unique.ToDictionary(x => x.UniqueName!, x =>
        {
            var name = source.Name(x, context.GameTranslate);
            return string.IsNullOrWhiteSpace(name) ? x.UniqueName! : name;
        }, StringComparer.OrdinalIgnoreCase);
        // Only a catalog rebuild normalizes filter selections/options.
        var options = Project(normalize: true);
        _type = options.SelectedMobTypeCategory; _faction = options.SelectedFaction;
        if (_stats is not null) _stats = _stats with
        { MobTypeCategoryFilters = options.MobTypeCategoryFilters, FactionFilters = options.FactionFilters };
        return true;
    }
    private DashboardMobsSnapshot Project(bool normalize = false) => Own(DashboardMobsProjection.FromEntries(_current, _previous, _hours,
        _catalog!, context.Zone, context.Culture(), context.Translate, context.GameTranslate, _search, _type, _faction,
        context.ConfiguredCultureTag(), context.DateCulture(), _names, normalize));

    public bool Update(IReadOnlyCollection<DashboardStatisticEntry> current, IReadOnlyCollection<DashboardStatisticEntry> previous, double hours)
    {
        var changed = EnsureCatalog();
        var hash = new HashCode(); hash.Add(hours);
        foreach (var row in current.Concat(previous))
        { hash.Add(row.SessionId); hash.Add(row.OccurredAtUtc); hash.Add(row.MobUniqueName, StringComparer.OrdinalIgnoreCase); }
        var value = hash.ToHashCode();
        if (!changed && _hasHash && value == _hash) return false;
        _hash = value; _hasHash = true; _hours = Math.Max(hours, 0);
        _current = current.ToArray(); _previous = previous.ToArray();
        _stats = Project(); RebuildRows(); return true;
    }
    public bool SetFilters(string? search, string? type, string? faction)
    {
        var changed = false;
        // WPF invokes ApplyListFilters for each changed setter independently.
        if (!string.Equals(_search, search ?? "", StringComparison.Ordinal))
        { _search = search ?? ""; ApplyFilters(); changed = true; }
        if (!string.Equals(_type, type ?? "", StringComparison.OrdinalIgnoreCase))
        { _type = type ?? ""; ApplyFilters(); changed = true; }
        if (!string.Equals(_faction, faction ?? "", StringComparison.OrdinalIgnoreCase))
        { _faction = faction ?? ""; ApplyFilters(); changed = true; }
        return changed;
    }
    private void ApplyFilters()
    {
        EnsureCatalog();
        var next = Project();
        _stats = _stats is null ? next : next with
        {
            TotalKillsSummary = _stats.TotalKillsSummary, MostKilledMob = _stats.MostKilledMob, LastKilledMob = _stats.LastKilledMob,
            MobTypeCategoryFilters = _stats.MobTypeCategoryFilters, FactionFilters = _stats.FactionFilters
        };
        RebuildRows();
    }
    public void RefreshLocalization()
    { _count = 0; _hasHash = false; EnsureCatalog(); ApplyFilters(); }
    private void RebuildRows()
    {
        _rows = _stats!.VisibleMobs.Select(x => new DashboardMobRowSnapshot(Guid.NewGuid(), x with
        { OverviewStats = [], CombatStats = [], AggroStats = [], SpawnStats = [] }, false)).ToArray();
        _selected = null;
    }
    public bool Select(Guid? rowId)
    {
        if (rowId.HasValue && !_rows.Any(x => x.Id == rowId)) return false;
        _selected = rowId; return true;
    }
    public bool Expand(Guid rowId, bool expanded)
    {
        var index = Array.FindIndex(_rows, x => x.Id == rowId); if (index < 0) return false;
        var rows = _rows.ToArray(); rows[index] = rows[index] with { IsExpanded = expanded }; _rows = rows; return true;
    }
    public IReadOnlyList<DashboardMobDetail>? Details(Guid rowId, DashboardMobDetailGroup group)
    {
        if (!Enum.IsDefined(group)) throw new ArgumentOutOfRangeException(nameof(group));
        var index = Array.FindIndex(_rows, x => x.Id == rowId); if (index < 0) return null;
        var row = _rows[index];
        IReadOnlyList<DashboardMobDetail> Get(DashboardMobItem item) => group switch
        { DashboardMobDetailGroup.Overview => item.OverviewStats, DashboardMobDetailGroup.Combat => item.CombatStats,
            DashboardMobDetailGroup.Aggro => item.AggroStats, _ => item.SpawnStats };
        var cached = Get(row.Item); if (cached.Count > 0) return cached;
        // Each detail group freezes localization/numbers at its first request,
        // independently of the row's already frozen display name and dates.
        var definition = _catalog!.Entries.First(x => x.UniqueName!.Equals(row.Item.UniqueName, StringComparison.OrdinalIgnoreCase));
        var fresh = DashboardMobsProjection.FromEntries([], [], _hours, new([definition]), context.Zone, context.Culture(),
            context.Translate, context.GameTranslate, configuredCultureTag: context.ConfiguredCultureTag(), dateCulture: context.DateCulture()).VisibleMobs.Single();
        cached = Array.AsReadOnly(Get(fresh).ToArray());
        var item = group switch
        { DashboardMobDetailGroup.Overview => row.Item with { OverviewStats = cached }, DashboardMobDetailGroup.Combat => row.Item with { CombatStats = cached },
            DashboardMobDetailGroup.Aggro => row.Item with { AggroStats = cached }, _ => row.Item with { SpawnStats = cached } };
        var rows = _rows.ToArray(); rows[index] = row with { Item = item }; _rows = rows; return cached;
    }
    private static DashboardMobsSnapshot Own(DashboardMobsSnapshot stats)
    {
        DashboardMobItem Item(DashboardMobItem x) => x with { OverviewStats = Array.AsReadOnly(x.OverviewStats.ToArray()),
            CombatStats = Array.AsReadOnly(x.CombatStats.ToArray()), AggroStats = Array.AsReadOnly(x.AggroStats.ToArray()), SpawnStats = Array.AsReadOnly(x.SpawnStats.ToArray()) };
        return stats with { MostKilledMob = Item(stats.MostKilledMob), LastKilledMob = Item(stats.LastKilledMob),
            VisibleMobs = Array.AsReadOnly(stats.VisibleMobs.Select(Item).ToArray()),
            MobTypeCategoryFilters = Array.AsReadOnly(stats.MobTypeCategoryFilters.ToArray()), FactionFilters = Array.AsReadOnly(stats.FactionFilters.ToArray()) };
    }
}
