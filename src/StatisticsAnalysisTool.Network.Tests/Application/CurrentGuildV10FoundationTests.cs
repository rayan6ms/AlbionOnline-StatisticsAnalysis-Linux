using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Guild;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using WpfGuild = StatisticsAnalysisTool.Guild;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentGuildV10FoundationTests
{
    [Test]
    public void EnumAndDto_InteroperateWithWpfGuildContracts()
    {
        ((int)CurrentEnergyOperator.Deposit).Should().Be((int)WpfGuild.EnergyOperator.Deposit);
        ((int)CurrentEnergyOperator.Withdraw).Should().Be((int)WpfGuild.EnergyOperator.Withdraw);

        var ts = new DateTime(2026, 11, 26, 15, 30, 0, DateTimeKind.Utc);
        var wpfDto = new WpfGuild.GuildDto
        {
            SiphonedEnergies =
            [
                new WpfGuild.SiphonedEnergyItemDto
                {
                    GuildName = "Iron Vanguard",
                    CharacterName = "OfficerOne",
                    QuantityInternal = -250_000,
                    Timestamp = ts,
                    IsDisabled = false
                }
            ]
        };

        var portable = JsonSerializer.Deserialize<CurrentGuildDto>(JsonSerializer.Serialize(wpfDto));
        portable.Should().NotBeNull();
        portable!.SiphonedEnergies.Should().ContainSingle(x =>
            x.GuildName == "Iron Vanguard"
            && x.CharacterName == "OfficerOne"
            && x.QuantityInternal == -250_000
            && x.Timestamp == ts
            && !x.IsDisabled);

        var roundTrippedWpf = JsonSerializer.Deserialize<WpfGuild.GuildDto>(
            JsonSerializer.Serialize(portable));
        roundTrippedWpf.Should().NotBeNull();
        roundTrippedWpf!.SiphonedEnergies.Should().ContainSingle(x =>
            x.CharacterName == "OfficerOne"
            && x.QuantityInternal == -250_000);
    }

    [Test]
    public void GuildService_EnforcesTabGating_Deduplicates_FiltersV10Names_AndExportsCsv()
    {
        var service = new CurrentGuildService();
        var t1 = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var t2 = t1.AddMinutes(5);
        var t3 = t1.AddMinutes(10);

        // Wrong tab (0) or inactive tracking -> ignored
        service.AddSiphonedEnergyEntries("MyGuild", ["Alice"], [500_000], [t1.Ticks], isTrackingActive: true)
            .Should().Be(0);
        service.SetTabId(CurrentGuildService.SiphonedEnergyTabId);
        service.AddSiphonedEnergyEntries("MyGuild", ["Alice"], [500_000], [t1.Ticks], isTrackingActive: false)
            .Should().Be(0);

        // Active + tab 2 -> accepted; duplicates ignored
        service.AddSiphonedEnergyEntries(
                "MyGuild",
                ["Alice", "Bob", "Alice"],
                [500_000, 1_200_000, 300_000],
                [t1.Ticks, t2.Ticks, t3.Ticks],
                isTrackingActive: true,
                observedUtc: t3)
            .Should().Be(3);

        service.AddSiphonedEnergyEntries(
                "MyGuild",
                ["Alice"],
                [500_000],
                [t1.Ticks],
                isTrackingActive: true,
                observedUtc: t3)
            .Should().Be(0);

        // Manual entry bypasses tracking/tab gate; zero quantity rejected
        service.SetTabId(0);
        service.AddManualEntry("MyGuild", "Charlie", 0, CurrentEnergyOperator.Deposit).Should().BeFalse();
        service.AddManualEntry("MyGuild", "Charlie", 20, CurrentEnergyOperator.Withdraw, t3.AddMinutes(1))
            .Should().BeTrue();

        var full = service.CreateSnapshot();
        full.Entries.Should().HaveCount(4);
        full.Entries[0].CharacterName.Should().Be("Charlie"); // newest first
        full.Entries[0].QuantityIntegerValue.Should().Be(-20);
        full.Entries[0].IsDeposit.Should().BeTrue(); // WPF IsDeposit => Quantity.IntegerValue < 0
        full.OverviewEntries.Select(x => (x.CharacterName, x.QuantityIntegerValue))
            .Should().Equal(("Bob", 120), ("Alice", 80), ("Charlie", -20));
        full.TotalSiphonedEnergyQuantity.Should().Be(180);

        // v10.0.6 independent Overview & Details character-name filters (trimmed, case-insensitive)
        var filtered = service.CreateSnapshot(
            overviewNameFilter: "  ali ",
            detailsNameFilter: "BOB");
        filtered.OverviewEntries.Should().ContainSingle(x => x.CharacterName == "Alice");
        filtered.Entries.Should().ContainSingle(x => x.CharacterName == "Bob");
        filtered.TotalSiphonedEnergyQuantity.Should().Be(180);

        // Disable one Alice entry and mark Charlie for deletion
        var aliceFirstKey = new CurrentSiphonedEnergyKey("Alice", 500_000, new DateTime(t1.Ticks));
        var charlieKey = full.Entries[0].Key;
        service.SetDisabled(aliceFirstKey, true).Should().BeTrue();
        service.SetSelectedForDeletion(charlieKey, true).Should().BeTrue();

        var afterDisable = service.CreateSnapshot();
        afterDisable.TotalSiphonedEnergyQuantity.Should().Be(130); // 120 + 30 - 20

        // CSV excludes disabled and selected-for-deletion rows
        var csv = service.ExportAsCsv();
        csv.Should().StartWith(CurrentGuildService.CsvHeader);
        csv.Should().Contain("MyGuild;Bob;120");
        csv.Should().Contain("MyGuild;Alice;30");
        csv.Should().NotContain("MyGuild;Alice;50");
        csv.Should().NotContain("Charlie");

        service.RemoveSelectedForDeletion().Should().Be(1);
        service.CreateSnapshot().Entries.Should().HaveCount(3);
    }

    [Test]
    public void GuildPacketParsers_ReverseOrderAndHandleAllNumericArrayTypes()
    {
        CurrentGuildService.ParseGuildAccountLogsRequestTabId(new Dictionary<byte, object> { [1] = (byte)2 })
            .Should().Be(2);

        var t1 = new DateTime(2026, 11, 26, 11, 0, 0, DateTimeKind.Utc).Ticks;
        var t2 = new DateTime(2026, 11, 26, 11, 5, 0, DateTimeKind.Utc).Ticks;

        var payload = CurrentGuildService.ParseGuildAccountLogsResponse(new Dictionary<byte, object>
        {
            [0] = new[] { "FirstWire", "SecondWire" },
            [3] = new short[] { 100, 200 },
            [4] = new[] { t1, t2 }
        });

        payload.Usernames.Should().Equal("SecondWire", "FirstWire");
        payload.QuantitiesInternal.Should().Equal(200L, 100L);
        payload.Timestamps.Should().Equal(t2, t1);
    }

    [Test]
    public async Task GuildStoreAndHost_PersistAtomically_Quiesce_AndIntegrateWithGlobalSave()
    {
        var root = Path.Combine(Path.GetTempPath(), "sat-guild-v10-" + Guid.NewGuid().ToString("N"));
        try
        {
            var filePath = Path.Combine(root, CurrentGuildStore.DefaultFileName);
            var store = new CurrentGuildStore(filePath);
            var host = new CurrentGuildSessionHost(store);
            var now = new DateTime(2026, 11, 26, 16, 0, 0, DateTimeKind.Utc);

            await host.LoadAsync();
            await host.SetTabIdAsync(CurrentGuildService.SiphonedEnergyTabId);
            var (added, _) = await host.AddSiphonedEnergyEntriesAsync(
                "Vanguard",
                ["Leader"],
                [750_000],
                [now.Ticks],
                isTrackingActive: true,
                observedUtc: now);
            added.Should().Be(1);

            var participant = SessionGlobalSaveParticipants.Guild(host);
            await participant.Save(now, CancellationToken.None);

            File.Exists(filePath).Should().BeTrue();
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(filePath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            // Quiesce blocks subsequent live/manual mutations and Stop saves cleanly
            await participant.Quiesce(CancellationToken.None);
            var (postQuiesceAdded, _) = await host.AddManualEntryAsync(
                "Vanguard",
                "LatePlayer",
                50,
                CurrentEnergyOperator.Deposit,
                now.AddMinutes(1));
            postQuiesceAdded.Should().BeFalse();

            await participant.Stop(now.AddMinutes(2), CancellationToken.None);

            var reloadedHost = new CurrentGuildSessionHost(new CurrentGuildStore(filePath));
            var reloaded = await reloadedHost.LoadAsync();
            reloaded.Entries.Should().ContainSingle(x =>
                x.GuildName == "Vanguard"
                && x.CharacterName == "Leader"
                && x.QuantityIntegerValue == 75);
            reloaded.TotalSiphonedEnergyQuantity.Should().Be(75);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
