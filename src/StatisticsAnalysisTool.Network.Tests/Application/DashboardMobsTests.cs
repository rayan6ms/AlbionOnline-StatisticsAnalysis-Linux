using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.DamageMeter;
using StatisticsAnalysisTool.GameFileData;
using StatisticsAnalysisTool.GameFileData.Models;
using StatisticsAnalysisTool.Localization;
using StatisticsAnalysisTool.Common.UserSettings;
using StatisticsAnalysisTool.Network.Tracking;
using Wpf = StatisticsAnalysisTool.Models;
using WpfEnums = StatisticsAnalysisTool.Enumerations;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture, NonParallelizable]
public partial class DashboardMobsTests
{
    private static readonly DateTime Now = new(2026, 10, 6, 12, 25, 0, DateTimeKind.Utc);
    private CultureInfo? _culture, _defaultCulture;
    private static readonly JsonSerializerOptions Json = new() { NumberHandling = JsonNumberHandling.AllowReadingFromString };
    [SetUp] public void SetUp() { _culture = CultureInfo.CurrentCulture; _defaultCulture = CultureInfo.DefaultThreadCurrentCulture; }
    [TearDown] public void TearDown()
    {
        CultureInfo.CurrentCulture = _culture!; CultureInfo.DefaultThreadCurrentCulture = _defaultCulture;
        SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag = "en-US";
        LocalizationController.Translate = x => x; LocalizationController.GameTranslate = x => x;
        GameData.FixtureJson = "[]";
    }
    private static DashboardStatisticEntry Entry(string name = "A", int type = 20, DateTime? time = null) => new()
    { MobUniqueName = name, ValueType = type, Value = 500, OccurredAtUtc = time ?? Now, MapType = 0, ClusterMode = 4 };
    private static Wpf.StatisticEntry Windows(DashboardStatisticEntry x) => new()
    { SessionId = x.SessionId, MobUniqueName = x.MobUniqueName, ValueType = (WpfEnums.ValueType)x.ValueType, Value = x.Value,
        OccurredAtUtc = x.OccurredAtUtc, MapType = (StatisticsAnalysisTool.Cluster.MapType)x.MapType,
        DungeonMode = (StatisticsAnalysisTool.Dungeon.DungeonMode)x.DungeonMode, ClusterMode = (WpfEnums.ClusterMode)x.ClusterMode };
    private static async Task<DashboardMobCatalog> Catalog(params DashboardMobDefinition[] mobs)
    {
        GameData.FixtureJson = JsonSerializer.Serialize(mobs); await MobsData.LoadDataAsync(); return new(mobs);
    }
    private static DashboardMobsSnapshot Project(DashboardMobCatalog catalog, DashboardStatisticEntry[]? rows = null,
        DashboardStatisticEntry[]? previous = null, double hours = 2, string? search = null, string? type = null, string? faction = null,
        string? tag = null) => DashboardMobsProjection.FromEntries(rows ?? [], previous ?? [], hours, catalog, TimeZoneInfo.Local,
            CultureInfo.CurrentCulture, LocalizationController.Translation, LocalizationController.GameTranslation, search, type, faction, tag,
            CultureInfo.DefaultThreadCurrentCulture ?? CultureInfo.CurrentCulture);
    private static void ItemMatches(DashboardMobItem actual, Wpf.DashboardMobListItem expected)
    {
        actual.Should().BeEquivalentTo(expected, x => x.Excluding(y => y.AvatarSource).Excluding(y => y.IsExpanded));
    }
    private static void Matches(DashboardMobsSnapshot actual, Wpf.BindingModel.DashboardMobsBindings expected)
    {
        actual.TotalKillsSummary.Should().BeEquivalentTo(expected.TotalKillsSummary, x => x.Excluding(y => y.ChangePercentageText));
        ItemMatches(actual.MostKilledMob, expected.MostKilledMob); ItemMatches(actual.LastKilledMob, expected.LastKilledMob);
        actual.VisibleMobs.Count.Should().Be(expected.VisibleMobs.Count);
        for (var i = 0; i < actual.VisibleMobs.Count; i++) ItemMatches(actual.VisibleMobs[i], expected.VisibleMobs[i]);
        actual.MobTypeCategoryFilters.Should().BeEquivalentTo(expected.MobTypeCategoryFilters, x => x.WithStrictOrdering());
        actual.FactionFilters.Should().BeEquivalentTo(expected.FactionFilters, x => x.WithStrictOrdering());
        actual.MobCountText.Should().Be(expected.MobCountText);
    }

