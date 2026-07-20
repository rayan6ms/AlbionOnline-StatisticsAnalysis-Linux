using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.DamageMeter;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using WpfDamageMeter = StatisticsAnalysisTool.DamageMeter;
using WpfEnums = StatisticsAnalysisTool.Enumerations;
using WpfModels = StatisticsAnalysisTool.Models;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentDamageMeterV10FoundationTests
{
    [Test]
    public void Enums_MatchWindowsWpfNumericContracts()
    {
        ((int)CurrentDamageType.Unknown).Should().Be((int)WpfEnums.DamageType.Unknown);
        ((int)CurrentDamageType.Physical).Should().Be((int)WpfEnums.DamageType.Physical);
        ((int)CurrentDamageType.Magic).Should().Be((int)WpfEnums.DamageType.Magic);
        ((int)CurrentDamageType.True).Should().Be((int)WpfEnums.DamageType.True);

        ((int)CurrentMobRankCategory.Normal).Should().Be((int)WpfDamageMeter.MobRankCategory.Normal);
        ((int)CurrentMobRankCategory.Elite).Should().Be((int)WpfDamageMeter.MobRankCategory.Elite);
        ((int)CurrentMobRankCategory.Boss).Should().Be((int)WpfDamageMeter.MobRankCategory.Boss);
    }

    [TestCase(null, CurrentMobRankCategory.Normal)]
    [TestCase("", CurrentMobRankCategory.Normal)]
    [TestCase("   ", CurrentMobRankCategory.Normal)]
    [TestCase("T6_MOB_UNDEAD_SKELETON", CurrentMobRankCategory.Normal)]
    [TestCase("T8_MOB_KEEPER_MINIBOSS_AXE", CurrentMobRankCategory.Elite)]
    [TestCase("T7_MOB_MORGANA_ELITE_MAGE", CurrentMobRankCategory.Elite)]
    [TestCase("T8_MOB_ELITE_BOSS_OVERRIDE", CurrentMobRankCategory.Elite)]
    [TestCase("T8_MOB_HERETIC_BOSS_OVERSEER", CurrentMobRankCategory.Boss)]
    public void ResolveMobRankCategory_MatchesWpfRules(
        string? uniqueName,
        CurrentMobRankCategory expected)
    {
        CurrentDamageMeterRules.ResolveMobRankCategory(uniqueName).Should().Be(expected);
    }

    [Test]
    public void ResolveDamageType_AndFromSpell_MatchWpfRules()
    {
        CurrentDamageMeterRules.ResolveDamageType(
                CurrentDamageEffectType.Physical,
                ignoresArmorAgainstPlayers: false,
                ignoresArmorAgainstMobs: true,
                isMobTarget: true)
            .Should().Be(CurrentDamageType.True);

        CurrentDamageMeterRules.ResolveDamageType(
                CurrentDamageEffectType.Physical,
                ignoresArmorAgainstPlayers: false,
                ignoresArmorAgainstMobs: true,
                isMobTarget: false)
            .Should().Be(CurrentDamageType.Physical);

        CurrentDamageMeterRules.ResolveDamageType(
                CurrentDamageEffectType.Magic,
                ignoresArmorAgainstPlayers: null,
                ignoresArmorAgainstMobs: null,
                isMobTarget: true)
            .Should().Be(CurrentDamageType.Magic);

        // Auto-attack (spell index 0) is always Physical
        CurrentDamageMeterRules.ResolveDamageTypeFromSpell(
                spellIndex: 0,
                ignoresArmorAgainstPlayers: null,
                ignoresArmorAgainstMobs: null,
                damageEffectAgainstPlayers: null,
                damageEffectAgainstMobs: null)
            .Should().Be(CurrentDamageType.Physical);

        // Matching player/mob type resolves
        CurrentDamageMeterRules.ResolveDamageTypeFromSpell(
                spellIndex: 101,
                ignoresArmorAgainstPlayers: true,
                ignoresArmorAgainstMobs: true,
                damageEffectAgainstPlayers: CurrentDamageEffectType.Magic,
                damageEffectAgainstMobs: CurrentDamageEffectType.Magic)
            .Should().Be(CurrentDamageType.True);

        // Mismatching player/mob type returns Unknown
        CurrentDamageMeterRules.ResolveDamageTypeFromSpell(
                spellIndex: 102,
                ignoresArmorAgainstPlayers: false,
                ignoresArmorAgainstMobs: true,
                damageEffectAgainstPlayers: CurrentDamageEffectType.Magic,
                damageEffectAgainstMobs: CurrentDamageEffectType.Magic)
            .Should().Be(CurrentDamageType.Unknown);
    }

    [Test]
    public void PeakDps_DurationFormatting_AndLegacySnapshotId_MatchWpfFormulas()
    {
        CurrentDamageMeterRules.ComputePeakDps(1000, 0).Should().Be(0);
        CurrentDamageMeterRules.ComputePeakDps(15, 6).Should().Be(3); // 2.5 -> AwayFromZero => 3
        CurrentDamageMeterRules.ComputePeakDps(1000, 5).Should().Be(200);

        CurrentDamageMeterRules.FormatTrackedFightDuration(TimeSpan.FromSeconds(45)).Should().Be("45s");
        CurrentDamageMeterRules.FormatTrackedFightDuration(new TimeSpan(0, 2, 5)).Should().Be("2m 5s");
        CurrentDamageMeterRules.FormatTrackedFightDuration(new TimeSpan(1, 2, 12, 30)).Should().Be("26h 12m");

        var ts = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var id1 = CurrentDamageMeterRules.CreateLegacySnapshotId(ts, "Martlock", true, 0);
        var id2 = CurrentDamageMeterRules.CreateLegacySnapshotId(ts, "Martlock", true, 0);
        var id3 = CurrentDamageMeterRules.CreateLegacySnapshotId(ts, "Martlock", true, 1);

        id1.Should().NotBe(Guid.Empty);
        id1.Should().Be(id2);
        id1.Should().NotBe(id3);
    }

    [Test]
    public void WireFormat_DtosInteroperateWithWpfModels()
    {
        var indexEntry = new CurrentDamageMeterSnapshotIndexEntryDto
        {
            Id = Guid.NewGuid(),
            Timestamp = new DateTime(2026, 11, 26, 12, 30, 0, DateTimeKind.Utc),
            Location = "Caerleon",
            IsAutoSave = true
        };
        var wpfIndex = JsonSerializer.Deserialize<WpfDamageMeter.DamageMeterSnapshotIndexEntryDto>(
            JsonSerializer.Serialize(indexEntry));
        wpfIndex.Should().NotBeNull();
        wpfIndex!.Id.Should().Be(indexEntry.Id);
        wpfIndex.Timestamp.Should().Be(indexEntry.Timestamp);
        wpfIndex.Location.Should().Be(indexEntry.Location);
        wpfIndex.IsAutoSave.Should().Be(indexEntry.IsAutoSave);

        var mobInstanceId = Guid.NewGuid();
        var playerGuid = Guid.NewGuid();
        var wpfMob = new WpfDamageMeter.MobDamageMeterFragmentDto
        {
            MobInstanceId = mobInstanceId,
            MobObjectId = 4201,
            UniqueName = "T8_MOB_HERETIC_BOSS",
            Damage = 95_000,
            FirstAttackTime = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc),
            CombatTime = TimeSpan.FromSeconds(38),
            ContentType = WpfModels.DashboardContentType.SoloDungeon,
            MapName = "Astolat",
            MapTier = WpfEnums.Tier.T8,
            Players =
            [
                new WpfDamageMeter.MobDamageMeterPlayerDto
                {
                    PlayerId = 1,
                    CombatTime = TimeSpan.FromSeconds(35),
                    Damage = 95_000,
                    CauserMainHandItemUniqueName = "T8_MAIN_AXE",
                    Spells =
                    [
                        new WpfDamageMeter.MobDamageMeterSpellDto
                        {
                            SpellIndex = 512,
                            ItemUniqueName = "T8_MAIN_AXE",
                            DamageHealValue = 40_000,
                            Ticks = 12
                        }
                    ]
                }
            ]
        };

        var portableMob = JsonSerializer.Deserialize<CurrentMobDamageMeterFragmentDto>(
            JsonSerializer.Serialize(wpfMob));
        portableMob.Should().NotBeNull();
        portableMob!.MobInstanceId.Should().Be(mobInstanceId);
        portableMob.MobObjectId.Should().Be(4201);
        portableMob.ContentType.Should().Be(DashboardContentType.SoloDungeon);
        portableMob.MapTier.Should().Be(8);
        portableMob.Players.Should().ContainSingle();
        portableMob.Players[0].CauserMainHandItemUniqueName.Should().Be("T8_MAIN_AXE");
        portableMob.Players[0].Spells[0].SpellIndex.Should().Be(512);

        var wpfFragment = new WpfDamageMeter.DamageMeterSnapshotFragmentDto
        {
            Name = "Hero",
            CauserGuid = playerGuid,
            CombatTime = TimeSpan.FromSeconds(40),
            Damage = 123_456,
            DamageShortString = "123.5k",
            Dps = 3086.4,
            DpsString = "3.1k",
            DamageInPercent = 100,
            DamagePercentage = 55.2,
            Heal = 10_000,
            OverhealedPercentageOfTotalHealing = 12.5,
            TakenDamage = 4_500,
            CauserMainHandItemUniqueName = "T8_MAIN_AXE",
            ShopSubCategory = "axe",
            Spells =
            [
                new WpfDamageMeter.SpellFragmentDto
                {
                    SpellIndex = 512,
                    ItemIndex = 777,
                    UniqueName = "RENDING_STRIKE",
                    DamageHealValue = 50_000,
                    DamageHealShortString = "50k",
                    Target = "Enemy",
                    Category = "damage",
                    Ticks = 10,
                    DamageInPercent = 100,
                    DamagePercentage = 40.5,
                    HealthChangeType = WpfEnums.HealthChangeType.Damage
                }
            ]
        };

        var portableFragment = JsonSerializer.Deserialize<CurrentDamageMeterSnapshotFragmentDto>(
            JsonSerializer.Serialize(wpfFragment));
        portableFragment.Should().NotBeNull();
        portableFragment!.Name.Should().Be("Hero");
        portableFragment.CauserGuid.Should().Be(playerGuid);
        portableFragment.CauserMainHandItemUniqueName.Should().Be("T8_MAIN_AXE");
        portableFragment.ShopSubCategory.Should().Be("axe");
        portableFragment.Spells.Should().ContainSingle();
        portableFragment.Spells[0].UniqueName.Should().Be("RENDING_STRIKE");
        portableFragment.Spells[0].HealthChangeType.Should().Be((int)WpfEnums.HealthChangeType.Damage);
    }

    [Test]
    public void SnapshotMigration_MergesContentMobs_BuildsPlayerDirectory_AndBackfillsSpellItems()
    {
        var sharedMobId = Guid.NewGuid();
        var secondMobId = Guid.NewGuid();
        var playerAGuid = Guid.NewGuid();

        var snapshot = new CurrentDamageMeterSnapshotDto
        {
            Timestamp = new DateTime(2026, 11, 26, 11, 0, 0, DateTimeKind.Utc),
            Location = "Thetford",
            MobDamageMeter =
            [
                new CurrentMobDamageMeterFragmentDto
                {
                    MobInstanceId = sharedMobId,
                    UniqueName = "T7_MOB_A",
                    ClusterName = "Thetford Marsh",
                    ContentType = DashboardContentType.OpenWorld,
                    Players =
                    [
                        new CurrentMobDamageMeterPlayerDto
                        {
                            CauserGuid = playerAGuid,
                            Name = "Alice",
                            Damage = 12_000,
                            Spells =
                            [
                                new CurrentMobDamageMeterSpellDto
                                {
                                    SpellIndex = 10,
                                    ItemIndex = 1001,
                                    DamageHealValue = 12_000,
                                    Ticks = 4
                                }
                            ]
                        }
                    ]
                }
            ],
            ContentSnapshots = new Dictionary<DashboardContentType, CurrentDamageMeterContentSnapshotDto>
            {
                [DashboardContentType.OpenWorld] = new()
                {
                    MobDamageMeter =
                    [
                        new CurrentMobDamageMeterFragmentDto
                        {
                            MobInstanceId = sharedMobId,
                            UniqueName = "T7_MOB_A",
                            ClusterName = "Thetford Marsh"
                        },
                        new CurrentMobDamageMeterFragmentDto
                        {
                            MobInstanceId = secondMobId,
                            UniqueName = "T7_MOB_B",
                            ClusterName = "Thetford Bog",
                            Players =
                            [
                                new CurrentMobDamageMeterPlayerDto
                                {
                                    CauserGuid = playerAGuid,
                                    Name = "Alice",
                                    Damage = 5_000
                                },
                                new CurrentMobDamageMeterPlayerDto
                                {
                                    Name = "  bob ",
                                    Damage = 3_000
                                },
                                new CurrentMobDamageMeterPlayerDto
                                {
                                    Name = "BOB",
                                    Damage = 2_000,
                                    Spells =
                                    [
                                        new CurrentMobDamageMeterSpellDto
                                        {
                                            SpellIndex = 20,
                                            ItemIndex = 2002,
                                            DamageHealValue = 2_000,
                                            Ticks = 2
                                        }
                                    ]
                                }
                            ]
                        }
                    ]
                }
            }
        };

        CurrentDamageMeterSnapshotMigration.Migrate(
            snapshot,
            itemIndex => itemIndex switch
            {
                1001 => "T7_MAIN_SWORD",
                2002 => "T7_MAIN_BOW",
                _ => null
            });

        snapshot.ContentSnapshots[DashboardContentType.OpenWorld].MobDamageMeter.Should().BeNull();
        snapshot.MobDamageMeter.Should().HaveCount(2);
        snapshot.MobDamageMeter[0].MapName.Should().Be("Thetford Marsh");
        snapshot.MobDamageMeter[1].MapName.Should().Be("Thetford Bog");
        snapshot.MobDamageMeter[1].ContentType.Should().Be(DashboardContentType.OpenWorld);

        snapshot.MobDamageMeterPlayers.Should().HaveCount(2);
        snapshot.MobDamageMeterPlayers[0].CauserGuid.Should().Be(playerAGuid);
        snapshot.MobDamageMeterPlayers[1].Name.Should().Be("  bob ");

        snapshot.MobDamageMeter[0].Players[0].PlayerId.Should().Be(1);
        snapshot.MobDamageMeter[0].Players[0].Spells[0].ItemUniqueName.Should().Be("T7_MAIN_SWORD");

        snapshot.MobDamageMeter[1].Players[0].PlayerId.Should().Be(1);
        snapshot.MobDamageMeter[1].Players[1].PlayerId.Should().Be(2);
        snapshot.MobDamageMeter[1].Players[2].PlayerId.Should().Be(2);
        snapshot.MobDamageMeter[1].Players[2].Spells[0].ItemUniqueName.Should().Be("T7_MAIN_BOW");
    }

    [Test]
    public async Task SnapshotStorage_RoundTrips_RecoversUnindexed_PreservesCorrupt_AndDeletesOrphans()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "sat-dm-v10-storage-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new CurrentDamageMeterSnapshotStorage(root);
            var olderId = Guid.NewGuid();
            var newerId = Guid.NewGuid();
            var t1 = new DateTime(2026, 11, 26, 9, 0, 0, DateTimeKind.Utc);
            var t2 = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);

            var saved = await storage.SaveAsync(
            [
                new CurrentDamageMeterStoredSnapshot(
                    olderId,
                    new CurrentDamageMeterSnapshotDto
                    {
                        Timestamp = t1,
                        Location = "Lymhurst",
                        IsAutoSave = false
                    }),
                new CurrentDamageMeterStoredSnapshot(
                    newerId,
                    new CurrentDamageMeterSnapshotDto
                    {
                        Timestamp = t2,
                        Location = "Fort Sterling",
                        IsAutoSave = true
                    })
            ]);

            saved.Should().HaveCount(2);
            saved[0].Id.Should().Be(newerId);
            saved[1].Id.Should().Be(olderId);

            if (OperatingSystem.IsLinux())
            {
                var expectedMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                File.GetUnixFileMode(storage.IndexFilePath).Should().Be(expectedMode);
                File.GetUnixFileMode(storage.GetSnapshotFilePath(newerId)).Should().Be(expectedMode);
            }

            var recoveredId = Guid.NewGuid();
            var recoveredPath = storage.GetSnapshotFilePath(recoveredId);
            await File.WriteAllTextAsync(
                recoveredPath,
                JsonSerializer.Serialize(new CurrentDamageMeterSnapshotDto
                {
                    Timestamp = t2.AddMinutes(15),
                    Location = "Bridgewatch",
                    IsAutoSave = false
                }));

            var indexAfterRecover = await storage.LoadIndexAsync();
            indexAfterRecover.Should().HaveCount(3);
            indexAfterRecover[0].Id.Should().Be(recoveredId);
            storage.CanDeleteOrphanFiles.Should().BeTrue();

            var trimmed = await storage.SaveAsync(
            [
                new CurrentDamageMeterStoredSnapshot(
                    newerId,
                    new CurrentDamageMeterSnapshotDto
                    {
                        Timestamp = t2,
                        Location = "Fort Sterling",
                        IsAutoSave = true
                    },
                    IsLoaded: true,
                    IsPersisted: true)
            ]);

            trimmed.Should().ContainSingle();
            File.Exists(storage.GetSnapshotFilePath(newerId)).Should().BeTrue();
            File.Exists(storage.GetSnapshotFilePath(olderId)).Should().BeFalse();
            File.Exists(recoveredPath).Should().BeFalse();

            var corruptId = Guid.NewGuid();
            var corruptPath = storage.GetSnapshotFilePath(corruptId);
            await File.WriteAllTextAsync(corruptPath, "{ not valid json");

            var indexWithCorrupt = await storage.LoadIndexAsync();
            indexWithCorrupt.Should().ContainSingle();
            storage.CanDeleteOrphanFiles.Should().BeFalse();

            await storage.SaveAsync(
            [
                new CurrentDamageMeterStoredSnapshot(
                    newerId,
                    new CurrentDamageMeterSnapshotDto
                    {
                        Timestamp = t2,
                        Location = "Fort Sterling",
                        IsAutoSave = true
                    },
                    IsLoaded: true,
                    IsPersisted: true)
            ]);
            File.Exists(corruptPath).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Test]
    public async Task SnapshotStorage_MigratesLegacySingleFileDeterministically_AndCleansLegacyFiles()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "sat-dm-v10-legacy-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var snapshotsDir = Path.Combine(root, CurrentDamageMeterSnapshotStorage.DefaultDirectoryName);
            var legacyPath = Path.Combine(root, "DamageMeterSnapshots.json");
            var ts = new DateTime(2026, 11, 25, 18, 0, 0, DateTimeKind.Utc);
            var mobId = Guid.NewGuid();
            var playerId = Guid.NewGuid();

            var legacyList = new List<CurrentDamageMeterSnapshotDto>
            {
                new()
                {
                    Timestamp = ts,
                    Location = "Brecilien",
                    IsAutoSave = true,
                    ContentSnapshots = new Dictionary<DashboardContentType, CurrentDamageMeterContentSnapshotDto>
                    {
                        [DashboardContentType.Mists] = new()
                        {
                            MobDamageMeter =
                            [
                                new CurrentMobDamageMeterFragmentDto
                                {
                                    MobInstanceId = mobId,
                                    UniqueName = "T8_MOB_FEY_BOSS",
                                    ClusterName = "Brecilien Mists",
                                    Damage = 50_000,
                                    Players =
                                    [
                                        new CurrentMobDamageMeterPlayerDto
                                        {
                                            CauserGuid = playerId,
                                            Name = "MistRunner",
                                            Damage = 50_000,
                                            Spells =
                                            [
                                                new CurrentMobDamageMeterSpellDto
                                                {
                                                    SpellIndex = 77,
                                                    ItemIndex = 9001,
                                                    DamageHealValue = 50_000,
                                                    Ticks = 15
                                                }
                                            ]
                                        }
                                    ]
                                }
                            ]
                        }
                    }
                }
            };

            await File.WriteAllTextAsync(legacyPath, JsonSerializer.Serialize(legacyList));
            await File.WriteAllTextAsync(legacyPath + ".tmp", "temp");
            await File.WriteAllTextAsync(legacyPath + ".ready", "ready");

            var storage = new CurrentDamageMeterSnapshotStorage(snapshotsDir);
            var expectedId = CurrentDamageMeterRules.CreateLegacySnapshotId(ts, "Brecilien", true, 0);

            var index = await storage.LoadIndexAsync(
                legacyFilePath: legacyPath,
                resolveItemUniqueName: i => i == 9001 ? "T8_2H_SPEAR" : null);

            index.Should().ContainSingle();
            index[0].Id.Should().Be(expectedId);
            File.Exists(legacyPath).Should().BeFalse();
            File.Exists(legacyPath + ".tmp").Should().BeFalse();
            File.Exists(legacyPath + ".ready").Should().BeFalse();

            var loaded = await storage.LoadSnapshotAsync(expectedId);
            loaded.Should().NotBeNull();
            loaded!.MobDamageMeter.Should().ContainSingle();
            loaded.MobDamageMeter[0].ContentType.Should().Be(DashboardContentType.Mists);
            loaded.MobDamageMeter[0].MapName.Should().Be("Brecilien Mists");
            loaded.MobDamageMeter[0].Players[0].Spells[0].ItemUniqueName.Should().Be("T8_2H_SPEAR");
            loaded.MobDamageMeterPlayers.Should().ContainSingle();
            loaded.MobDamageMeterPlayers[0].CauserGuid.Should().Be(playerId);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Test]
    public void CombatMobDamageStats_TracksConfirmation_MultiPlayerSpells_Clone_AndFragmentExport()
    {
        var mobInstanceId = Guid.NewGuid();
        var t0 = new DateTime(2026, 11, 26, 14, 0, 0, DateTimeKind.Utc);
        var stats = new CurrentCombatMobDamageStats
        {
            MobInstanceId = mobInstanceId,
            MobObjectId = 88001,
            ClusterKey = "4001",
            ClusterName = "Highbole Glen",
            ContentType = DashboardContentType.StandardDungeon,
            FirstSeenUtc = t0
        };

        stats.UpdateMob(new CurrentCombatMobMetadata(
                MobIndex: 100,
                UniqueName: "T8_MOB_PROVISIONAL",
                TypeId: "MOB",
                MaxHealth: 100_000,
                MapTier: 8,
                IsProvisional: true))
            .Should().BeFalse();
        stats.IsConfirmedMob.Should().BeFalse();

        stats.UpdateMob(new CurrentCombatMobMetadata(
                MobIndex: 100,
                UniqueName: "T8_MOB_KEEPER_BOSS",
                TypeId: "BOSS",
                MaxHealth: 250_000,
                MapTier: 8,
                IsProvisional: false))
            .Should().BeTrue();
        stats.IsConfirmedMob.Should().BeTrue();

        stats.UpdateMob(new CurrentCombatMobMetadata(
                MobIndex: 100,
                UniqueName: "T8_MOB_KEEPER_BOSS",
                TypeId: "BOSS",
                MaxHealth: 250_000,
                MapTier: 8,
                IsProvisional: false))
            .Should().BeFalse();

        var p1 = Guid.NewGuid();
        var p2 = Guid.NewGuid();
        stats.RecordDamage(p1, "Tank", causingSpellIndex: 11, weaponItemIndex: 101, value: 4_000, timestampUtc: t0.AddSeconds(1));
        stats.RecordDamage(p2, "Dps", causingSpellIndex: 21, weaponItemIndex: 201, value: 12_000, timestampUtc: t0.AddSeconds(2));
        stats.RecordDamage(p2, "Dps", causingSpellIndex: 22, weaponItemIndex: 202, value: 8_000, timestampUtc: t0.AddSeconds(7));
        stats.RecordDamage(p2, "Dps", causingSpellIndex: 21, weaponItemIndex: 0, value: 5_000, timestampUtc: t0.AddSeconds(10));
        stats.RecordDamage(p2, "Dps", causingSpellIndex: 21, weaponItemIndex: 203, value: 0, timestampUtc: t0.AddSeconds(11));
        stats.MarkUpdated(version: 42);

        stats.Damage.Should().Be(29_000);
        stats.CombatTime.Should().Be(TimeSpan.FromSeconds(9));
        stats.Version.Should().Be(42);

        var clone = stats.Clone();
        stats.RecordDamage(p1, "Tank", causingSpellIndex: 11, weaponItemIndex: 101, value: 1_000, timestampUtc: t0.AddSeconds(12));
        clone.Damage.Should().Be(29_000);
        stats.Damage.Should().Be(30_000);

        var directory = new List<CurrentMobDamageMeterPlayerIdentityDto>();
        var fragment = clone.ToFragmentDto(
            directory,
            index => index switch
            {
                101 => "T8_MAIN_MACE",
                202 => "T8_2H_FIRE",
                _ => null
            });

        fragment.MobInstanceId.Should().Be(mobInstanceId);
        fragment.MapName.Should().Be("Highbole Glen");
        fragment.MapTier.Should().Be(8);
        fragment.ContentType.Should().Be(DashboardContentType.StandardDungeon);
        fragment.Damage.Should().Be(29_000);
        fragment.Players.Should().HaveCount(2);

        fragment.Players[0].PlayerId.Should().Be(1);
        fragment.Players[0].Damage.Should().Be(25_000);
        fragment.Players[0].CauserMainHandItemUniqueName.Should().Be("T8_2H_FIRE");
        fragment.Players[0].CombatTime.Should().Be(TimeSpan.FromSeconds(8));
        fragment.Players[0].Spells.Should().HaveCount(2);
        fragment.Players[0].Spells[0].SpellIndex.Should().Be(21);
        fragment.Players[0].Spells[0].DamageHealValue.Should().Be(17_000);
        fragment.Players[0].Spells[0].Ticks.Should().Be(2);
        fragment.Players[0].Spells[1].SpellIndex.Should().Be(22);
        fragment.Players[0].Spells[1].DamageHealValue.Should().Be(8_000);
        fragment.Players[0].Spells[1].Ticks.Should().Be(1);

        fragment.Players[1].PlayerId.Should().Be(2);
        fragment.Players[1].Damage.Should().Be(4_000);
        fragment.Players[1].CauserMainHandItemUniqueName.Should().Be("T8_MAIN_MACE");

        directory.Should().HaveCount(2);
        directory[0].CauserGuid.Should().Be(p2);
        directory[0].Name.Should().Be("Dps");
        directory[1].CauserGuid.Should().Be(p1);
        directory[1].Name.Should().Be("Tank");
    }
}
