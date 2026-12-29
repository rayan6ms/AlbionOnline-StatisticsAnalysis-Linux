using System.Globalization;
using Avalonia.Platform;
using StatisticsAnalysisTool.ApplicationCore.Localization;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class DashboardTranslations
{
    private const string LocalizationUri =
        "avares://StatisticsAnalysisTool.LinuxDesktop/Localization/localization.json";

    private readonly LocalizationCatalog _catalog;

    private DashboardTranslations(
        LocalizationCatalog catalog,
        CultureInfo culture)
    {
        _catalog = catalog;
        Culture = culture;
    }

    public CultureInfo Culture { get; }
    public string CultureName => Culture.IetfLanguageTag;
    public string Title => T("DASHBOARD");
    public string Dashboard => T("DASHBOARD");
    public string ItemSearch => T("ITEM_SEARCH");
    public string Logging => T("LOGGING");
    public string Dungeons => T("DUNGEONS");
    public string TodayTitle => T("TODAY");
    public string TotalOverview => T("TOTAL_OVERVIEW");
    public string SoloDungeon => T("SOLO_DUNGEON");
    public string StandardDungeon => T("STANDARD_DUNGEON");
    public string AvalonianDungeon => T("AVALONIAN_DUNGEON");
    public string Hellgate => T("HELLGATE");
    public string Expedition => T("EXPEDITION");
    public string HceExpedition => T("HCE_EXPEDITION");
    public string Mists => T("MISTS");
    public string MistsDungeon => T("MISTS_DUNGEON");
    public string AbyssalDepths => T("ABYSSALDEPTHS");
    public string Unknown => T("UNKNOWN");
    public string Flat => TranslateOrFallback("FLAT", "Flat");
    public string HourAbbreviation => T("HOUR_ABBREVIATION");
    public string AverageAbbreviation => T("AVERAGE_ABBREVIATION");
    public string Average => T("AVERAGE");
    public string Type => T("TYPE");
    public string NumberOfDungeons => T("NUMBER_OF_DUNGEONS");
    public string NumberOfDungeonFloors => T("NUMBER_OF_DUNGEON_FLOORS");
    public string RunTime => T("RUN_TIME");
    public string SelectToDelete => T("SELECT_TO_DELETE");
    public string ClusterType => T("CLUSTER_TYPE");
    public string CheckPoint => T("CHECKPOINT");
    public string TotalLootedValue => T("TOTAL_LOOT_VALUE");
    public string MostValuableLoot => T("MOST_VALUABLE_LOOT");
    public string Common => TranslateOrFallback("COMMON", "Common");
    public string Uncommon => T("UNCOMMON");
    public string Rare => T("RARE");
    public string Epic => TranslateOrFallback("EPIC", "Epic");
    public string Legendary => T("LEGENDARY");
    public string Solo => T("SOLO");
    public string Avalon => T("AVALON");
    public string LockedChest => T("LOCKED_CHEST");
    public string UnknownChest => T("UNKNOWN_CHEST");
    public string BossChest => T("BOSS_CHEST");
    public string BookChest => T("BOOK_CHEST");
    public string CombatBuff => T("COMBAT_BUFF");
    public string SilverShrine => T("SILVER_SHRINE");
    public string FameShrine => T("FAME_SHRINE");
    public string KilledBy => T("KILLED_BY");
    public string ChestStats => T("CHEST_STATS");
    public string BookChestStats => T("BOOK_CHEST_STATS");
    public string StandardChests => TranslateOrFallback("STANDARD_CHESTS", "Standard");
    public string UncommonChests => TranslateOrFallback("UNCOMMON_CHESTS", "Uncommon");
    public string RareChests => TranslateOrFallback("RARE_CHESTS", "Rare");
    public string LegendaryChests => TranslateOrFallback("LEGENDARY_CHESTS", "Legendary");
    public string Fights => T("FIGHTS");
    public string DeleteAndReset => T("DELETE_AND_RESET");
    public string DeleteSelectedDungeons => T("DELETE_SELECTED_DUNGEONS");
    public string DeleteZeroFameDungeons => T("DELETE_ZERO_FAME_DUNGEONS");
    public string ResetDungeonTracking => T("RESET_DUNGEON_TRACKING");
    public string ResetTodaysDungeons => T("RESET_TODAYS_DUNGEONS");
    public string DungeonClosedSoundActive =>
        TranslateOrFallback("DUNGEON_CLOSED_SOUND_ACTIVE", "Dungeon closed sound active");
    public string DungeonTimer => TranslateOrFallback("DUNGEON_TIMER", "Dungeon timer");
    public string Safe => T("SAFE");
    public string ResetDungeonTimer => TranslateOrFallback("RESET_DUNGEON_TIMER", "Reset dungeon timer");
    public string SureResetDungeonTracking =>
        T("SURE_YOU_WANT_TO_RESET_DUNGEON_TRACKER");
    public string SureResetTodaysDungeons =>
        T("SURE_YOU_WANT_TO_RESET_DUNGEONS");
    public string SureDeleteSelectedDungeons =>
        T("SURE_YOU_WANT_TO_DELETE_SELECTED_DUNGEONS");
    public string SureDeleteZeroFameDungeons =>
        T("SURE_YOU_WANT_TO_DELETE_ZERO_FAME_DUNGEONS");
    public string DungeonHistoryMalformed =>
        "Dungeon history is malformed; the source file was preserved.";
    public string DungeonHistorySaveFailed =>
        "Dungeon history could not be saved.";
    public string DungeonSettingsSaveFailed =>
        "Dungeon settings could not be saved.";
    public string TimeRange => T("TIME_RANGE");
    public string Enchantment => T("ENCHANTMENT");
    public string TotalRuns => T("TOTAL_RUNS");
    public string TotalFame => T("TOTAL_FAME");
    public string TotalReSpec => T("TOTAL_RESPEC");
    public string TotalMight => T("TOTAL_MIGHT");
    public string TotalFavor => T("TOTAL_FAVOR");
    public string TotalSilver => T("TOTAL_SILVER");
    public string DungeonDeaths => T("DUNGEON_DEATHS");
    public string AverageRunTime => T("AVERAGE_RUN_TIME");
    public string DungeonOverview => T("DUNGEON_OVERVIEW");
    public string MostProfitableTier => T("MOST_PROFITABLE_TIER");
    public string LootValuePerHour => T("LOOT_VALUE_PER_HOUR");
    public string MostPlayedTier => T("MOST_PLAYED_TIER");
    public string BestDungeonMap => T("BEST_DUNGEON_MAP");
    public string AverageLootPerRun => T("AVERAGE_LOOT_PER_RUN");
    public string FastestRun => T("FASTEST_RUN");
    public string PartySize => T("PARTY_SIZE");
    public string AverageChestsPerRun => T("AVERAGE_CHESTS_PER_RUN");
    public string RunEfficiency => T("RUN_EFFICIENCY");
    public string AverageFamePerRun => T("AVERAGE_FAME_PER_RUN");
    public string AverageDuration => T("AVERAGE_DURATION");
    public string SettingsAndReset => T("SETTINGS_AND_RESET");
    public string ContentRuns => T("CONTENT_RUNS");
    public string StaticDungeons => T("STATIC_DUNGEONS");
    public string AncientLands => T("DRAGONAREA");
    public string CorruptedDungeon => T("CORRUPTED_DUNGEON");
    public string Duo => T("DUO");
    public string TotalValue => T("TOTAL_VALUE");
    public string OtherLoot => T("OTHER_LOOT");
    public string NormalChest => T("NORMAL_CHEST");
    public string BrecilianStanding => T("BRECILIAN_STANDING");
    public string FactionCoins => T("FACTION_COINS");
    public string ShowFewerChests => T("SHOW_FEWER_CHESTS");
    public string ShowFewerItems => T("SHOW_FEWER_ITEMS");
    public string ShowFewerCombatEvents => T("SHOW_FEWER_COMBAT_EVENTS");
    public string FormatMoreChests(int count) => Format("MORE_CHESTS", count);
    public string FormatMoreItems(int count) => Format("MORE_ITEMS", count);
    public string FormatMoreCombatEvents(int count) => Format("MORE_COMBAT_EVENTS", count);
    public string DamageMeter => T("DAMAGE_METER");
    public string Live => T("LIVE");
    public string Meter => T("METER");
    public string TopStats => T("TOP_STATS");
    public string YourStats => T("YOUR_STATS");
    public string Snapshots => T("SNAPSHOTS");
    public string DeleteSelectedSnapshot => T("DELETE_SELECTED_SNAPSHOT");
    public string DeleteAllSnapshots => T("DELETE_ALL_SNAPSHOTS");
    public string SureDeleteAllSnapshots =>
        T("SURE_YOU_WANT_TO_DELETE_ALL_SNAPSHOTS");
    public string Autosave => T("AUTOSAVE");
    public string ResetDamageMeter => T("RESET_DAMAGE_METER");
    public string SureResetDamageMeter =>
        T("SURE_YOU_WANT_TO_RESET_DAMAGE_METER");
    public string Yes => T("YES");
    public string No => T("NO");
    public string DamageMeterOnOff => T("DAMAGE_METER_ON_OFF");
    public string ResetBeforeCombat => T("RESET_BEFORE_COMBAT");
    public string SnapshotAfterMapChange => T("SNAPSHOT_AFTER_MAP_CHANGE");
    public string CopyShortDamageMeter =>
        T("COPY_SHORT_DAMAGE_METER_TO_THE_CLIPBOARD");
    public string OnlyDamageToPlayers =>
        T("ONLY_DAMAGE_TO_PLAYERS_COUNTS");
    public string SortByDamage => T("SORT_BY_DAMAGE");
    public string SortByDps => T("SORT_BY_DPS");
    public string SortByName => T("SORT_BY_NAME");
    public string SortByHeal => T("SORT_BY_HEAL");
    public string SortByHps => T("SORT_BY_HPS");
    public string SortByMob => T("SORT_BY_MOB");
    public string TakenDamage => T("TAKEN_DAMAGE");
    public string Display => T("DISPLAY");
    public string Content => T("CONTENT");
    public string AllContentTypes => T("ALL_CONTENT_TYPES");
    public string FirstAttackTime => T("FIRST_ATTACK_TIME");
    public string Players => T("PLAYERS");
    public string TotalDamageTop5 => T("TOTAL_DAMAGE_TOP_5");
    public string EffectiveHealingTop5 => T("EFFECTIVE_HEALING_TOP_5");
    public string TopMobKillContributionTop5 =>
        T("TOP_MOB_KILL_CONTRIBUTION_TOP_5");
    public string DamageByType => T("DAMAGE_BY_TYPE");
    public string DamageByAbilityTop10 => T("DAMAGE_BY_ABILITY_TOP_10");
    public string Ability => T("ABILITY");
    public string PercentOfTotal => T("PERCENT_OF_TOTAL");
    public string TopHealer => T("TOP_HEALER");
    public string TopDamageTaken => T("TOP_DAMAGE_TAKEN");
    public string TotalTrackedFights => T("TOTAL_TRACKED_FIGHTS");
    public string PhysicalDamage => T("PHYSICAL_DAMAGE");
    public string MagicDamage => T("MAGIC_DAMAGE");
    public string TrueDamage => T("TRUE_DAMAGE");
    public string OpenExtendedDamageMeter =>
        T("OPEN_EXTENDED_DAMAGE_METER_WINDOW");
    public string CopyToClipboard => T("COPY_TO_CLIPBOARD");
    public string TakeDamageMeterSnapshot =>
        T("TAKE_A_SNAPSHOT_OF_DAMAGE_METER_DESCRIPTION");
    public string DamageMeterDescription1 =>
        T("DAMAGE_METER_DESCRIPTION_1");
    public string DamageMeterDescription2 =>
        T("DAMAGE_METER_DESCRIPTION_2");
    public string CombatTime => T("COMBAT_TIME");
    public string Name => T("NAME");
    public string DmgPercent => T("DMG_PERCENT");
    public string DamageHeal => T("DAMAGE_HEAL");
    public string Ticks => T("TICKS");
    public string BiggestSingleHitTop5 =>
        T("BIGGEST_SINGLE_HIT_TOP_5");
    public string BiggestSingleHealTop5 =>
        T("BIGGEST_SINGLE_HEAL_TOP_5");
    public string LastHitsTop5 => T("LAST_HITS_TOP_5");
    public string OverhealTop5 => T("OVERHEAL_TOP_5");
    public string DamageTakenTop5 => T("DAMAGE_TAKEN_TOP_5");
    public string BurstDamageFiveSecondsTop5 =>
        T("BURST_DAMAGE_5_SECONDS_TOP_5");
    public string BurstDamageTenSecondsTop5 =>
        T("BURST_DAMAGE_10_SECONDS_TOP_5");
    public string AttackedMobsPlayersTop5 =>
        T("ATTACKED_MOBS_PLAYERS_TOP_5");
    public string YourStatsDamageSection =>
        T("YOUR_STATS_DAMAGE_SECTION");
    public string YourStatsHealingSection =>
        T("YOUR_STATS_HEALING_SECTION");
    public string YourStatsDefenseSection =>
        T("YOUR_STATS_DEFENSE_SECTION");
    public string YourStatsCombatSection =>
        T("YOUR_STATS_COMBAT_SECTION");
    public string TotalDamage => T("TOTAL_DAMAGE");
    public string TotalDps => T("TOTAL_DPS");
    public string PeakDpsThreeSeconds => T("PEAK_DPS_3_SECONDS");
    public string PeakDpsFiveSeconds => T("PEAK_DPS_5_SECONDS");
    public string PeakDpsTenSeconds => T("PEAK_DPS_10_SECONDS");
    public string BiggestHit => T("BIGGEST_HIT");
    public string PveDamage => T("PVE_DAMAGE");
    public string PvpDamage => T("PVP_DAMAGE");
    public string TotalHealing => T("TOTAL_HEALING");
    public string EffectiveHealing => T("EFFECTIVE_HEALING");
    public string OverhealPercent => T("OVERHEAL_PERCENT");
    public string HealingTargetsTopThree => T("HEALING_TARGETS_TOP_3");
    public string DamageTaken => T("DAMAGE_TAKEN");
    public string Dtps => T("DTPS");
    public string DtpsTooltip => T("DTPS_TOOLTIP");
    public string BiggestDamageTakenBySpellTopThree =>
        T("BIGGEST_DAMAGE_TAKEN_BY_SPELL_TOP_3");
    public string FightCount => T("FIGHT_COUNT");
    public string AverageFightDuration => T("AVERAGE_FIGHT_DURATION");
    public string TradeMonitoring => T("TRADE_MONITORING");
    public string Gathering => T("GATHERING");
    public string Crafting => T("CRAFTING");
    public string Party => T("PARTY");
    public string Guild => T("GUILD");
    public string StorageHistory => T("STORAGE_HISTORY");
    public string MapHistory => T("MAP_HISTORY");
    public string PlayerInformation => T("PLAYER_INFORMATION");
    public string Donations => T("DONATIONS");
    public string Thanks => T("THANKS");
    public string Settings => T("SETTINGS");
    public string Status => T("STATUS");
    public string StatusInGame => T("STATUS_IN_GAME");
    public string StatusLoggedOut => T("STATUS_LOGGED_OUT");
    public string StatusServerUndetected => T("STATUS_SERVER_UNDETECTED");
    public string StatusServerDetectedFormat =>
        T("STATUS_SERVER_DETECTED_FORMAT");
    public string StatusServerAmerica => T("STATUS_SERVER_AMERICA");
    public string StatusServerAsia => T("STATUS_SERVER_ASIA");
    public string StatusServerEurope => T("STATUS_SERVER_EUROPE");
    public string StatusCharacterUndetected =>
        T("STATUS_CHARACTER_UNDETECTED");
    public string StatusCharacterDetectedFormat =>
        T("STATUS_CHARACTER_DETECTED_FORMAT");
    public string StatusLocationUndetected =>
        T("STATUS_LOCATION_UNDETECTED");
    public string StatusLocationDetected => T("STATUS_LOCATION_DETECTED");
    public string Username => T("USERNAME");
    public string CurrentMap => T("CURRENT_MAP");
    public string Fame => T("FAME");
    public string Silver => T("SILVER");
    public string ReSpec => T("RESPEC");
    public string Faction => T("FACTION");
    public string FactionFame => $"{Faction} {Fame}";
    public string FactionPoints => T("FACTION_POINTS");
    public string Might => T("MIGHT");
    public string Favor => T("FAVOR");
    public string ResetTrackingCounter => T("RESET_TRACKING_COUNTER");
    public string ResetTrackingNotifications =>
        T("RESET_TRACKING_NOTIFICATIONS");
    public string SureResetTrackingNotifications =>
        T("SURE_YOU_WANT_TO_RESET_TRACKING_NOTIFICATIONS");
    public string SelectChestLogFiles => T("SELECT_CHEST_LOG_FILES");
    public string SelectLootLogFiles => T("SELECT_LOOT_LOG_FILES");
    public string ExportLootToFile => T("EXPORT_LOOT_TO_FILE");
    public string ExportLootToJsonFile => T("EXPORT_LOOT_TO_JSON_FILE");
    public string SaveLootComparatorState =>
        T("SAVE_LOOT_COMPARATOR_STATE");
    public string LoadLootComparatorState =>
        T("LOAD_LOOT_COMPARATOR_STATE");
    public string DeleteLootComparatorState =>
        T("DELETE_LOOT_COMPARATOR_STATE");
    public string LootComparatorSaveNamePrompt =>
        T("LOOT_COMPARATOR_SAVE_NAME_PROMPT");
    public string LootComparatorLoadConfirmation =>
        T("LOOT_COMPARATOR_LOAD_CONFIRMATION");
    public string LootComparatorDeleteConfirmation =>
        T("LOOT_COMPARATOR_DELETE_CONFIRMATION");
    public string MapChangeReset => T("MAP_CHANGE_RESET");
    public string OpenExtendedDashboardWindow =>
        T("OPEN_EXTENDED_DASHBOARD_WINDOW");
    public string Today => T("TODAY").ToLower(Culture);
    public string Week => T("WEEK").ToLower(Culture);
    public string Month => T("MONTH").ToLower(Culture);
    public string TodaySuffix => $"/{Today}";
    public string WeekSuffix => $"/{Week}";
    public string MonthSuffix => $"/{Month}";
    public string Kills => T("KILLS");
    public string SoloKills => T("SOLO_KILLS");
    public string Deaths => T("DEATHS");
    public string LastUpdate => T("LAST_UPDATE");
    public string DataFromAlbionOnlineServers =>
        T("DATA_FROM_ALBION_ONLINE_SERVERS");
    public string DataFromAlbionOnlineServersFootnote =>
        $"*{DataFromAlbionOnlineServers}";
    public string LastUpdatePrefix => $"{LastUpdate}: ";
    public string AverageItemPowerWhenKilling =>
        T("AVERAGE_ITEM_POWER_WHEN_KILLING");
    public string AverageItemPowerOfTheKilledEnemies =>
        T("AVERAGE_ITEM_POWER_OF_THE_KILLED_ENEMIES");
    public string AverageItemPowerWhenDying =>
        T("AVERAGE_ITEM_POWER_WHEN_DYING");
    public string PaidSilverForReSpecThisSession =>
        T("PAID_SILVER_FOR_RESPEC_THIS_SESSION");
    public string PaidSilverForReSpecPerHour =>
        T("PAID_SILVER_FOR_RESPEC_PER_HOUR");
    public string RepairCostsToday => T("REPAIR_COSTS_TODAY");
    public string RepairCostsLast7Days => T("REPAIR_COSTS_LAST_7_DAYS");
    public string RepairCostsLast30Days => T("REPAIR_COSTS_LAST_30_DAYS");
    public string KillsDeaths => T("KILLS_DEATHS");
    public string KillsDeathsLoading => T("KILLS_DEATHS_LOADING");
    public string LootedChests => T("LOOTED_CHESTS");
    public string RepairCosts => T("REPAIR_COSTS");
    public string History => T("HISTORY");
    public string Last7Days => T("LAST_7_DAYS");
    public string Last30Days => T("LAST_30_DAYS");
    public string Last365Days => T("LAST_365_DAYS");
    public string RandomSoloDungeons => T("RANDOM_SOLO_DUNGEONS");
    public string RandomGroupDungeons => T("RANDOM_GROUP_DUNGEONS");
    public string AvalonianRoads => T("AVALONIAN_ROADS");
    public string OpenWorld => T("OPEN_WORLD");
    public string HellGates => T("HELLGATES");
    public string Corrupted => T("CORRUPTED");
    public string Hours => T("HOURS");
    public string Days => T("DAYS");
    public string Loading => T("LOADING");
    public string Generally => T("GENERALLY");
    public string Wood => T("WOOD");
    public string Fiber => T("FIBER");
    public string Hide => T("HIDE");
    public string Ore => T("ORE");
    public string Rock => T("ROCK");
    public string Fishing => T("FISHING");
    public string GatheringActive => T("GATHERING_ACTIVE");
    public string DeleteSelectedResources => T("DELETE_SELECTED_RESOURCES");
    public string SelectDeselectAll => T("SELECT_DESELECT_ALL");
    public string Hour => T("HOUR");
    public string ThisWeek => T("THIS_WEEK");
    public string LastWeek => T("LAST_WEEK");
    public string Total => T("TOTAL");
    public string Standard => T("STANDARD");
    public string Bonus => T("BONUS");
    public string Premium => T("PREMIUM");
    public string AmountOfMiningProcesses =>
        T("AMOUNT_OF_MINING_PROCESSES");
    public string Item => T("ITEM");
    public string In => T("IN");
    public string Time => T("TIME");
    public string ResourceValue => T("RESOURCE_VALUE");
    public string PerHour => T("PER_HOUR");
    public string TotalMarketValue => T("TOTAL_MARKET_VALUE");
    public string GatheringChartResourceAmount =>
        T("GATHERING_CHART_VALUE_RESOURCE_AMOUNT");
    public string GatheringChartResourceSilverValue =>
        T("GATHERING_CHART_VALUE_RESOURCE_SILVER_VALUE");
    public string NeverDelete => T("NEVER_DELETE");
    public string DeleteAfter7Days => T("DELETE_AFTER_7_DAYS");
    public string DeleteAfter14Days => T("DELETE_AFTER_14_DAYS");
    public string DeleteAfter30Days => T("DELETE_AFTER_30_DAYS");
    public string DeleteAfter365Days => T("DELETE_AFTER_365_DAYS");
    public string NoGatheringData => "NO GATHERING DATA";
    public string GatheringItemUnavailable =>
        "ITEM DATA NOT LOADED";
    public string SelectAlbionMainGameFolder =>
        T("SELECT_ALBION_ONLINE_MAIN_GAME_FOLDER");
    public string SelectCorrectAlbionMainGameFolder =>
        T("PLEASE_SELECT_A_CORRECT_ALBION_ONLINE_MAIN_GAME_FOLDER");
    public string SelectCorrectFolder => T("PLEASE_SELECT_A_CORRECT_FOLDER");
    public string SelectMainGameFolder => T("SELECT_MAIN_GAME_FOLDER_DOTS");
    public string Confirm => T("CONFIRM");
    public string StandaloneLauncher => T("STANDALONE_LAUNCHER");
    public string StandaloneLauncherMessage =>
        T("STANDALONE_LAUNCHER_MESSAGE");
    public string SteamLauncher => T("STEAM_LAUNCHER");
    public string SteamLauncherMessage => T("STEAM_LAUNCHER_MESSAGE");
    public string FirstStartGuideTitle => T("FIRST_START_GUIDE_TITLE");
    public string FirstStartGuideBack => T("FIRST_START_GUIDE_BACK");
    public string FirstStartGuideNext => T("FIRST_START_GUIDE_NEXT");
    public string FirstStartGuideFinish => T("FIRST_START_GUIDE_FINISH");
    public string Language => T("LANGUAGE");
    public string RestartRequired => T("RESTART_REQUIRED");
    public string MainGameFolderPath => T("MAIN_GAME_FOLDER_PATH");
    public string Server => T("SERVER");
    public string StartupUserDataServer => T("STARTUP_USER_DATA_SERVER");
    public string StartupUserDataServerDescription =>
        T("STARTUP_USER_DATA_SERVER_DESCRIPTION");
    public string Tracking => T("TRACKING");
    public string PacketProvider => T("PACKET_PROVIDER");
    public string Save => T("SAVE");
    public string FirstStartLanguageDescription =>
        T("FIRST_START_GUIDE_LANGUAGE_DESCRIPTION");
    public string FirstStartLanguageValidation =>
        T("FIRST_START_GUIDE_SELECT_LANGUAGE_VALIDATION");
    public string FirstStartServerTitle =>
        T("FIRST_START_GUIDE_START_SERVER_TITLE");
    public string FirstStartServerDescription =>
        T("FIRST_START_GUIDE_START_SERVER_DESCRIPTION");
    public string FirstStartServerValidation =>
        T("FIRST_START_GUIDE_SELECT_START_SERVER_VALIDATION");
    public string FirstStartTrackingTitle =>
        T("FIRST_START_GUIDE_TRACKING_MODE_TITLE");
    public string FirstStartTrackingDescription =>
        T("FIRST_START_GUIDE_TRACKING_MODE_DESCRIPTION");
    public string FirstStartTrackingValidation =>
        T("FIRST_START_GUIDE_SELECT_TRACKING_MODE_VALIDATION");
    public string NavigationTabVisibility =>
        T("NAVIGATION_TAB_VISIBILITY");
    public string FirstStartNavigationDescription =>
        T("FIRST_START_GUIDE_NAVIGATION_TABS_DESCRIPTION");
    public string WhyDonate => T("WHY_DONATE");
    public string WhyDonateDescription => T("WHY_DONATE_DESCRIPTION");
    public string HowCanIDonate => T("HOW_CAN_I_DONATE");
    public string DonationDescription => T("DONATION_DESCRIPTION");
    public string TopDonationsThisMonth => T("TOP_DONATIONS_THIS_MONTH");
    public string TopRealMoneyDonations => T("TOP_REAL_MONEY_DONATIONS");
    public string TopDonationsAllTime => T("TOP_DONATIONS_ALL_TIME");
    public string NoDonationsYet => T("NO_DONATION_YET");
    public string ItemsAreConvertedToSilver => T("ITEMS_ARE_CONVERTED_TO_SILVER");
    public string ThankYou => T("THANK_YOU");
    public string SiphonedEnergy => T("SIPHONED_ENERGY");
    public string LootLogChecker => TranslateOrFallback("LOOT_LOG_CHECKER", "Loot Log Checker");
    public string Details => T("DETAILS");
    public string DeleteSelectedEntries => T("DELETE_SELECTED_ENTRIES");
    public string SureDeleteSelectedEntries =>
        T("SURE_YOU_WANT_TO_DELETE_SELECTED_ENTRIES");
    public string SelectToDisable => T("SELECT_TO_DISABLE");
    public string AddOrRemoveManually => T("ADD_OR_REMOVE_MANUALLY");
    public string CharacterName => T("CHARACTER_NAME");
    public string Operator => T("OPERATOR");
    public string Deposit => T("DEPOSIT");
    public string Withdraw => T("WITHDRAW");
    public string Quantity => T("QUANTITY");
    public string AddEntry => T("ADD_ENTRY");
    public string ExportSiphonedEnergyList => T("EXPORT_SIPHONED_ENERGY_LIST");
    public string ExportAsCsv => T("EXPORT_AS_CSV");
    public string ResetFilters => T("RESET_FILTERS");
    public string SiphonedEnergyDescription1 =>
        T("SIPHONED_ENERGY_DESCRIPTION1");
    public string SiphonedEnergyDescription2 =>
        T("SIPHONED_ENERGY_DESCRIPTION2");
    public string SiphonedEnergyDescription3 =>
        T("SIPHONED_ENERGY_DESCRIPTION3");
    public string SiphonedEnergyDescription4 =>
        T("SIPHONED_ENERGY_DESCRIPTION4");
    public string Tier => T("TIER");
    public string Zone => T("ZONE");
    public string Note => T("NOTE");
    public string DeleteAllMapHistoryEntries =>
        T("DELETE_ALL_MAP_HISTORY_ENTRIES");
    public string SureDeleteAllMapHistoryEntries =>
        T("SURE_YOU_WANT_TO_DELETE_ALL_MAP_HISTORY_ENTRIES");
    public string SafeArea => T("SAFE_AREA");
    public string YellowZone => T("YELLOW_ZONE");
    public string RedZone => T("RED_ZONE");
    public string BlackZone => T("BLACK_ZONE");
    public string AvalonRoad => T("AVALON_ROAD");
    public string Island => T("ISLAND");
    public string UnknownZone => T("UNKNOWN_ZONE");
    public string CorruptedLair => T("CORRUPTED_LAIR");
    public string Hideout => T("HIDEOUT");
    public string Arena => T("ARENA");
    public string Bank => T("BANK");
    public string DeleteCurrentStorage => T("DELETE_SELECTED_STORAGE");
    public string SureDeleteSelectedStorage =>
        T("SURE_YOU_WANT_TO_DELETE_SELECTED_STORAGE");
    public string TotalBankValue => T("TOTAL_BANK_VALUE");
    public string TotalChestValue => T("TOTAL_CHEST_VALUE");
    public string TotalWeight => T("TOTAL_WEIGHT");
    public string CurrentRepairCosts => T("CURRENT_REPAIR_COSTS");
    public string ShowTotalAvgPricesOnItem =>
        T("SHOW_TOTAL_AVG_PRICES_ON_ITEM");
    public string StorageName => T("STORAGE_NAME");
    public string Location => T("LOCATION");
    public string GuildName => T("GUILD_NAME");
    public string AllianceName => T("ALLIANCE_NAME");
    public string KillFame => T("KILL_FAME");
    public string DeathFame => T("DEATH_FAME");
    public string FameRatio => T("FAME_RATIO");
    public string TotalKills => T("TOTAL_KILLS");
    public string GvgKills => T("GVG_KILLS");
    public string GvgWon => T("GVG_WON");
    public string CrystalLeague => T("CRYSTAL_LEAGUE");
    public string Royal => T("ROYAL");
    public string Outlands => T("OUTLANDS");
    public string Pvp => T("PVP");
    public string Pve => T("PVE");
    public string SearchedPlayer => T("SEARCHED_PLAYER");
    public string LocalPlayer => T("LOCAL_PLAYER");
    public string Search => T("SEARCH");
    public string Cancel => T("CANCEL");
    public string DeathAlert => T("DEATH_ALERT");
    public string PartyBuilder => T("PARTY_BUILDER");
    public string SelectForDeathAlert => T("SELECT_FOR_DEATH_ALERT");
    public string Conditions => T("CONDITIONS");
    public string MinimalItemPower => T("MINIMAL_ITEM_POWER");
    public string MinimalBasicItemPower => T("MINIMAL_BASIC_ITEM_POWER");
    public string MaximumItemPower => T("MAXIMUM_ITEM_POWER");
    public string MaximumBasicItemPower => T("MAXIMUM_BASIC_ITEM_POWER");
    public string PartyInformation => T("PARTY_INFORMATION");
    public string AverageIp => T("AVERAGE_IP");
    public string AverageBasicIp => T("AVERAGE_BIP");
    public string Descriptions => T("DESCRIPTIONS");
    public string PlayerIsNotInspected => T("PLAYER_IS_NOT_INSPECTED");
    public string IpOrBipBetweenMinAndMaxRange =>
        T("IP_OR_BIP_BETWEEN_MIN_AND_MAX_RANGE");
    public string IpOrBipOverMaxRange => T("IP_OR_BIP_OVER_MAX_RANGE");
    public string IpOrBipUnderMinRange => T("IP_OR_BIP_UNDER_MIN_RANGE");
    public string AmericaServer => T("AMERICA_SERVER");
    public string AsiaServer => T("ASIA_SERVER");
    public string EuropeServer => T("EUROPE_SERVER");
    public string ItemCrafting => $"{Item} {Crafting}";
    public string BlackMarket => "Black Market";
    public string LossExplorer => T("LOSS_EXPLORER");
    public string Equipment => T("EQUIPMENT");
    public string Inventory => T("INVENTORY");
    public string NoData => T("NO_DATA");
    public string LossExplorerLoadHint => T("LOSS_EXPLORER_LOAD_HINT");
    public string LossExplorerLoadError => T("LOSS_EXPLORER_LOAD_ERROR");
    public string LossExplorerServerUnavailable => T("LOSS_EXPLORER_SERVER_UNAVAILABLE");
    public string MainLabel => T("MAIN");
    public string HistoryLabel => T("HISTORY");
    public string RealMoneyPrice => T("REAL_MONEY_PRICE");
    public string Monitoring => TranslateOrFallback("MONITORING", "Monitoring");
    public string ItemMonitoringDescription => T("ITEM_MONITORING_DESCRIPTION");
    public string PriceMonitoring => T("PRICE_MONITORING");
    public string PriceMonitoringDescription => T("PRICE_MONITORING_DESCRIPTION");
    public string PriceLimit => T("PRICE_LIMIT");
    public string MaximumPriceAge => T("MAXIMUM_PRICE_AGE");
    public string MinutesLabel => T("MINUTES");
    public string IsAlertActiveLabel => TranslateOrFallback("IS_ALERT_ACTIVATE", "Is alert active");
    public string MarketAvailability => T("MARKET_AVAILABILITY");
    public string MarketAvailabilityDescription => T("MARKET_AVAILABILITY_DESCRIPTION");
    public string BlackMarketBuyOrderMonitoring => T("BLACK_MARKET_BUY_ORDER_MONITORING");
    public string BlackMarketBuyOrderMonitoringDescription => T("BLACK_MARKET_BUY_ORDER_MONITORING_DESCRIPTION");
    public string MinimumBuyOrderPrice => T("MINIMUM_BUY_ORDER_PRICE");
    public string PlayAlertSound => T("PLAY_ALERT_SOUND");
    public string Durability => T("DURABILITY");
    public string CanBeOvercharged => T("CAN_BE_OVERCHARGED");
    public string ShowInMarketplace => TranslateOrFallback("SHOW_IN_MARKETPLACE", "Show in marketplace");
    public string Weight => T("WEIGHT");
    public string Spells => TranslateOrFallback("SPELLS", "Spells");
    public string ActiveSpells => TranslateOrFallback("ACTIVE", "Active");
    public string PassiveSpells => TranslateOrFallback("PASSIVE", "Passive");
    public string CityLabel => T("CITY");
    public string SellPriceMin => T("SELL_PRICE_MIN");
    public string SellPriceMinDate => T("SELL_PRICE_MIN_DATE");
    public string SellPriceMax => T("SELL_PRICE_MAX");
    public string SellPriceMaxDate => T("SELL_PRICE_MAX_DATE");
    public string BuyPriceMin => T("BUY_PRICE_MIN");
    public string BuyPriceMinDate => T("BUY_PRICE_MIN_DATE");
    public string BuyPriceMax => T("BUY_PRICE_MAX");
    public string BuyPriceMaxDate => T("BUY_PRICE_MAX_DATE");
    public string InformationLabel => T("INFORMATION");
    public string StatsLabel => T("STATS");
    public string FormatLossExplorerLoadingEvents(int pageCount) => Format("LOSS_EXPLORER_LOADING_EVENTS", pageCount);
    public string FormatLossExplorerLoadingPrices(int batch, int total) => Format("LOSS_EXPLORER_LOADING_PRICES", batch, total);
    public string FormatLossExplorerReady(int observedDays, DateTime localTimestamp) => Format("LOSS_EXPLORER_READY", observedDays, localTimestamp);
    public string FormatLossExplorerStoredEvents(long count) => Format("LOSS_EXPLORER_STORED_EVENTS", count);
    public string FormatLossExplorerValuePerDay(decimal value) => Format("LOSS_EXPLORER_VALUE_PER_DAY", value);
    public string FormatLossExplorerUnitValue(ulong value) => Format("LOSS_EXPLORER_UNIT_VALUE", value);
    public string FormatLossExplorerAmountPerDay(decimal value) => Format("LOSS_EXPLORER_AMOUNT_PER_DAY", value);
    public string ShopCategory => T("SHOP_CATEGORY");
    public string ShopSubCategory1 => $"{T("SHOP_SUB_CATEGORY")} 1";
    public string ShopSubCategory2 => $"{T("SHOP_SUB_CATEGORY")} 2";
    public string ShopSubCategory3 => $"{T("SHOP_SUB_CATEGORY")} 3";
    public string Level => T("LEVEL");
    public string Quality => T("QUALITY");
    public string NumberOfRuns => T("NUMBER_OF_RUNS");
    public string Focus => T("FOCUS");
    public string DailyBonusRrr => T("DAILY_BONUS_RRR");
    public string HideoutBonus => T("HIDEOUT_BONUS");
    public string CraftingLocation => T("CRAFTING_LOCATION");
    public string ReturnRatePercent => T("RETURN_RATE_PERCENT");
    public string ExpectedRrr => T("EXPECTED_RRR");
    public string PriceMarket => T("PRICE_MARKET");
    public string StationFee => T("STATION_FEE");
    public string SalesTaxPercent => T("SALES_TAX_PERCENT");
    public string SetupFee => T("SETUP_FEE");
    public string OtherCosts => T("OTHER_COSTS");
    public string SellPrice => T("SELL_PRICE");
    public string NewLabel => T("NEW");
    public string DeleteLabel => T("DELETE");
    public string Prices => T("PRICES");
    public string NoneLabel => T("NONE");
    public string Resources => T("RESOURCES");
    public string Resource => T("RESOURCE");
    public string Icon => T("ICON");
    public string Gross => T("GROSS");
    public string ExpectedReturn => T("EXPECTED_RETURN");
    public string Net => T("NET");
    public string Price => T("PRICE");
    public string NetCost => T("NET_COST");
    public string Journals => T("JOURNALS");
    public string Empty => T("EMPTY");
    public string Full => T("FULL");
    public string Partial => T("PARTIAL");
    public string EmptyPrice => T("EMPTY_PRICE");
    public string FullPrice => T("FULL_PRICE");
    public string Costs => T("COSTS");
    public string Revenue => T("REVENUE");
    public string Notes => T("NOTES");
    public string Results => T("RESULTS");
    public string Output => T("OUTPUT");
    public string TotalCosts => T("TOTAL_COSTS");
    public string SalesNet => T("SALES_NET");
    public string Profit => T("PROFIT");
    public string ProfitPerItem => T("PROFIT_PER_ITEM");
    public string Roi => T("ROI");
    public string BreakEvenPrice => T("BREAK_EVEN_PRICE");
    public string GrossMaterials => T("GROSS_MATERIALS");
    public string NetMaterials => T("NET_MATERIALS");
    public string NonReturnable => T("NON_RETURNABLE");
    public string Station => T("STATION");
    public string JournalCosts => T("JOURNAL_COSTS");
    public string JournalRevenue => T("JOURNAL_REVENUE");
    public string SalesGross => T("SALES_GROSS");
    public string SalesTax => T("SALES_TAX");
    public string WeightBefore => T("WEIGHT_BEFORE");
    public string WeightAfter => T("WEIGHT_AFTER");
    public string SavedCraftings => T("SAVED_CRAFTINGS");
    public string Changed => T("CHANGED");
    public string Runs => T("RUNS");
    public string Daily => T("DAILY");
    public string Normal => T("NORMAL");
    public string Good => T("GOOD");
    public string Outstanding => T("OUTSTANDING");
    public string Excellent => T("EXCELLENT");
    public string Masterpiece => T("MASTERPIECE");
    public string CraftingSaved => T("CRAFTING_SAVED");
    public string CraftingLoaded => T("CRAFTING_LOADED");
    public string CraftingDeleted => T("CRAFTING_DELETED");
    public string CraftingNewStarted => T("CRAFTING_NEW_STARTED");
    public string CraftingSelectItemBeforeSaving => T("CRAFTING_SELECT_ITEM_BEFORE_SAVING");
    public string CraftingSelectItemBeforeLoadingPrices => T("CRAFTING_SELECT_ITEM_BEFORE_LOADING_PRICES");
    public string CraftingMarketPricesLoaded => T("CRAFTING_MARKET_PRICES_LOADED");
    public string CraftingMarketPricesCouldNotBeLoaded => T("CRAFTING_MARKET_PRICES_COULD_NOT_BE_LOADED");
    public string BlackMarketAverageBoughtPrice => "Average bought price";
    public string BlackMarketAverageItemsPerDay => "Average items per day";
    public string BlackMarketLocationHint => "Use the Black Market in Caerleon to capture these values.";
    public string BlackMarketBoughtLast30Days => "Bought last 30 days";
    public string BlackMarketBoughtLast365Days => "Bought last 365 days";
    public string BlackMarketChartRange => "Chart range";
    public string BlackMarketCurrentBuyPrice => "Current buy price";
    public string CheckForUpdate => T("CHECK_FOR_UPDATE");
    public string Notifications => T("NOTIFICATIONS");
    public string Proxy => T("PROXY");
    public string SuggestPreReleaseUpdates => T("SUGGEST_PRE_RELEASE_UPDATES");
    public string AttentionTheseVersionsAreStillBeingTested => T("ATTENTION_THESE_VERSION_ARE_STILL_BEING_TESTED");
    public string OpenToolDirectory => T("OPEN_TOOL_DIRECTORY");
    public string OpenUserDataDirectory => T("OPEN_USER_DATA_DIRECTORY");
    public string CreateDesktopShortcut => T("CREATE_DESKTOP_SHORTCUT");
    public string AnotherAppToStartPath => T("ANOTHER_APP_TO_START_PATH");
    public string WindowAndStartup => T("WINDOW_AND_STARTUP");
    public string StartWithWindows => T("START_WITH_WINDOWS");
    public string StartWithWindowsDescription => T("START_WITH_WINDOWS_DESCRIPTION");
    public string StartInSystemTray => T("START_IN_SYSTEM_TRAY");
    public string StartInSystemTrayDescription => T("START_IN_SYSTEM_TRAY_DESCRIPTION");
    public string MinimizeToSystemTray => T("MINIMIZE_TO_SYSTEM_TRAY");
    public string OpenWithGame => T("OPEN_WITH_GAME");
    public string OpenWithGameDescription => T("OPEN_WITH_GAME_DESCRIPTION");
    public string HideWithGame => T("HIDE_WITH_GAME");
    public string HideWithGameDescription => T("HIDE_WITH_GAME_DESCRIPTION");
    public string StartTrackingWithGame => T("START_TRACKING_WITH_GAME");
    public string StartTrackingWithGameDescription => T("START_TRACKING_WITH_GAME_DESCRIPTION");
    public string StopTrackingWithGame => T("STOP_TRACKING_WITH_GAME");
    public string StopTrackingWithGameDescription => T("STOP_TRACKING_WITH_GAME_DESCRIPTION");
    public string ServerType => T("SERVER_TYPE");
    public string ChangeRequiresAToolRestart => T("CHNAGE_REQUIRES_A_TOOL_RESTART");
    public string AlbionDataProjectBaseUrlWest => T("ALBION_DATA_PROJECT_BASE_URL_WEST");
    public string AlbionDataProjectBaseUrlEast => T("ALBION_DATA_PROJECT_BASE_URL_EAST");
    public string AlbionDataProjectBaseUrlEurope => T("ALBION_DATA_PROJECT_BASE_URL_EUROPE");
    public string TrackingStatus => T("TRACKING_STATUS");
    public string TrackingIsActive => T("TRACKING_IS_ACTIVE");
    public string TrackingIsNotActive => T("TRACKING_IS_NOT_ACTIVE");
    public string PacketFilter => T("PACKET_FILTER");
    public string ResetLabel => T("RESET");
    public string CharacterNameToTrack => T("CHARACTER_NAME_TO_TRACK");
    public string PlayerSelectionWithSameNameInDb => T("PLAYER_SELECTION_WITH_SAME_NAME_IN_DB");
    public string AlarmSoundUsed => T("ALARM_SOUND_USED");
    public string DeathAlarmSoundUsed => T("DEATH_ALERT_SOUND_USED");
    public string Volume => T("VOLUME");
    public string PreviewSound => T("PREVIEW_SOUND");
    public string Debug => T("DEBUG");
    public string DebugConsoleParameters => T("DEBUG_CONSOLE_PARAMETERS");
    public string OpenDebugConsoleWhenStartingTheTool => T("OPEN_DEBUG_CONSOLE_WHEN_STARTING_THE_TOOL");
    public string Backup => T("BACKUP");
    public string BackupInterval => T("BACKUP_INTERVAL");
    public string MaximumNumberOfBackups => T("MAXIMUM_NUMBER_OF_BACKUPS");
    public string BackupStorageDirectoryPath => T("BACKUP_STORAGE_DIRECTORY_PATH");
    public string BackupNow => T("BACKUP_NOW");
    public string TradeLabel => T("TRADE");

    // Dashboard v10.0.6 tabs, filters, and analytics
    public string Loot => T("LOOT");
    public string Combat => T("COMBAT");
    public string Economy => T("ECONOMY");
    public string Mobs => TranslateOrFallback("MOBS", "Mobs");
    public string Session => T("SESSION");
    public string AllSessions => T("ALL_SESSIONS");
    public string AllContent => TranslateOrFallback("ALL_CONTENT", "All content");
    public string ResetSession => T("RESET_SESSION");
    public string ResetSessionOnMapChange => T("RESET_SESSION_ON_MAP_CHANGE");
    public string SessionTime => T("SESSION_TIME");
    public string FactionStanding => T("FACTION_STANDING");
    public string TopFameSources => TranslateOrFallback("TOP_FAME_SOURCES", "Top Fame Sources");
    public string TopSilverSources => TranslateOrFallback("TOP_SILVER_SOURCES", "Top Silver Sources");
    public string ContentRanking => TranslateOrFallback("CONTENT_RANKING", "Content Ranking");
    public string LootSummary => TranslateOrFallback("LOOT_SUMMARY", "Loot Summary");
    public string AverageLootValue => T("AVERAGE_LOOT_VALUE");
    public string LootPerHour => TranslateOrFallback("LOOT_PER_HOUR", "Loot / Hour");
    public string RecentLoot => TranslateOrFallback("RECENT_LOOT", "Recent Loot");
    public string MostValuableItems => TranslateOrFallback("MOST_VALUABLE_ITEMS", "Most Valuable Items");
    public string ValueDistribution => TranslateOrFallback("VALUE_DISTRIBUTION", "Value Distribution");
    public string TierDistribution => TranslateOrFallback("TIER_DISTRIBUTION", "Tier Distribution");
    public string EnchantmentDistribution => TranslateOrFallback("ENCHANTMENT_DISTRIBUTION", "Enchantment Distribution");
    public string TopAreas => TranslateOrFallback("TOP_AREAS", "Top Areas");
    public string Knockouts => TranslateOrFallback("KNOCKOUTS", "Knockouts");
    public string KnockedOut => TranslateOrFallback("KNOCKED_OUT", "Knocked Out");
    public string KillDeathRatio => TranslateOrFallback("KILL_DEATH_RATIO", "K/D Ratio");
    public string PlayerCorpseLoot => TranslateOrFallback("PLAYER_CORPSE_LOOT", "Player Corpse Loot");
    public string TopKillLocations => TranslateOrFallback("TOP_KILL_LOCATIONS", "Top Kill Locations");
    public string TopDeathLocations => TranslateOrFallback("TOP_DEATH_LOCATIONS", "Top Death Locations");
    public string RecentKillsAndDeaths => TranslateOrFallback("RECENT_KILLS_AND_DEATHS", "Recent Kills & Deaths");
    public string RefineItemQuality => T("REFINE_ITEM_QUALITY");
    public string SilverSpentOnRefiningItemQuality => T("SILVER_SPENT_ON_REFINING_ITEM_QUALITY");
    public string AwakenWeapon => T("AWAKEN_WEAPON");
    public string SilverSpentOnAwakenedWeapons => T("SILVER_SPENT_ON_AWAKENED_WEAPONS");
    public string SpentReSpec => T("SPENT_RESPEC");
    public string AverageRepairCostPerSession => T("AVERAGE_REPAIR_COST_PER_SESSION");
    public string AverageReSpecCostPerSession => TranslateOrFallback("AVERAGE_RESPEC_COST_PER_SESSION", "Average ReSpec cost / session");
    public string TotalRerolls => TranslateOrFallback("TOTAL_REROLLS", "Total rerolls");
    public string SuccessRate => TranslateOrFallback("SUCCESS_RATE", "Success rate");
    public string MostKilledMob => TranslateOrFallback("MOST_KILLED_MOB", "Most Killed Mob");
    public string LastKilledMob => TranslateOrFallback("LAST_KILLED_MOB", "Last Killed Mob");
    public string KilledMobs => T("KILLED_MOBS");
    public string SearchMobs => T("SEARCH_MOBS");
    public string AllFactions => T("ALL_FACTIONS");
    public string AllMobTypes => TranslateOrFallback("ALL_MOB_TYPES", "All mob types");
    public string AveragePerMap => TranslateOrFallback("AVERAGE_PER_MAP", "Avg / map");
    public string Maps => TranslateOrFallback("MAPS", "Maps");
    public string ImportantLoot => TranslateOrFallback("IMPORTANT_LOOT", "Important Loot");
    public string RecentLootItems => TranslateOrFallback("RECENT_LOOT_ITEMS", "Recently looted items");
    public string LootValueDistribution => TranslateOrFallback("LOOT_VALUE_DISTRIBUTION", "Loot distribution by item value");
    public string LootByTierAndEnchantment => TranslateOrFallback("LOOT_BY_TIER_AND_ENCHANTMENT", "Loot by tier and enchantment");
    public string TopLootAreas => TranslateOrFallback("TOP_LOOT_AREAS", "Top maps and loot areas by loot value");
    public string ValueClass => TranslateOrFallback("VALUE_CLASS", "Value class");
    public string Items => TranslateOrFallback("ITEMS", "Items");
    public string ShareOfTotalValue => TranslateOrFallback("SHARE_OF_TOTAL_VALUE", "Share of total value");
    public string MapArea => TranslateOrFallback("MAP_AREA", "Map/area");
    public string LootValue => TranslateOrFallback("LOOT_VALUE", "Loot value");
    public string LootPerMap => TranslateOrFallback("LOOT_PER_MAP", "Loot/map");
    public string Visits => TranslateOrFallback("VISITS", "Visits");
    public string Share => TranslateOrFallback("SHARE", "Share");
    public string Map => TranslateOrFallback("MAP", "Map");
    public string EstValue => TranslateOrFallback("EST_VALUE", "Est. value");
    public string Result => TranslateOrFallback("RESULT", "Result");
    public string TargetKiller => TranslateOrFallback("TARGET_KILLER", "Target / Killer");
    public string RecentCombatResults => TranslateOrFallback("RECENT_COMBAT_RESULTS", "Recent combat results");
    public string HighestRepairCost => TranslateOrFallback("HIGHEST_REPAIR_COST", "Highest repair cost");
    public string ItemsUpgraded => TranslateOrFallback("ITEMS_UPGRADED", "Upgraded items");
    public string TraitsUpgraded => TranslateOrFallback("TRAITS_UPGRADED", "Traits upgraded");
    public string TraitUpgradeProcs => TranslateOrFallback("TRAIT_UPGRADE_PROCS", "Upgrade procs");
    public string FirstAttacked => TranslateOrFallback("FIRST_ATTACKED", "First attacked");
    public string LastKill => TranslateOrFallback("LAST_KILL", "Last kill");
    public string MobType => TranslateOrFallback("MOB_TYPE", "Mob type");
    public string DeleteSession => TranslateOrFallback("DELETE_SESSION", "Delete session");
    public string ActivityHistoryChart => TranslateOrFallback("ACTIVITY_CHART", "History Chart");
    public string GoodQuality => TranslateOrFallback("GOOD", "Good");
    public string OutstandingQuality => TranslateOrFallback("OUTSTANDING", "Outstanding");
    public string ExcellentQuality => TranslateOrFallback("EXCELLENT", "Excellent");
    public string MasterpieceQuality => TranslateOrFallback("MASTERPIECE", "Masterpiece");
    public string Caerleon => TranslateOrFallback("CAERLEON", "Caerleon");
    public string Bridgewatch => TranslateOrFallback("BRIDGEWATCH", "Bridgewatch");
    public string Thetford => TranslateOrFallback("THETFORD", "Thetford");
    public string Lymhurst => TranslateOrFallback("LYMHURST", "Lymhurst");
    public string FortSterling => TranslateOrFallback("FORT_STERLING", "Fort Sterling");
    public string Martlock => TranslateOrFallback("MARTLOCK", "Martlock");

    // Gathering v10.0.6 tabs, analytics, and charts
    public string TotalResources => T("TOTAL_RESOURCES");
    public string UniqueResourceTypes => T("UNIQUE_RESOURCE_TYPES");
    public string TotalGatheringProcesses => T("TOTAL_GATHERING_PROCESSES");
    public string BestResource => T("BEST_RESOURCE");
    public string TopMap => T("TOP_MAP");
    public string TotalResourcesGathered => T("TOTAL_RESOURCES_GATHERED");
    public string AverageResourceValue => T("AVERAGE_RESOURCE_VALUE");
    public string BestSingleGathering => T("BEST_SINGLE_GATHERING");
    public string MostGatheredResource => T("MOST_GATHERED_RESOURCE");
    public string TimesGathered => T("TIMES_GATHERED");
    public string AverageValuePerGather => T("AVERAGE_VALUE_PER_GATHER");
    public string BestGatheringMap => T("BEST_GATHERING_MAP");
    public string ResourceValueByType => T("RESOURCE_VALUE_BY_TYPE");
    public string GatheringActivityOverTime => T("GATHERING_ACTIVITY_OVER_TIME");
    public string GatheringActivityByLocation => T("GATHERING_ACTIVITY_BY_LOCATION");
    public string ResourceTypesGathered => T("RESOURCE_TYPES_GATHERED");
    public string ResourceType => T("RESOURCE_TYPE");
    public string TopGatheredResources => T("TOP_GATHERED_RESOURCES");
    public string RecentGatherings => T("RECENT_GATHERINGS");
    public string ResourceLabel => T("RESOURCE");
    public string OtherMaps => T("OTHER_MAPS");

    // These commands are Linux capture-host additions and have no WPF keys.
    public string StartCapture => "START CAPTURE";
    public string StopCapture => "STOP CAPTURE";

    public static DashboardTranslations Load(string? requestedCultureName)
    {
        using var stream = AssetLoader.Open(new Uri(LocalizationUri));
        return Load(stream, requestedCultureName);
    }

    internal static DashboardTranslations Load(
        Stream stream,
        string? requestedCultureName)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var catalog = LocalizationCatalog.LoadForCulture(stream, requestedCultureName);
        var cultureName = catalog.SupportsCulture(requestedCultureName)
            ? requestedCultureName!
            : LocalizationCatalog.DefaultCultureName;
        var culture = CultureInfo.GetCultureInfo(cultureName);
        return new DashboardTranslations(catalog, culture);
    }

    public IReadOnlyCollection<string> CultureNames => _catalog.CultureNames;

    public string TranslateForCulture(string key, string cultureName)
    {
        return _catalog.Translate(key, cultureName);
    }

    public string Translate(string key)
    {
        return T(key);
    }

    public string Format(string key, params object[] arguments)
    {
        return _catalog.Format(key, CultureName, Culture, arguments);
    }

    public double GetTranslationCoverage(string cultureName)
    {
        return _catalog.GetTranslationCoverage(cultureName);
    }

    private string T(string key)
    {
        if (string.Equals(key, "STANDARD_DUNGEON", StringComparison.Ordinal))
        {
            return CultureName switch
            {
                "pt-BR" => "Masmorra em Grupo",
                "es-ES" => "Mazmorra grupal",
                "de-DE" => "Gruppen-Dungeon",
                "fr-FR" or "ru-RU" or "zh-CN" or "zh-TW" =>
                    _catalog.Translate(key, CultureName),
                _ => "Group Dungeon"
            };
        }

        return _catalog.Translate(key, CultureName);
    }

    private string TranslateOrFallback(string key, string fallback)
    {
        var value = _catalog.Translate(key, CultureName);
        return string.IsNullOrWhiteSpace(value) || string.Equals(value, key, StringComparison.Ordinal)
            ? fallback
            : value;
    }
}
