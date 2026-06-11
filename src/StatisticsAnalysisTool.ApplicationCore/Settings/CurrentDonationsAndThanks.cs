using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.Settings;

public enum CurrentDonationType
{
    Toad,
    Marmot,
    HillMarmot,
    Rabbit,
    SnowRabbit,
    Snake,
    Fox,
    Impala,
    MoaBird,
    Wolf,
    CritterCougar,
    GiantToad,
    Boar,
    GiantStag,
    MonitorLizard,
    CritterMistCougar,
    Bear,
    GiantSnake,
    Marabou,
    CritterMistCougar2,
    DireWolf,
    GiantStagMoose,
    Alligator,
    DesertWolf,
    CritterMistCougar3,
    DireBoar2,
    Rhino,
    Rhino2,
    DireBoar,
    CritterMistCougar4,
    DireBear2,
    DireBear,
    CritterMistCougar5,
    Mammoth,
    AncientMammoth
}

public sealed class CurrentDonation
{
    public DateTime Timestamp { get; set; }
    public long Amount { get; set; }
    public double RealMoneyAmount { get; set; }
    public string? Contributor { get; set; }
    public bool IsDonationRealMoney { get; set; }
    public string Server { get; set; } = "US";

    [JsonIgnore]
    public int Placement { get; set; }

    [JsonIgnore]
    public string ServerTranslationKey => Server switch
    {
        "EU" => "EUROPE_SERVER",
        "ASIA" => "ASIA_SERVER",
        _ => "AMERICA_SERVER"
    };

    [JsonIgnore]
    public CurrentDonationType DonationType => ClassifyDonationType(IsDonationRealMoney, Amount, RealMoneyAmount);

