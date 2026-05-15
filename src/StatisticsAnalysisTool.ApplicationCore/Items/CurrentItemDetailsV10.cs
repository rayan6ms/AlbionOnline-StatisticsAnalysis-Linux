using System.Globalization;
using System.Text.RegularExpressions;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public sealed class CurrentItemRefreshCooldownTracker
{
    public static readonly TimeSpan RefreshCooldown = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, DateTimeOffset> _cooldownEndTimes = new(StringComparer.Ordinal);
    private readonly object _syncRoot = new();
    private readonly Func<DateTimeOffset> _clock;

    public CurrentItemRefreshCooldownTracker(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public bool TryStart(string itemUniqueName, out TimeSpan remainingCooldown)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemUniqueName);

        lock (_syncRoot)
        {
            var now = _clock();
            RemoveExpiredCooldowns(now);

            if (_cooldownEndTimes.TryGetValue(itemUniqueName, out var cooldownEndTime))
            {
                remainingCooldown = cooldownEndTime - now;
                return false;
            }

            _cooldownEndTimes[itemUniqueName] = now.Add(RefreshCooldown);
            remainingCooldown = RefreshCooldown;
            return true;
        }
    }

    private void RemoveExpiredCooldowns(DateTimeOffset now)
    {
        foreach (var itemUniqueName in _cooldownEndTimes
                     .Where(x => x.Value <= now)
                     .Select(x => x.Key)
                     .ToList())
        {
            _cooldownEndTimes.Remove(itemUniqueName);
        }
    }
}

public sealed record CurrentHistoryTimeRange(string Name, int Days)
{
    public static IReadOnlyList<CurrentHistoryTimeRange> CreateDefaultRanges(string allLabel = "ALL") =>
    [
        new("7D", 7),
        new("30D", 30),
        new("90D", 90),
        new("180D", 180),
        new("1Y", 365),
        new(allLabel, 0)
    ];

    public static IReadOnlyList<ItemWindowMarketHistoryPoint> FilterPoints(
        IReadOnlyList<ItemWindowMarketHistoryPoint>? points,
        int days,
        DateTime utcNow)
    {
        if (points is null || points.Count == 0)
        {
            return [];
        }

        if (days <= 0)
        {
            return points.ToArray();
        }

        var normalizedNow = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        var cutoff = normalizedNow.Date.AddDays(-(days - 1));
        return points.Where(p => p.Timestamp.Date >= cutoff).ToArray();
    }
}

public sealed record CurrentItemSpellDescriptionSegment(
    string Text,
    string TypeKey,
    bool IsBold,
    string ColorHex);

public static class CurrentItemSpellParser
{
    private static readonly Regex AlbionFormattingTagRegex = new(
        @"\[(?:/?[a-z]+|[0-9a-f]{6}|-)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex DescriptionMarkupTagRegex = new(
        @"\[(?<closing>/)?(?<type>dmg|heal|cc|debuff|buff|mobility|other)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex DescriptionFormattingTagRegex = new(
        @"\[(?:(?<closing>/)?(?<tag>dmg|heal|cc|debuff|buff|mobility|other|b|c)|(?<color>[0-9a-f]{6})|(?<reset>-))\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex UnresolvedPlaceholderRegex = new(
        @"\{\d+\}",
        RegexOptions.Compiled);

    public static string ParsePlainDescription(string? description)
    {
        if (string.IsNullOrEmpty(description))
        {
            return string.Empty;
        }

        var plainDescription = AlbionFormattingTagRegex.Replace(description, string.Empty);
        return UnresolvedPlaceholderRegex.Replace(plainDescription, "-")
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Trim();
    }

