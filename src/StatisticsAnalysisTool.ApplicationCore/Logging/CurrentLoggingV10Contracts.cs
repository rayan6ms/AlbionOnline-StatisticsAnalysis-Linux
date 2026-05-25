using System.Globalization;
using System.Text;

namespace StatisticsAnalysisTool.ApplicationCore.Logging;

public static class CurrentPlayerAffiliationFormatter
{
    public static string Format(string? guild, string? alliance)
    {
        var normalizedGuild = guild?.Trim() ?? string.Empty;
        var normalizedAlliance = alliance?.Trim() ?? string.Empty;

        if (string.IsNullOrEmpty(normalizedGuild))
        {
            return normalizedAlliance;
        }

        return string.IsNullOrEmpty(normalizedAlliance)
            ? normalizedGuild
            : $"{normalizedGuild}, {normalizedAlliance}";
    }
}

public sealed record CurrentLootLogCombatEvent(
    DateTime UtcTimestamp,
    string DiedName,
    string DiedPlayerGuild,
    string DiedPlayerAlliance,
    string KilledByName,
    string KilledByGuild,
    string KilledByAlliance,
    string ClusterName)
{
    public bool IsForPlayer(string? playerName)
    {
        return !string.IsNullOrWhiteSpace(playerName)
               && (string.Equals(DiedName, playerName, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(KilledByName, playerName, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed record CurrentLootLogV10Row(
    DateTime UtcTimestamp,
    string LootedByAlliance = "",
    string LootedByGuild = "",
    string LootedByName = "",
    string ItemId = "",
    string ItemName = "",
    int Quantity = 0,
    string LootedFromAlliance = "",
    string LootedFromGuild = "",
    string LootedFromName = "",
    string DiedName = "",
    string DiedPlayerGuild = "",
    string KilledByName = "",
    string KilledByGuild = "",
    long AverageEstMarketValue = 0,
    string ClusterName = "",
    string DiedPlayerAlliance = "",
    string KilledByAlliance = "");

public static class CurrentLootLogV10Serializer
{
    public const string LootLogHeaderV10 =
        "timestamp_utc;looted_by__alliance;looted_by__guild;looted_by__name;"
        + "item_id;item_name;quantity;looted_from__alliance;looted_from__guild;"
        + "looted_from__name;died;died_player_guild;killed_by;killed_by_guild;"
        + "average_est_market_value;cluster;died_player_alliance;killed_by_alliance";

    public static string CreateLootLogCsv(
        IEnumerable<CurrentLootLogV10Row>? lootItems,
        IEnumerable<CurrentLootLogCombatEvent>? combatEvents = null)
    {
        var combined = new List<CurrentLootLogV10Row>();
        if (lootItems is not null)
        {
            combined.AddRange(lootItems);
        }

        if (combatEvents is not null)
        {
            foreach (var combat in combatEvents)
            {
                combined.Add(new CurrentLootLogV10Row(
                    UtcTimestamp: NormalizeUtc(combat.UtcTimestamp),
                    DiedName: combat.DiedName ?? string.Empty,
                    DiedPlayerGuild: combat.DiedPlayerGuild ?? string.Empty,
                    KilledByName: combat.KilledByName ?? string.Empty,
                    KilledByGuild: combat.KilledByGuild ?? string.Empty,
                    ClusterName: combat.ClusterName ?? string.Empty,
                    DiedPlayerAlliance: combat.DiedPlayerAlliance ?? string.Empty,
                    KilledByAlliance: combat.KilledByAlliance ?? string.Empty));
            }
        }

        var ordered = combined
            .OrderBy(x => NormalizeUtc(x.UtcTimestamp))
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine(LootLogHeaderV10);
        foreach (var row in ordered)
        {
            var isCombatOnly = string.IsNullOrEmpty(row.ItemId)
                               && string.IsNullOrEmpty(row.LootedByName)
                               && (!string.IsNullOrEmpty(row.DiedName)
                                   || !string.IsNullOrEmpty(row.KilledByName));
            var utc = NormalizeUtc(row.UtcTimestamp);
            sb.Append(utc.ToString("O", CultureInfo.InvariantCulture));
            sb.Append(';').Append(Sanitize(row.LootedByAlliance));
            sb.Append(';').Append(Sanitize(row.LootedByGuild));
            sb.Append(';').Append(Sanitize(row.LootedByName));
            sb.Append(';').Append(Sanitize(row.ItemId));
            sb.Append(';').Append(Sanitize(row.ItemName));
            sb.Append(';').Append(isCombatOnly
                ? string.Empty
                : row.Quantity.ToString(CultureInfo.InvariantCulture));
            sb.Append(';').Append(Sanitize(row.LootedFromAlliance));
            sb.Append(';').Append(Sanitize(row.LootedFromGuild));
            sb.Append(';').Append(Sanitize(row.LootedFromName));
            sb.Append(';').Append(Sanitize(row.DiedName));
            sb.Append(';').Append(Sanitize(row.DiedPlayerGuild));
            sb.Append(';').Append(Sanitize(row.KilledByName));
            sb.Append(';').Append(Sanitize(row.KilledByGuild));
            sb.Append(';').Append(isCombatOnly || row.AverageEstMarketValue <= 0
                ? string.Empty
                : row.AverageEstMarketValue.ToString(CultureInfo.InvariantCulture));
            sb.Append(';').Append(Sanitize(row.ClusterName));
            sb.Append(';').Append(Sanitize(row.DiedPlayerAlliance));
            sb.Append(';').Append(Sanitize(row.KilledByAlliance));
            sb.AppendLine();
        }

        return sb.ToString();
    }

    public static string CreatePlayerLootLogCsv(
        string playerName,
        IEnumerable<CurrentLootLogV10Row>? playerLootItems,
        IEnumerable<CurrentLootLogCombatEvent>? combatEvents)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playerName);
        var playerCombat = combatEvents?
            .Where(x => x.IsForPlayer(playerName))
            .ToList() ?? [];
        return CreateLootLogCsv(playerLootItems, playerCombat);
    }

    public static IReadOnlyList<CurrentLootLogV10Row> ParseLootLogCsv(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return [];
        }

        var rows = new List<CurrentLootLogV10Row>();
        using var reader = new StringReader(csv);
        var isFirstLine = true;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (isFirstLine)
            {
                isFirstLine = false;
                if (line.StartsWith("timestamp_utc;", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            var parts = line.Split(';');
            if (parts.Length < 16)
            {
                continue;
            }

            if (!DateTime.TryParse(
                    parts[0],
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var timestamp))
            {
                continue;
            }

            _ = int.TryParse(parts[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out var quantity);
            _ = long.TryParse(parts[14], NumberStyles.Integer, CultureInfo.InvariantCulture, out var estValue);

            rows.Add(new CurrentLootLogV10Row(
                UtcTimestamp: NormalizeUtc(timestamp),
                LootedByAlliance: parts[1],
                LootedByGuild: parts[2],
                LootedByName: parts[3],
                ItemId: parts[4],
                ItemName: parts[5],
                Quantity: quantity,
                LootedFromAlliance: parts[7],
                LootedFromGuild: parts[8],
                LootedFromName: parts[9],
                DiedName: parts[10],
                DiedPlayerGuild: parts[11],
                KilledByName: parts[12],
                KilledByGuild: parts[13],
                AverageEstMarketValue: estValue,
                ClusterName: parts[15],
                DiedPlayerAlliance: parts.Length > 16 ? parts[16] : string.Empty,
                KilledByAlliance: parts.Length > 17 ? parts[17] : string.Empty));
        }

        return rows;
    }

    private static DateTime NormalizeUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
    }

    private static string Sanitize(string? value)
    {
        return (value ?? string.Empty)
            .Replace(";", string.Empty, StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);
    }
}