    public static CurrentDonationType ClassifyDonationType(
        bool isRealMoney,
        long silverAmount,
        double realMoneyAmount)
    {
        if (!isRealMoney)
        {
            return silverAmount switch
            {
                <= 50_000 => CurrentDonationType.Toad,
                <= 75_000 => CurrentDonationType.Marmot,
                <= 100_000 => CurrentDonationType.HillMarmot,
                <= 250_000 => CurrentDonationType.Rabbit,
                <= 500_000 => CurrentDonationType.SnowRabbit,
                <= 750_000 => CurrentDonationType.Snake,
                <= 1_000_000 => CurrentDonationType.Snake,
                <= 1_500_000 => CurrentDonationType.Fox,
                <= 2_000_000 => CurrentDonationType.Impala,
                <= 2_500_000 => CurrentDonationType.MoaBird,
                <= 3_000_000 => CurrentDonationType.Wolf,
                <= 3_500_000 => CurrentDonationType.CritterCougar,
                <= 4_000_000 => CurrentDonationType.GiantToad,
                <= 4_500_000 => CurrentDonationType.Boar,
                <= 5_000_000 => CurrentDonationType.GiantStag,
                <= 5_500_000 => CurrentDonationType.MonitorLizard,
                <= 6_000_000 => CurrentDonationType.CritterMistCougar,
                <= 7_500_000 => CurrentDonationType.Bear,
                <= 8_000_000 => CurrentDonationType.GiantSnake,
                <= 9_000_000 => CurrentDonationType.Marabou,
                <= 10_000_000 => CurrentDonationType.CritterMistCougar2,
                <= 12_500_000 => CurrentDonationType.DireWolf,
                <= 15_000_000 => CurrentDonationType.GiantStagMoose,
                <= 17_500_000 => CurrentDonationType.Alligator,
                <= 20_000_000 => CurrentDonationType.DesertWolf,
                <= 22_500_000 => CurrentDonationType.CritterMistCougar3,
                <= 25_000_000 => CurrentDonationType.DireBoar2,
                <= 37_500_000 => CurrentDonationType.Rhino,
                <= 50_000_000 => CurrentDonationType.Rhino2,
                <= 75_000_000 => CurrentDonationType.DireBoar,
                <= 100_000_000 => CurrentDonationType.CritterMistCougar4,
                <= 250_000_000 => CurrentDonationType.DireBear2,
                <= 500_000_000 => CurrentDonationType.DireBear,
                <= 750_000_000 => CurrentDonationType.CritterMistCougar5,
                <= 1_000_000_000 => CurrentDonationType.Mammoth,
                <= 10_000_000_000 => CurrentDonationType.AncientMammoth,
                _ => CurrentDonationType.Toad
            };
        }

        return realMoneyAmount switch
        {
            <= 1 => CurrentDonationType.Toad,
            <= 2 => CurrentDonationType.Marmot,
            <= 3 => CurrentDonationType.HillMarmot,
            <= 4 => CurrentDonationType.Rabbit,
            <= 5 => CurrentDonationType.SnowRabbit,
            <= 10 => CurrentDonationType.Snake,
            <= 20 => CurrentDonationType.Snake,
            <= 30 => CurrentDonationType.Fox,
            <= 40 => CurrentDonationType.Impala,
            <= 50 => CurrentDonationType.MoaBird,
            <= 60 => CurrentDonationType.Wolf,
            <= 70 => CurrentDonationType.CritterCougar,
            <= 80 => CurrentDonationType.GiantToad,
            <= 90 => CurrentDonationType.Boar,
            <= 100 => CurrentDonationType.GiantStag,
            <= 125 => CurrentDonationType.MonitorLizard,
            <= 250 => CurrentDonationType.CritterMistCougar,
            <= 375 => CurrentDonationType.Bear,
            <= 500 => CurrentDonationType.GiantSnake,
            <= 750 => CurrentDonationType.Marabou,
            <= 825 => CurrentDonationType.CritterMistCougar2,
            <= 1_000 => CurrentDonationType.DireWolf,
            <= 1_250 => CurrentDonationType.GiantStagMoose,
            <= 1_375 => CurrentDonationType.Alligator,
            <= 1_500 => CurrentDonationType.DesertWolf,
            <= 1_750 => CurrentDonationType.CritterMistCougar3,
            <= 2_000 => CurrentDonationType.DireBoar2,
            <= 3_000 => CurrentDonationType.Rhino,
            <= 4_000 => CurrentDonationType.Rhino2,
            <= 5_000 => CurrentDonationType.DireBoar,
            <= 6_000 => CurrentDonationType.CritterMistCougar4,
            <= 7_000 => CurrentDonationType.DireBear2,
            <= 8_000 => CurrentDonationType.DireBear,
            <= 9_000 => CurrentDonationType.CritterMistCougar5,
            <= 10_000 => CurrentDonationType.Mammoth,
            <= 31_300 => CurrentDonationType.AncientMammoth,
            _ => CurrentDonationType.Toad
        };
    }
}

public sealed record CurrentDonationsSnapshot(
    IReadOnlyList<CurrentDonation> TopDonationsAllTime,
    IReadOnlyList<CurrentDonation> TopDonationsThisMonth,
    IReadOnlyList<CurrentDonation> TopRealMoneyDonations,
    long MonthlySilverDonationAmount,
    double MonthlyRealMoneyDonationAmount,
    long MonthlySilverDonationGoal,
    double MonthlyRealMoneyDonationGoal);

public static class CurrentDonationsProjector
{
    public const long MonthlySilverDonationGoal = 27_000_000;
    public const double MonthlyRealMoneyDonationGoal = 100d;

    public const string DonationsFeedUrl = "https://raw.githubusercontent.com/Triky313/AlbionOnline-StatisticsAnalysis/main/donations.json";
    public const string PatreonUrl = "https://www.patreon.com/triky313";
    public const string KofiDonationUrl = "https://Ko-fi.com/triky313";
    public const string DonateUrl = "https://www.paypal.com/donate/?hosted_button_id=N6T3CWXYNGHKC";
    public const string GitHubSponsorsUrl = "https://github.com/sponsors/Triky313";