    public static IReadOnlyList<CurrentItemSpellDescriptionSegment> ParseDescriptionSegments(
        string? description)
    {
        if (string.IsNullOrEmpty(description))
        {
            return [];
        }

        var normalizedDescription = UnresolvedPlaceholderRegex
            .Replace(description, "-")
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        var segments = new List<CurrentItemSpellDescriptionSegment>();
        var activeTypes = new Stack<string>();
        var activeColors = new Stack<string>();
        var activeColor = string.Empty;
        var boldDepth = 0;
        var currentPosition = 0;

        foreach (Match match in DescriptionFormattingTagRegex.Matches(normalizedDescription))
        {
            AddDescriptionSegment(
                segments,
                normalizedDescription[currentPosition..match.Index],
                activeTypes.Count > 0 ? activeTypes.Peek() : string.Empty,
                boldDepth > 0 || activeTypes.Count > 0,
                activeColor);

            if (match.Groups["color"].Success)
            {
                activeColor = match.Groups["color"].Value;
            }
            else if (match.Groups["reset"].Success)
            {
                activeTypes.Clear();
                activeColors.Clear();
                activeColor = string.Empty;
                boldDepth = 0;
            }
            else
            {
                var tag = match.Groups["tag"].Value.ToLowerInvariant();
                var isClosingTag = match.Groups["closing"].Success;
                if (tag == "b")
                {
                    boldDepth = isClosingTag ? Math.Max(0, boldDepth - 1) : boldDepth + 1;
                }
                else if (tag == "c")
                {
                    if (isClosingTag)
                    {
                        activeColor = activeColors.Count > 0 ? activeColors.Pop() : string.Empty;
                    }
                    else
                    {
                        activeColors.Push(activeColor);
                    }
                }
                else if (isClosingTag)
                {
                    if (activeTypes.Count > 0)
                    {
                        activeTypes.Pop();
                    }
                }
                else
                {
                    activeTypes.Push(NormalizeDescriptionType(tag));
                }
            }

            currentPosition = match.Index + match.Length;
        }

        AddDescriptionSegment(
            segments,
            normalizedDescription[currentPosition..],
            activeTypes.Count > 0 ? activeTypes.Peek() : string.Empty,
            boldDepth > 0 || activeTypes.Count > 0,
            activeColor);
        return segments;
    }

    public static IReadOnlyList<string> ExtractSpellTypeKeys(
        string? uiType,
        string? category,
        string? spellKind,
        string? localizedDescription)
    {
        var typeKeys = new List<string>();
        AddType(typeKeys, uiType);
        AddType(typeKeys, category);

        if (!string.IsNullOrWhiteSpace(localizedDescription))
        {
            foreach (Match match in DescriptionMarkupTagRegex.Matches(localizedDescription))
            {
                if (!match.Groups["closing"].Success
                    && !string.Equals(match.Groups["type"].Value, "other", StringComparison.OrdinalIgnoreCase))
                {
                    AddType(typeKeys, match.Groups["type"].Value);
                }
            }
        }

        if (typeKeys.Count == 0)
        {
            AddType(
                typeKeys,
                string.Equals(spellKind, "passivespell", StringComparison.OrdinalIgnoreCase)
                    ? "passive"
                    : "active");
        }

        return typeKeys;
    }