    [TestCase(DashboardChartRangeUnit.Minute)] [TestCase(DashboardChartRangeUnit.Hour)] [TestCase(DashboardChartRangeUnit.Day)]
    public void Index_MatchesActualWindowsWholeLocalBucketsOrderEligibilityAndFilters(DashboardChartRangeUnit unit)
    {
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() }; var random = new Random(7351);
        var rows = Enumerable.Range(0, 600).Select(i => Entry(i % 6 == 0 ? " " : $"M{i}", i % 7 == 0 ? 18 : 20,
            Now.AddMinutes(-random.Next(4000))) with { SessionId = ids[i % 2], MapType = i % 13, DungeonMode = i % 12, ClusterMode = i % 8 }).ToList();
        rows.Add(Entry() with { OccurredAtUtc = default });
        var index = new DashboardMobsIndex(x => x.ToLocalTime()); foreach (var row in rows) index.Add(row);
        var oracle = new Wpf.DashboardStatisticsAggregator(new Wpf.DashboardStatistics { Entries = rows.Select(Windows).ToList() });
        var start = DashboardTimeBuckets.Align(Now.ToLocalTime(), unit);
        var buckets = Enumerable.Range(0, 10).Select(i => DashboardTimeBuckets.Add(start, -i, unit)).Concat([start]).ToArray();
        foreach (var session in new Guid?[] { null, ids[0], ids[1] })
        foreach (var content in new DashboardContentType?[] { null }.Concat(Enum.GetValues<DashboardContentType>().Select(x => (DashboardContentType?)x)))
            index.Get(buckets, unit, session, content).Select(x => (x.MobUniqueName, x.OccurredAtUtc)).Should().Equal(
                oracle.GetMobKillEntries(buckets, (WpfEnums.DashboardChartRangeUnit)unit, session, (Wpf.DashboardContentType?)content)
                    .Select(x => (x.MobUniqueName, x.OccurredAtUtc)));
    }

    [TestCase("en-US", "de-DE")] [TestCase("de-DE", "en-US")] [TestCase("tr-TR", "de-DE")]
    [TestCase("de-DE", null)] [TestCase("de-DE", "")]
    public async Task FullDetailsAndCatalog_MatchUntouchedWindowsSourcesAcrossIndependentCultures(string culture, string? configured)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture); CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag = configured!;
        LocalizationController.GameTranslate = x => x == "@A" ? "Localized alpha" : x;
        LocalizationController.Translate = x => x == "FAME" ? "Fame custom" : x;
        var mob = new DashboardMobDefinition { UniqueName = "A", NameLocatag = "@A", Avatar = "Boss.PNG", Tier = 5,
            MobTypeCategory = "hidemobMiniboss", Category = "wild_beast", Faction = "HERETIC", AttackType = "magicAttack", DangerState = "veryDangerous",
            Fame = 12500, AbilityPower = 1.125, HitPointsMax = 1500.5, EnergyMax = 1234.5, MoveSpeed = 2.25, EnergyReward = 42, MobValue = 321,
            AttackDamage = 1555.6, AttackRange = 4.2, AttackSpeed = 1.25, MeleeAttackDamageTime = 0.9, AttackMoveSpeed = 2.5,
            PhysicalArmor = 99.5, MagicResistance = 120, CrowdControlResistance = 1333.3, AttackCollisionRadius = 1.25,
            AggroRadius = 2, AlertRadius = 3, PursuitRadius = 4, RoamingRadius = 5, RoamingIdleTimeMin = 1.1, RoamingIdleTimeMax = 2.2,
            DamageAggroFactor = 1.234, HealingAggroFactor = 3.45, ShieldAggroFactor = 4.567, AggroDelayAfterSpawn = 1.2,
            RespawnTimeSecondsMin = 12, RespawnTimeSecondsMax = 12, MaxCharges = 7, TimePerChargeSeconds = 60,
            ChargesPerChargeUp = 2, ChargeUpChance = 0.12345, IgnoreDifficultyBonus = "true" };
        var catalog = await Catalog(mob, new() { UniqueName = "B", MobTypeCategory = "normal", Faction = "royal" },
            new() { UniqueName = "a", NameLocatag = "ignored duplicate" }, new() { UniqueName = " " });
        var rows = new[] { Entry("A", time: Now.AddMinutes(-1)), Entry("a"), Entry("Unknown", time: Now.AddMinutes(1)), Entry(" "), Entry("B", 18) };
        var previous = new[] { Entry(), Entry(), Entry() };
        var expected = new Wpf.BindingModel.DashboardMobsBindings(); expected.UpdateStatistics(rows.Select(Windows).ToArray(), previous.Select(Windows).ToArray(), 2);
        Matches(Project(catalog, rows, previous, tag: configured), expected);
        expected.VisibleMobs[0].OverviewStats.Should().HaveCount(8); expected.VisibleMobs[0].CombatStats.Should().HaveCount(9);
        expected.VisibleMobs[0].AggroStats.Should().HaveCount(9); expected.VisibleMobs[0].SpawnStats.Should().HaveCount(6);
    }

    [TestCase(null, null, null)] [TestCase(" ", null, null)] [TestCase(" alpha ", null, null)]
    [TestCase("ALPHA", null, null)] [TestCase("@A", "normal", null)] [TestCase(null, null, "HERETIC")]
    [TestCase(null, "missing", "missing")]
    public async Task ListFiltersKeepAllZeroKillCatalogRowsAndDoNotChangeSummary(string? search, string? type, string? faction)
    {
        LocalizationController.GameTranslate = x => x == "@A" ? "alpha" : x;
        var catalog = await Catalog(new() { UniqueName = "A", NameLocatag = "@A", MobTypeCategory = "normal", Faction = "heretic" },
            new() { UniqueName = "B", MobTypeCategory = "miniboss", Faction = "royal" });
        var rows = new[] { Entry("B"), Entry("Unknown"), Entry("Unknown"), Entry("A"), Entry("unknown") };
        var expected = new Wpf.BindingModel.DashboardMobsBindings
        { SearchText = search!, SelectedMobTypeCategory = type!, SelectedFaction = faction! };
        expected.UpdateStatistics(rows.Select(Windows).ToArray(), [], 0);
        // Pure projection represents a catalog rebuild. WPF only normalizes invalid selections on a rebuild.
        expected.RefreshLocalization();
        Matches(Project(catalog, rows, hours: 0, search: search, type: type, faction: faction), expected);
        expected.TotalKillsSummary.Value.Should().Be(5); expected.MostKilledMob.UniqueName.Should().Be("Unknown");
    }

    [TestCase(null, null, null)] [TestCase(1d, null, "false")] [TestCase(null, 2d, "1")]
    [TestCase(1d, 1d, " TRUE ")] [TestCase(1d, 1.00001, "invalid")]
    public async Task EmptyRowsNullableRangesBooleansAndMissingDefaultsMatchWindows(double? min, double? max, string? boolean)
    {
        var catalog = await Catalog(new DashboardMobDefinition { UniqueName = "A", RoamingIdleTimeMin = min, RoamingIdleTimeMax = max,
            RespawnTimeSecondsMin = min, RespawnTimeSecondsMax = max, IgnoreDifficultyBonus = boolean });
        var expected = new Wpf.BindingModel.DashboardMobsBindings(); expected.UpdateStatistics([], [], -1);
        Matches(Project(catalog, hours: -1), expected);
    }

    [Test]
    public async Task CatalogEnrichmentAmbiguityNameFallbackAndCloneOwnershipMatchWindows()
    {
        var mobs = new DashboardMobDefinition[] { new() { UniqueName = "A", Faction = "heretic", Avatar = "boss", NameLocatag = "@A" },
            new() { UniqueName = "B", Faction = "HERETIC", Avatar = "BOSS" },
            new() { UniqueName = "C", Faction = "f", Avatar = "a", NameLocatag = "@C" },
            new() { UniqueName = "D", Faction = "F", Avatar = "A", NameLocatag = "@D" }, new() { UniqueName = "E", Faction = "F", Avatar = "A" },
            new() { UniqueName = "F", Faction = " HERETIC", Avatar = "boss" } };
        var catalog = await Catalog(mobs);
        catalog.Entries.Select(x => x.NameLocatag).Should().Equal(MobsData.GetMobs().Select(x => x.NameLocatag));
        foreach (var translate in new Func<string, string>[] { x => x, x => x == "@MOB_B" ? "Direct" : x, x => x == "@A" ? "Visual" : x })
        {
            LocalizationController.GameTranslate = translate;
            foreach (var mob in catalog.Entries) catalog.Name(mob, translate).Should().Be(MobsData.GetLocalizedMobName(MobsData.GetMobByUniqueNameOrDefault(mob.UniqueName!)));
        }
        mobs[0].UniqueName = "mutated"; catalog.Entries[0].UniqueName = "also mutated"; catalog.Entries[0].UniqueName.Should().Be("A");
    }

    [TestCase(0)] [TestCase(1)] [TestCase(2)]
    public async Task FullSchemaRawAndModifiedLoadingPreservesCurrentJsonShapeAndNumberStrings(int shape)
    {
        const string row = """{"@uniquename":"A","@tier":"5","@mobtypecategory":"normal","@fame":"1234","@attackrange":"1.5","@hitpointsmax":"99.5"}""";
        var json = shape switch { 0 => "[" + row + "]", 1 => "{\"Mobs\":{\"Mob\":[" + row + "]}}", _ => "{\"Mobs\":{\"Mob\":" + row + "}}" };
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)); var catalog = await DashboardMobCatalog.LoadAsync(stream);
        catalog.HasDashboardMetadata.Should().BeTrue(); var actual = catalog.Entries.Single();
        JsonSerializer.Serialize(actual).Should().Be(JsonSerializer.Serialize(JsonSerializer.Deserialize<MobJsonObject>(row, Json)));
        JsonSerializer.Serialize(new DashboardMobDefinition()).Should().Be(JsonSerializer.Serialize(new MobJsonObject()));
    }

    [Test]
    public async Task LegacySixFieldCatalogCannotClaimFullMobsProjection()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("""[{"@uniquename":"A","@tier":5,"@hitpointsmax":99,"@namelocatag":"","@avatar":"","@faction":""}]"""));
        var catalog = await DashboardMobCatalog.LoadAsync(stream); catalog.HasDashboardMetadata.Should().BeFalse();
        var host = new DashboardSessionHostSnapshot([], [], null, null, [], false, false, false, null);
        DashboardMobsProjection.Create(host, Now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture, catalog, x => x, x => x).Should().BeNull();
        Action action = () => Project(catalog); action.Should().Throw<InvalidOperationException>();
    }

    [TestCaseSource(nameof(Ranges))]
    public void CombinedProjectionSelectsWholeLocalBucketsSessionContentAndIndependentDateCulture(DashboardChartRangeOption range)
    {
        var localStart = DashboardTimeBuckets.Align(Now.ToLocalTime(), range.Unit);
        var firstBucket = DashboardTimeBuckets.Add(localStart, -range.BucketCount + 1, range.Unit);
        var previousBucket = DashboardTimeBuckets.Add(firstBucket, -1, range.Unit);
        DateTime Utc(DateTime local) => DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();
        var id = Guid.NewGuid(); var other = Guid.NewGuid();
        var rows = new[] { Entry(time: Utc(firstBucket)) with { SessionId = id }, Entry(time: Utc(previousBucket)) with { SessionId = id },
            Entry(time: Utc(DashboardTimeBuckets.Add(localStart, 1, range.Unit)).AddTicks(-1)) with { SessionId = id },
            Entry() with { SessionId = id, MapType = 2, DungeonMode = 4 }, Entry() with { SessionId = other } };
        var file = new DashboardSessionRecordFile { Session = new() { Id = id, StartedAtUtc = Now.AddDays(-400), CharacterName = "Alice", ServerLocation = AlbionServerLocation.Europe }, Entries = rows };
        var host = new DashboardSessionHostSnapshot([file], [], id, null, [], false, false, false, null);
        var result = DashboardSessionProjection.Create(host, Now, TimeZoneInfo.Local, CultureInfo.GetCultureInfo("en-US"), range,
            DashboardContentType.OpenWorld, faction: 5, translate: x => x, mobsCatalog: new([new() { UniqueName = "A" }]), gameTranslate: x => x,
            mobDateCulture: CultureInfo.GetCultureInfo("fr-FR")).Mobs!;
        result.TotalKillsSummary.Value.Should().Be(2); result.TotalKillsSummary.Difference.Should().Be(1);
        result.TotalKillsSummary.ValuePerHour.Should().Be(2 / DashboardTimeBuckets.RangeHours(range.BucketCount, range.Unit));
        result.VisibleMobs.Single().FirstAttackedDisplay.Should().Be(firstBucket.ToString("G", CultureInfo.GetCultureInfo("fr-FR")));
        DashboardSessionProjection.Create(host, Now, TimeZoneInfo.Local, CultureInfo.InvariantCulture).Mobs.Should().BeNull();
    }
    private static IEnumerable<DashboardChartRangeOption> Ranges() => DashboardTimeBuckets.DashboardDefaults;

    [Test]
    public void RepeatedLocalHourIncludesBothUtcOccurrencesAndUsesNominalRate()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var early = new DateTime(2026, 11, 1, 5, 50, 0, DateTimeKind.Utc); var late = early.AddMinutes(20);
        var rows = new[] { Entry(time: early), Entry(time: late) };
        var file = new DashboardSessionRecordFile { Entries = rows };
        var host = new DashboardSessionHostSnapshot([file], [], null, null, [], false, false, false, null);
        var result = DashboardMobsProjection.Create(host, late, zone, CultureInfo.InvariantCulture, new([new() { UniqueName = "A" }]), x => x, x => x, new(1, DashboardChartRangeUnit.Hour))!;
        result.TotalKillsSummary.Value.Should().Be(2); result.TotalKillsSummary.ValuePerHour.Should().Be(2);
        result.VisibleMobs.Single().FirstAttackedUtc.Should().Be(early); result.VisibleMobs.Single().LastKilledUtc.Should().Be(late);
    }

    [Test]
    public void SummaryTiesRetainFirstSeenHistoryKeyAndPendingRefreshReplacesTimestamp()
    {
        var result = Project(new([]), [Entry("B"), Entry("A")]);
        result.MostKilledMob.UniqueName.Should().Be("B"); result.LastKilledMob.UniqueName.Should().Be("B"); result.VisibleMobs.Should().BeEmpty();
        var tracker = new DashboardMobKillTracker(); tracker.TrackDamage(1, true, -1, true);
        tracker.TryKill(1, new(false, null), -1, false, true, Now); tracker.TryKill(1, new(false, null), -1, false, true, Now.AddSeconds(1));
        tracker.TryPending(1, new(true, "A"), true, Now.AddSeconds(3)).Should().Be("A");
    }

    [Test]
    public void PendingNotificationOnlyReportsSuccessfulCreationOrReplacementForWindowsDiagnostics()
    {
        var tracker = new DashboardMobKillTracker();
        tracker.TryKill(1, new(false, null), -1, false, true, Now, out var pending); pending.Should().BeFalse();
        tracker.TrackDamage(1, true, -1, true);
        tracker.TryKill(1, new(false, null), -1, false, false, Now, out pending); pending.Should().BeFalse();
        tracker.TryKill(1, new(false, null), -1, true, true, Now, out pending); pending.Should().BeFalse();
        tracker.TryKill(1, new(false, null), -1, false, true, Now, out pending); pending.Should().BeTrue();
        tracker.TryKill(1, new(false, null), -1, false, true, Now.AddSeconds(1), out pending); pending.Should().BeTrue();
        tracker.TryKill(1, new(true, "A"), -1, false, true, Now, out pending).Should().Be("A"); pending.Should().BeFalse();
    }

    [Test]
    public void SharedKillTrackerMatchesUntouchedUpstreamForDamageDedupResetPendingAndMainGate()
    {
        var owner = new StatisticsAnalysisTool.Network.Manager.TrackingController();
        var oracle = new StatisticsAnalysisTool.Network.Manager.MobKillController(owner); var tracker = new DashboardMobKillTracker();
        var known = new DashboardKnownMob(true, " A "); var absent = new DashboardKnownMob(false, null);
        var cache = new CombatMobCacheEntry { MobData = new() { UniqueName = " A " } }; var recorded = new List<string>();
        void Damage(long id, long causer, double change)
        { oracle.TrackLocalPlayerMobDamage(id, causer, change); tracker.TrackDamage(id, causer is 100 or 101, change, owner.Allowed); }
        void Kill(long id, bool exists = true, bool health = false)
        { oracle.TryAddMobKill(id, exists ? cache : null!, -1, health);
            if (tracker.TryKill(id, exists ? known : absent, -1, health, owner.Allowed, Now) is { } name) recorded.Add(name);
            recorded.Should().Equal(owner.StatisticController.Recorded); }
        void Pending(long id)
        { var result = oracle.TryAddPendingMobKill(id, cache); var name = tracker.TryPending(id, known, owner.Allowed, Now);
            (name is not null).Should().Be(result); if (name is not null) recorded.Add(name); recorded.Should().Equal(owner.StatisticController.Recorded); }
        Damage(-5, 200, -1); Kill(-5); Damage(-5, 101, -1); Kill(-5, health: true); Kill(-5); Damage(-5, 100, -1); Kill(-5);
        oracle.ResetRecordedMobKill(-5); tracker.ResetRecorded(-5); Kill(-5); Damage(-5, 100, -1); Kill(-5);
        Damage(0, 100, -1); Kill(0, false); Pending(0); Pending(0);
        Damage(4, 100, -1); Kill(4, false); owner.Allowed = false; Pending(4); Kill(4); owner.Allowed = true; Pending(4);
    }

    [TestCase(1.999, true)] [TestCase(2d, true)] [TestCase(2.00001, false)] [TestCase(-1d, true)]
    public void PendingStrictTwoSecondExpiryAndFutureTimestamp(double elapsed, bool expected)
    {
        var tracker = new DashboardMobKillTracker(); tracker.TrackDamage(1, true, -1, true);
        tracker.TryKill(1, new(false, null), -1, false, true, Now).Should().BeNull();
        tracker.TryPending(1, new(true, "A"), true, Now.AddSeconds(elapsed)).Should().Be(expected ? "A" : null);
    }

    [TestCase(null)] [TestCase("")] [TestCase(" ")] [TestCase("unknown_mob")]
    public void KnownInvalidNamesDoNotCreatePendingAndConsumeExistingPending(string? name)
    {
        var tracker = new DashboardMobKillTracker(); tracker.TrackDamage(1, true, -1, true);
        tracker.TryKill(1, new(true, name), -1, false, true, Now).Should().BeNull();
        tracker.TryPending(1, new(true, "A"), true, Now).Should().BeNull();
        tracker.TryKill(1, new(false, null), -1, false, true, Now);
        tracker.TryPending(1, new(true, name), true, Now).Should().BeNull();
        tracker.TryPending(1, new(true, "A"), true, Now).Should().BeNull();
    }

    [Test]
    public void FailedDiscoveryResetsDamageEvenWhenDisabledButResetDoesNotClearPendingAndClonesAreIndependent()
    {
        var tracker = new DashboardMobKillTracker(); tracker.TrackDamage(1, true, -1, true); tracker.TryKill(1, new(false, null), -1, false, true, Now);
        var clone = tracker.Clone(); tracker.Discover(1, new(true, "A"), false, Now).Should().BeNull();
        tracker.TryPending(1, new(true, "A"), true, Now).Should().BeNull(); clone.TryPending(1, new(true, "A"), true, Now).Should().Be("A");
        tracker.TrackDamage(2, true, -1, true); tracker.TryKill(2, new(false, null), -1, false, true, Now); tracker.ResetRecorded(2);
        tracker.TrackDamage(2, true, -1, true); tracker.TryPending(2, new(true, "B"), true, Now).Should().Be("B");
    }
}
