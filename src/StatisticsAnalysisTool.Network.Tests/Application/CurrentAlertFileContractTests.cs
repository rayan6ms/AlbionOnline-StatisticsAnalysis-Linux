using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentAlertFileContractTests
{
    [TestCase("[]")] [TestCase("null")] [TestCase("[null]")] [TestCase("[{}]")] [TestCase("{}")] [TestCase("")]
    [TestCase("[{\"UniqueName\":\"A\",\"MinSellUndercutPrice\":100}]")]
    [TestCase("[{\"UniqueName\":\"A\",\"MinSellUndercutPrice\":\"100\"}]")]
    [TestCase("[{\"UniqueName\":\"A\",\"MinSellUndercutPrice\":-1}]")]
    [TestCase("[{\"UniqueName\":\"A\",\"MinSellUndercutPrice\":18446744073709551616}]")]
    [TestCase("[{\"UniqueName\":\"A\",\"MaximumPriceAgeMinutes\":4294967296}]")]
    [TestCase("[{\"UniqueName\":\"A\",\"MinSellUndercutPrice\":100},null]")]
    [TestCase("[{\"UniqueName\":\"A\",\"MinSellUndercutPrice\":100},\"mixed\"]")]
    [TestCase("[{\"UniqueName\":\"A\",\"MinSellUndercutPrice\":100,\"PlaySound\":\"false\"}]")]
    [TestCase("[{\"uniquename\":\"A\",\"minsellundercutprice\":100}]")]
    [TestCase("[{\"UniqueName\":\"A\",\"Unknown\":{},\"MinSellUndercutPrice\":100,\"MinSellUndercutPrice\":200}]")]
    [TestCase("[{\"UniqueName\":null,\"MinSellUndercutPrice\":0,\"MaximumPriceAgeMinutes\":null,\"IsPriceAlertActive\":null,\"PlaySound\":null}]")]
    [TestCase("[{\"UniqueName\":\" A \",\"MinSellUndercutPrice\":18446744073709551615,\"MaximumPriceAgeMinutes\":4294967295,\"PriceMaximumPriceAgeMinutes\":0,\"AvailabilityMaximumPriceAgeMinutes\":7,\"IsPriceAlertActive\":false,\"IsAvailabilityAlertActive\":true,\"BlackMarketMinimumBuyOrderPrice\":18446744073709551615,\"BlackMarketMaximumPriceAgeMinutes\":4294967295,\"IsBlackMarketBuyOrderAlertActive\":true,\"PlaySound\":false}]")]
    public async Task CurrentStructSchemaAndStagedReadFallbackMatchTheFrozenPrivateSaveShape(string json)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var path = Path.Combine(directory.Path, "alerts.json"); File.WriteAllText(path, json);
        var source = await new StagedFileLoadReference(_ => { }).LoadAsync<List<AlertRestoreReference.AlertSaveObject>>(path);
        var portable = await Read(path, new());
        JsonSerializer.Serialize(portable).Should().Be(JsonSerializer.Serialize(source));
    }

    [Test]
    public async Task ReadyRecoveryPreservesAllFieldsAndSourceSerializationTypesAndPropertyOrder()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var path = Path.Combine(directory.Path, "alerts.json");
        var row = CurrentAlertRestorationContractTests.Row() with { PlaySound = false, IsPriceAlertActive = false, IsAvailabilityAlertActive = true,
            IsBlackMarketBuyOrderAlertActive = true, BlackMarketMinimumBuyOrderPrice = ulong.MaxValue, MaximumPriceAgeMinutes = 30,
            AvailabilityMaximumPriceAgeMinutes = uint.MaxValue, PriceMaximumPriceAgeMinutes = 0, BlackMarketMaximumPriceAgeMinutes = 7 };
        File.WriteAllText(path, "["); File.WriteAllText(path + ".tmp", "partial"); File.WriteAllText(path + ".ready", JsonSerializer.Serialize(new[] { row }));
        (await Read(path, new()))!.Should().ContainSingle().Which.Should().BeEquivalentTo(row);
        File.Exists(path + ".tmp").Should().BeFalse(); File.Exists(path + ".ready").Should().BeFalse();
        var source = await new StagedFileLoadReference(_ => { }).LoadAsync<List<AlertRestoreReference.AlertSaveObject>>(path);
        JsonSerializer.Serialize(new[] { row }).Should().Be(JsonSerializer.Serialize(source));
        typeof(CurrentAlertSaveObject).IsValueType.Should().BeTrue();
        typeof(CurrentAlertSaveObject).GetProperties().Select(x => (x.Name, x.PropertyType)).Should()
            .Equal(typeof(AlertRestoreReference.AlertSaveObject).GetProperties().Select(x => (x.Name, x.PropertyType)));
    }

    internal static async Task<List<CurrentAlertSaveObject>?> Read(string path, StagedFileLoadLocks locks)
        => await StagedFileLoadSequence.LoadAsync(path, locks.Get, StagedFileRead.TryLoadAsync<List<CurrentAlertSaveObject>>, (_, _) => { });
}