    public static string ParseStatBlockLabel(
        string? statBlock,
        string statToken,
        string fallbackName)
    {
        if (string.IsNullOrWhiteSpace(statBlock))
        {
            return fallbackName;
        }

        var line = statBlock
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(v => v.Contains($"${statToken}$", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(line))
        {
            return fallbackName;
        }

        var separatorIndex = line.IndexOf('\u00A7');
        var name = separatorIndex >= 0 ? line[..separatorIndex] : line;
        var cleaned = AlbionFormattingTagRegex.Replace(name, string.Empty).Trim().TrimEnd(':');
        return string.IsNullOrWhiteSpace(cleaned) ? fallbackName : cleaned;
    }

    private static void AddType(ICollection<string> typeKeys, string? rawType)
    {
        var normalized = NormalizeType(rawType);
        if (!string.IsNullOrWhiteSpace(normalized)
            && !typeKeys.Contains(normalized, StringComparer.Ordinal))
        {
            typeKeys.Add(normalized);
        }
    }

    private static string NormalizeType(string? rawType) => rawType?.Trim().ToLowerInvariant() switch
    {
        "heal" or "healing" => "heal",
        "dmg" or "damage" => "damage",
        "buff" => "buff",
        "debuff" => "debuff",
        "cc" or "crowdcontrol" => "crowdcontrol",
        "movement" or "mobility" => "movement",
        "passive" => "passive",
        "active" => "active",
        _ => string.Empty
    };

    private static string NormalizeDescriptionType(string type) => type.ToLowerInvariant() switch
    {
        "dmg" => "damage",
        "cc" => "crowdcontrol",
        "mobility" => "movement",
        _ => type.ToLowerInvariant()
    };

    private static void AddDescriptionSegment(
        ICollection<CurrentItemSpellDescriptionSegment> segments,
        string text,
        string typeKey,
        bool isBold,
        string colorHex)
    {
        var plainText = AlbionFormattingTagRegex.Replace(text, string.Empty);
        if (plainText.Length > 0)
        {
            segments.Add(new CurrentItemSpellDescriptionSegment(plainText, typeKey, isBold, colorHex));
        }
    }
}

public sealed record CurrentItemCraftSpellRef(string UniqueName, string? Slots = null);

public sealed record CurrentItemEnchantmentDetails(
    int EnchantmentLevel,
    string? ItemPower = null,
    string? ConsumeSpell = null);

public sealed record CurrentItemDetailsMetadata(
    string UniqueName,
    ItemCatalogType ItemType,
    string? ItemPower = null,
    string? CraftingSpellListReference = null,
    IReadOnlyList<CurrentItemCraftSpellRef>? CraftSpells = null,
    IReadOnlyList<string>? MountSpells = null,
    string? ConsumeSpell = null,
    string? FindTrackSpell = null,
    IReadOnlyList<CurrentItemEnchantmentDetails>? Enchantments = null,
    string? AttackType = null,
    string? AttackDamage = null,
    string? AttackSpeed = null,
    string? AttackRange = null,
    string? PhysicalArmor = null,
    string? MagicResistance = null,
    string? HitPointsMax = null,
    string? HitPointsRegenerationBonus = null,
    string? EnergyRegenerationBonus = null,
    string? MagicCooldownReduction = null,
    string? MoveSpeedBonus = null,
    string? HealModifier = null,
    string? MountHitPointsMax = null,
    string? MountHitPointsRegeneration = null,
    string? TrackingTimeReduction = null,
    string? TrackingFameBonus = null);

public sealed record CurrentResolvedItemSpells(
    IReadOnlyList<string> ActiveSpellUniqueNames,
    IReadOnlyList<string> PassiveSpellUniqueNames)
{
    public bool HasSpells => ActiveSpellUniqueNames.Count > 0 || PassiveSpellUniqueNames.Count > 0;
}

public sealed record CurrentItemStatValue(
    string TranslationKey,
    string FallbackName,
    double Value,
    double Maximum);

public sealed class CurrentItemInformationResolver
{
    private readonly IReadOnlyDictionary<string, CurrentItemDetailsMetadata> _itemsByUniqueName;

