using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public static class TradeRecordCodec
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static string Serialize(IEnumerable<TradeRecord>? records)
    {
        var serializableRecords = (records ?? [])
            .Where(IsMappable)
            .ToList();
        return JsonSerializer.Serialize(serializableRecords, JsonOptions);
    }

    public static byte[] SerializeCanonicalToUtf8Bytes(IEnumerable<TradeRecord>? records)
    {
        var uniqueRecords = new List<TradeRecord>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in records ?? [])
        {
            if (IsMappable(record) && keys.Add(CreateIdentityKey(record)))
            {
                uniqueRecords.Add(record);
            }
        }

        return JsonSerializer.SerializeToUtf8Bytes(uniqueRecords, JsonOptions);
    }

    public static TradeRecordDecodeResult Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new TradeRecordDecodeResult([], 0, false);
        }

        var normalizedJson = json;
        var migratedLegacyProperties = false;

        if (ContainsLegacyTradeProperties(json))
        {
            var migration = MigrateLegacyTradeProperties(json);
            normalizedJson = migration.Json;
            migratedLegacyProperties = migration.Migrated;
        }

        if (normalizedJson is null)
        {
            return new TradeRecordDecodeResult(
                [],
                0,
                migratedLegacyProperties);
        }

        var records = JsonSerializer.Deserialize<List<TradeRecord>>(
                          normalizedJson,
                          JsonOptions)
                      ?? [];
        var uniqueRecords = new List<TradeRecord>(records.Count);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var duplicateCount = 0;

        foreach (var record in records)
        {
            if (!IsMappable(record))
            {
                continue;
            }

            if (keys.Add(CreateIdentityKey(record)))
            {
                uniqueRecords.Add(record);
            }
            else
            {
                duplicateCount++;
            }
        }

        return new TradeRecordDecodeResult(
            uniqueRecords,
            duplicateCount,
            migratedLegacyProperties);
    }

    private static bool ContainsLegacyTradeProperties(string json)
    {
        return json.Contains(
                   "\"InternalTotalPrice\"",
                   StringComparison.Ordinal)
               || json.Contains(
                   "\"InternalUnitPrice\"",
                   StringComparison.Ordinal);
    }

    private static (string? Json, bool Migrated)
        MigrateLegacyTradeProperties(string json)
    {
        if (JsonNode.Parse(json) is not JsonArray root)
        {
            return (null, false);
        }

        var migrated = false;

        foreach (var node in root)
        {
            if (node?["MailContent"] is not JsonObject mailContent)
            {
                continue;
            }

            if (mailContent.ContainsKey("InternalTotalPrice"))
            {
                var value = mailContent["InternalTotalPrice"]
                    ?.GetValue<long>() ?? 0L;
                mailContent["InternalTotalPriceWithoutTax"] = value;
                mailContent.Remove("InternalTotalPrice");
                migrated = true;
            }

            if (mailContent.ContainsKey("InternalUnitPrice"))
            {
                var value = mailContent["InternalUnitPrice"]
                    ?.GetValue<long>() ?? 0L;
                mailContent["InternalUnitPricePaidWithOverpayment"] = value;
                mailContent.Remove("InternalUnitPrice");
                migrated = true;
            }
        }

        return (root.ToJsonString(), migrated);
    }

    private static bool IsMappable(TradeRecord? record)
    {
        return record is not null
               && record.Type is >= TradeRecordType.Mail
                   and <= TradeRecordType.PlayerTradeOutgoing;
    }

    private static string CreateIdentityKey(TradeRecord record)
    {
        return record.Type switch
        {
            TradeRecordType.Mail => $"{record.Type}|{record.Id}",
            TradeRecordType.PlayerTradeIncoming
                or TradeRecordType.PlayerTradeOutgoing =>
                $"{record.Type}|{record.Id}|{record.ItemIndex}|"
                + $"{record.PlayerTradeContent?.Direction ?? TradePlayerDirection.Incoming}|"
                + $"{record.PlayerTradeContent?.IsSilver ?? false}",
            _ => $"{record.Type}|{record.Id}|{record.ItemIndex}|{record.Ticks}"
        };
    }
}