    public static CurrentDonationsSnapshot Project(
        IEnumerable<CurrentDonation>? donations,
        DateTime currentUtc)
    {
        var list = (donations ?? []).Where(x => x is not null).ToList();

        var topAllTime = list
            .Where(x => !x.IsDonationRealMoney)
            .GroupBy(x => new { x.Contributor, x.Server })
            .Select(g => new CurrentDonation
            {
                Contributor = g.Key.Contributor,
                Server = g.Key.Server,
                IsDonationRealMoney = g.First().IsDonationRealMoney,
                Timestamp = g.First().Timestamp,
                Amount = g.Sum(x => x.Amount)
            })
            .OrderByDescending(x => x.Amount)
            .ToList();
        AssignPlacements(topAllTime);

        var topThisMonth = list
            .Where(x => !x.IsDonationRealMoney
                        && x.Timestamp.Year == currentUtc.Year
                        && x.Timestamp.Month == currentUtc.Month)
            .GroupBy(x => new { x.Contributor, x.Server })
            .Select(g => new CurrentDonation
            {
                Contributor = g.Key.Contributor,
                Server = g.Key.Server,
                IsDonationRealMoney = g.First().IsDonationRealMoney,
                Timestamp = g.First().Timestamp,
                Amount = g.Sum(x => x.Amount)
            })
            .OrderByDescending(x => x.Amount)
            .ToList();
        AssignPlacements(topThisMonth);

        var topRealMoney = list
            .Where(x => x.IsDonationRealMoney)
            .GroupBy(x => new { x.Contributor, x.Server })
            .Select(g => new CurrentDonation
            {
                Contributor = g.Key.Contributor,
                Server = g.Key.Server,
                IsDonationRealMoney = g.First().IsDonationRealMoney,
                Timestamp = g.First().Timestamp,
                RealMoneyAmount = g.Sum(x => x.RealMoneyAmount)
            })
            .OrderBy(x => IsAnonymousContributor(x.Contributor))
            .ThenByDescending(x => x.RealMoneyAmount)
            .ToList();
        AssignPlacements(topRealMoney);

        var monthlySilver = list
            .Where(x => !x.IsDonationRealMoney
                        && x.Timestamp.Year == currentUtc.Year
                        && x.Timestamp.Month == currentUtc.Month)
            .Sum(x => x.Amount);

        var monthlyRealMoney = list
            .Where(x => x.IsDonationRealMoney
                        && x.Timestamp.Year == currentUtc.Year
                        && x.Timestamp.Month == currentUtc.Month)
            .Sum(x => x.RealMoneyAmount);

        return new CurrentDonationsSnapshot(
            topAllTime,
            topThisMonth,
            topRealMoney,
            monthlySilver,
            monthlyRealMoney,
            MonthlySilverDonationGoal,
            MonthlyRealMoneyDonationGoal);
    }

    private static bool IsAnonymousContributor(string? contributor) =>
        contributor?.StartsWith("Anonymously", StringComparison.OrdinalIgnoreCase) == true;

    private static void AssignPlacements(IReadOnlyList<CurrentDonation> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            items[i].Placement = i + 1;
        }
    }
}

public sealed record CurrentThanksContributor(string Name, string Message);

public static class CurrentThanksCatalog
{
    public static IReadOnlyList<string> IntroLines { get; } =
    [
        "I want to say thank you for all the support and motivational words over the years!",
        "Thanks to everyone who helped solve issues.",
        "Thanks to everyone who helped translate the tool into other languages.",
        "Thanks to everyone who helped expand and improve the tool.",
        "Thanks also to everyone who explained my crazy tool to all the newbies."
    ];

    public static IReadOnlyList<CurrentThanksContributor> Contributors { get; } =
    [
        new("Rhaegaryn", "Thank you Rhae for the many good ideas, suggested solutions and nice conversations we had."),
        new("BloodySupport", "Thanks for the help on Discord and translations into Russian! I hope you can play OW2 soon!"),
        new("Nuberu", "Thanks to you too for your help in the Discord and your translations into Spanish."),
        new("ZwergGimli", "Thank you Gimli for the night of calculations! Without you, I would never have gotten a handle on the Albion taxes!"),
        new("arabinos", "Thank you for your translations into Polish."),
        new("Ewerson (Maligors)", "Thank you for your Brazilian translations."),
        new("Me1onSeed", "Thank you for your Chinese translations."),
        new("SeoheeKhang", "Thank you for your Korean translations."),
        new("Draxhut", "Thank you for your well-organized French translations.")
    ];

    public const string ClosingMessage = "Last but not least, thanks to all the players who use my tool!";
    public const string Footnote = "Ps.: If I forgot someone, please write me a PM!";
}