    public CurrentItemInformationResolver(IEnumerable<CurrentItemDetailsMetadata> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _itemsByUniqueName = items
            .Where(item => !string.IsNullOrWhiteSpace(item.UniqueName))
            .GroupBy(item => item.UniqueName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
    }

    public CurrentResolvedItemSpells GetSpells(
        CurrentItemDetailsMetadata? item,
        int enchantmentLevel)
    {
        if (item is null)
        {
            return new CurrentResolvedItemSpells([], []);
        }

        var activeSpellNames = new List<string>();
        var passiveSpellNames = new List<string>();

        foreach (var craftSpell in ResolveCraftSpells(item))
        {
            if (string.IsNullOrWhiteSpace(craftSpell.UniqueName))
            {
                continue;
            }

            var target = IsPassive(craftSpell) ? passiveSpellNames : activeSpellNames;
            AddUnique(target, craftSpell.UniqueName);
        }

        switch (item.ItemType)
        {
            case ItemCatalogType.Mount:
                foreach (var mountSpell in item.MountSpells ?? [])
                {
                    AddUnique(activeSpellNames, mountSpell);
                }
                break;
            case ItemCatalogType.Consumable:
            case ItemCatalogType.ConsumableFromInventory:
                AddUnique(activeSpellNames, GetConsumeSpell(item, enchantmentLevel));
                break;
            case ItemCatalogType.TrackingItem:
                AddUnique(activeSpellNames, item.FindTrackSpell);
                break;
        }

        return new CurrentResolvedItemSpells(activeSpellNames, passiveSpellNames);
    }

    public double GetItemPower(CurrentItemDetailsMetadata? item, int enchantmentLevel)
    {
        if (item is null)
        {
            return 0d;
        }

        if (item.ItemType is ItemCatalogType.Equipment
            or ItemCatalogType.Weapon
            or ItemCatalogType.TransformationWeapon
            or ItemCatalogType.Consumable
            or ItemCatalogType.ConsumableFromInventory)
        {
            var enchantedPower = item.Enchantments?
                .FirstOrDefault(e => e.EnchantmentLevel == enchantmentLevel)?.ItemPower;
            return Parse(string.IsNullOrWhiteSpace(enchantedPower) ? item.ItemPower : enchantedPower);
        }

        return item.ItemType is ItemCatalogType.Mount or ItemCatalogType.TrackingItem
            ? Parse(item.ItemPower)
            : 0d;
    }

    public IReadOnlyList<CurrentItemStatValue> GetStats(
        CurrentItemDetailsMetadata? item,
        int enchantmentLevel)
    {
        if (item is null)
        {
            return [];
        }

        var itemPower = GetItemPower(item, enchantmentLevel);
        var stats = new List<CurrentItemStatValue>();
        if (itemPower > 0d)
        {
            stats.Add(new CurrentItemStatValue("ITEM_POWER", "Item Power", itemPower, itemPower));
        }

        switch (item.ItemType)
        {
            case ItemCatalogType.Equipment:
                stats.Add(new("@ITEMDETAILS_STATS_PHYSICAL_ARMOR", "Physical Armor", Math.Abs(Parse(item.PhysicalArmor)), 0));
                stats.Add(new("@ITEMDETAILS_STATS_MAGIC_RESISTANCE", "Magic Resistance", Math.Abs(Parse(item.MagicResistance)), 0));
                stats.Add(new("@ITEMDETAILS_STATS_MAX_HITPOINTS", "Max Health", Math.Abs(Parse(item.HitPointsMax)), 0));
                stats.Add(new("@ITEMDETAILS_STATS_ENERGY_REGENERATION", "Energy Regeneration", Math.Abs(Parse(item.EnergyRegenerationBonus)), 0));
                stats.Add(new("@ITEMDETAILS_STATS_COOLDOWN_REDUCTION", "Cooldown Reduction", Math.Abs(Parse(item.MagicCooldownReduction)), 0));
                stats.Add(new("@ITEMDETAILS_STATS_MOVE_SPEED_BONUS", "Move Speed Bonus", Math.Abs(Parse(item.MoveSpeedBonus)), 0));
                stats.Add(new("@ITEMDETAILS_STATS_HEAL_MODIFIER", "Healing Received Bonus", Math.Abs(Parse(item.HealModifier)), 0));
                break;
            case ItemCatalogType.Weapon:
            case ItemCatalogType.TransformationWeapon:
                var damageKey = item.AttackType?.Contains("magic", StringComparison.OrdinalIgnoreCase) == true
                    ? "@ITEMDETAILS_STATS_ATTACKDAMAGE_MAGICAL"
                    : "@ITEMDETAILS_STATS_ATTACKDAMAGE_PHYSICAL";
                stats.Add(new(damageKey, "Attack Damage", Math.Abs(Parse(item.AttackDamage)), 0));
                stats.Add(new("@ITEMDETAILS_STATS_ATTACK_SPEED", "Attack Speed", Math.Abs(Parse(item.AttackSpeed)), 0));
                stats.Add(new("@ITEMDETAILS_STATS_ATTACK_RANGE", "Attack Range", Math.Abs(Parse(item.AttackRange)), 0));
                stats.Add(new("@ITEMDETAILS_STATS_HITPOINT_REGENERATION_BONUS", "Health Regeneration", Math.Abs(Parse(item.HitPointsRegenerationBonus)), 0));
                break;
            case ItemCatalogType.Mount:
                stats.Add(new("@ITEMDETAILS_STATS_MOUNT_HITPOINTS", "Mount Health", Math.Abs(Parse(item.MountHitPointsMax)), 0));
                stats.Add(new("@ITEMDETAILS_STATS_HITPOINT_REGENERATION", "Health Regeneration", Math.Abs(Parse(item.MountHitPointsRegeneration)), 0));
                break;
            case ItemCatalogType.TrackingItem:
                stats.Add(new("@ITEMDETAILS_STATS_TRACKING_TIME_REDUCTION", "Tracking Time Reduction", Math.Abs(Parse(item.TrackingTimeReduction)), 0));
                stats.Add(new("@ITEMDETAILS_STATS_TRACKING_FAME_TOOL_BONUS", "Tracking Fame Bonus", Math.Abs(Parse(item.TrackingFameBonus)), 0));
                break;
        }

        return stats;
    }

    private IReadOnlyList<CurrentItemCraftSpellRef> ResolveCraftSpells(CurrentItemDetailsMetadata item)
    {
        var result = new List<CurrentItemCraftSpellRef>();
        ResolveCraftSpells(item, new HashSet<string>(StringComparer.Ordinal), result);
        return result;
    }

    private void ResolveCraftSpells(
        CurrentItemDetailsMetadata item,
        ISet<string> visited,
        ICollection<CurrentItemCraftSpellRef> result)
    {
        if (string.IsNullOrWhiteSpace(item.UniqueName) || !visited.Add(item.UniqueName))
        {
            return;
        }

        if (item.ItemType is not (ItemCatalogType.Equipment
            or ItemCatalogType.Weapon
            or ItemCatalogType.TransformationWeapon
            or ItemCatalogType.Mount))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(item.CraftingSpellListReference)
            && _itemsByUniqueName.TryGetValue(item.CraftingSpellListReference, out var referenced))
        {
            ResolveCraftSpells(referenced, visited, result);
        }

        foreach (var spell in item.CraftSpells ?? [])
        {
            if (spell is not null)
            {
                result.Add(spell);
            }
        }
    }

    private static bool IsPassive(CurrentItemCraftSpellRef spell) =>
        !string.IsNullOrWhiteSpace(spell.Slots)
        || spell.UniqueName.Contains("PASSIVE", StringComparison.OrdinalIgnoreCase);

    private static string? GetConsumeSpell(CurrentItemDetailsMetadata item, int enchantmentLevel)
    {
        if (enchantmentLevel <= 0)
        {
            return item.ConsumeSpell;
        }

        var enchantedSpell = item.Enchantments?
            .FirstOrDefault(e => e.EnchantmentLevel == enchantmentLevel)?.ConsumeSpell;
        return string.IsNullOrWhiteSpace(enchantedSpell) ? item.ConsumeSpell : enchantedSpell;
    }

    private static void AddUnique(ICollection<string> target, string? uniqueName)
    {
        if (!string.IsNullOrWhiteSpace(uniqueName)
            && !target.Contains(uniqueName, StringComparer.Ordinal))
        {
            target.Add(uniqueName);
        }
    }

    private static double Parse(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0d;
}
