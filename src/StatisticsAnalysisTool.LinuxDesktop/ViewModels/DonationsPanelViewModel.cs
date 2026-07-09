using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using StatisticsAnalysisTool.ApplicationCore.Settings;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class DonationEntryViewModel
{
    private static readonly IBrush TextPrimaryBrush = new ImmutableSolidColorBrush(Color.Parse("#FFF3F6F8"));
    private static readonly IBrush TextMutedBrush = new ImmutableSolidColorBrush(Color.Parse("#FF71808D"));
    private static readonly IBrush AccentYellowBrush = new ImmutableSolidColorBrush(Color.Parse("#FFF2B83B"));
    private static readonly IBrush AccentBlue1Brush = new ImmutableSolidColorBrush(Color.Parse("#FFA9D8F5"));
    private static readonly IBrush AccentBlue2Brush = new ImmutableSolidColorBrush(Color.Parse("#FF78C2EE"));
    private static readonly IBrush AccentBlue3Brush = new ImmutableSolidColorBrush(Color.Parse("#FF3AA6E8"));

    private static readonly ConcurrentDictionary<CurrentDonationType, Bitmap?> IconCache = new();

    public DonationEntryViewModel(
        CurrentDonation donation,
        DashboardTranslations translations)
    {
        ArgumentNullException.ThrowIfNull(donation);
        ArgumentNullException.ThrowIfNull(translations);

        Placement = donation.Placement;
        PlacementText = $"{donation.Placement}.";
        Contributor = donation.Contributor ?? string.Empty;
        IsDonationRealMoney = donation.IsDonationRealMoney;
        IsSilverDonation = !donation.IsDonationRealMoney;
        Amount = donation.Amount;
        RealMoneyAmount = donation.RealMoneyAmount;
        AmountText = string.Format(translations.Culture, " {0:N0}", donation.Amount);
        RealMoneyAmountText = string.Format(translations.Culture, " {0:N2}", donation.RealMoneyAmount);
        DonationServer = translations.Translate(donation.ServerTranslationKey);
        SilverToolTip = translations.Silver;
        DonationType = donation.DonationType;
        Icon = LoadDonationIcon(donation.DonationType);

        (PlacementForeground, PlacementFontWeight, AmountForeground, ServerForeground, ContributorForeground, ContributorFontWeight) =
            donation.Placement switch
            {
                1 => (AccentBlue3Brush, FontWeight.SemiBold, AccentBlue3Brush, AccentBlue3Brush, AccentBlue3Brush, FontWeight.SemiBold),
                2 => (AccentBlue2Brush, FontWeight.SemiBold, AccentBlue2Brush, AccentBlue2Brush, AccentBlue2Brush, FontWeight.SemiBold),
                3 => (AccentBlue1Brush, FontWeight.SemiBold, AccentBlue1Brush, AccentBlue1Brush, AccentBlue1Brush, FontWeight.SemiBold),
                _ => (AccentYellowBrush, FontWeight.Light, TextPrimaryBrush, TextMutedBrush, TextPrimaryBrush, FontWeight.Normal)
            };
    }

    public int Placement { get; }
    public string PlacementText { get; }
    public string Contributor { get; }
    public bool IsDonationRealMoney { get; }
    public bool IsSilverDonation { get; }
    public long Amount { get; }
    public double RealMoneyAmount { get; }
    public string AmountText { get; }
    public string RealMoneyAmountText { get; }
    public string DonationServer { get; }
    public string SilverToolTip { get; }
    public CurrentDonationType DonationType { get; }
    public Bitmap? Icon { get; }
    public IBrush PlacementForeground { get; }
    public FontWeight PlacementFontWeight { get; }
    public IBrush AmountForeground { get; }
    public IBrush ServerForeground { get; }
    public IBrush ContributorForeground { get; }
    public FontWeight ContributorFontWeight { get; }

    internal static string GetIconFileName(CurrentDonationType donationType) =>
        donationType switch
        {
            CurrentDonationType.Toad => "TOAD1.png",
            CurrentDonationType.Marmot => "MARMOT1.png",
            CurrentDonationType.HillMarmot => "HILLMARMOT1.png",
            CurrentDonationType.Rabbit => "RABBIT.png",
            CurrentDonationType.SnowRabbit => "SNOWRABBIT1.png",
            CurrentDonationType.Snake => "SNAKE1.png",
            CurrentDonationType.Fox => "FOX.png",
            CurrentDonationType.Impala => "IMPALA1.png",
            CurrentDonationType.MoaBird => "MOABIRD1.png",
            CurrentDonationType.Wolf => "WOLF.png",
            CurrentDonationType.CritterCougar => "CRITTERCOUGAR1.png",
            CurrentDonationType.GiantToad => "GIANTTOAD1.png",
            CurrentDonationType.Boar => "BOAR.png",
            CurrentDonationType.GiantStag => "GIANTSTAG1.png",
            CurrentDonationType.MonitorLizard => "MONITORLIZARD1.png",
            CurrentDonationType.CritterMistCougar => "CRITTERMISTCOUGAR1.png",
            CurrentDonationType.Bear => "BEAR.png",
            CurrentDonationType.GiantSnake => "GIANTSNAKE1.png",
            CurrentDonationType.Marabou => "MARABOU1.png",
            CurrentDonationType.CritterMistCougar2 => "CRITTERMISTCOUGAR2.png",
            CurrentDonationType.DireWolf => "DIREWOLF.png",
            CurrentDonationType.GiantStagMoose => "GIANTSTAGMOOSE1.png",
            CurrentDonationType.Alligator => "ALLIGATOR1.png",
            CurrentDonationType.DesertWolf => "DESERTWOLF1.png",
            CurrentDonationType.CritterMistCougar3 => "CRITTERMISTCOUGAR3.png",
            CurrentDonationType.DireBoar2 => "DIREBOAR2.png",
            CurrentDonationType.Rhino => "RHINO1.png",
            CurrentDonationType.Rhino2 => "RHINO2.png",
            CurrentDonationType.DireBoar => "DIREBOAR.png",
            CurrentDonationType.CritterMistCougar4 => "CRITTERMISTCOUGAR4.png",
            CurrentDonationType.DireBear2 => "DIREBEAR2.png",
            CurrentDonationType.DireBear => "DIREBEAR.png",
            CurrentDonationType.CritterMistCougar5 => "CRITTERMISTCOUGAR5.png",
            CurrentDonationType.Mammoth => "MAMMOTH1.png",
            CurrentDonationType.AncientMammoth => "ANCIENTMAMMOTH1.png",
            _ => "TOAD1.png"
        };

    private static Bitmap? LoadDonationIcon(CurrentDonationType donationType)
    {
        return IconCache.GetOrAdd(donationType, static type =>
        {
            var fileName = GetIconFileName(type);
            var uri = new Uri($"avares://StatisticsAnalysisTool.LinuxDesktop/Resources/DonationIcon/{fileName}");
            if (!AssetLoader.Exists(uri))
            {
                return null;
            }

            using var stream = AssetLoader.Open(uri);
            return new Bitmap(stream);
        });
    }
}

internal sealed class DonationsPanelViewModel : INotifyPropertyChanged
{
    private static readonly JsonSerializerOptions FeedJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly DashboardTranslations _translations;
    private long _monthlySilverDonationAmount;
    private double _monthlyRealMoneyDonationAmount;

    public DonationsPanelViewModel(DashboardTranslations translations)
    {
        ArgumentNullException.ThrowIfNull(translations);
        _translations = translations;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string WhyDonate => _translations.WhyDonate;
    public string WhyDonateDescription => _translations.WhyDonateDescription;
    public string HowCanIDonate => _translations.HowCanIDonate;
    public string DonationDescription => _translations.DonationDescription;
    public string TopDonationsThisMonthTitle => _translations.TopDonationsThisMonth;
    public string TopRealMoneyDonationsTitle => _translations.TopRealMoneyDonations;
    public string TopDonationsAllTimeTitle => _translations.TopDonationsAllTime;
    public string NoDonationsYet => _translations.NoDonationsYet;
    public string ItemsAreConvertedToSilver => _translations.ItemsAreConvertedToSilver;

    public string PatreonUrl => CurrentDonationsProjector.PatreonUrl;
    public string DonateUrl => CurrentDonationsProjector.DonateUrl;
    public string KofiDonationUrl => CurrentDonationsProjector.KofiDonationUrl;
    public string GitHubSponsorsUrl => CurrentDonationsProjector.GitHubSponsorsUrl;

    public ObservableCollection<DonationEntryViewModel> TopDonationsThisMonth { get; } = [];
    public ObservableCollection<DonationEntryViewModel> TopRealMoneyDonations { get; } = [];
    public ObservableCollection<DonationEntryViewModel> TopDonationsAllTime { get; } = [];

    public bool HasDonationsThisMonth => TopDonationsThisMonth.Count > 0;
    public bool ShowNoDonationsThisMonth => TopDonationsThisMonth.Count == 0;
    public bool HasTopRealMoneyDonations => TopRealMoneyDonations.Count > 0;
    public bool ShowNoTopRealMoneyDonations => TopRealMoneyDonations.Count == 0;
    public bool HasDonationsAllTime => TopDonationsAllTime.Count > 0;
    public bool ShowNoDonationsAllTime => TopDonationsAllTime.Count == 0;

    public long MonthlySilverDonationGoal => CurrentDonationsProjector.MonthlySilverDonationGoal;
    public double MonthlyRealMoneyDonationGoal => CurrentDonationsProjector.MonthlyRealMoneyDonationGoal;

    public long MonthlySilverDonationAmount
    {
        get => _monthlySilverDonationAmount;
        private set
        {
            if (SetField(ref _monthlySilverDonationAmount, value))
            {
                OnPropertyChanged(nameof(MonthlySilverDonationProgressText));
            }
        }
    }

    public double MonthlyRealMoneyDonationAmount
    {
        get => _monthlyRealMoneyDonationAmount;
        private set
        {
            if (SetField(ref _monthlyRealMoneyDonationAmount, value))
            {
                OnPropertyChanged(nameof(MonthlyRealMoneyDonationProgressText));
            }
        }
    }

    public string MonthlySilverDonationProgressText =>
        string.Format(
            _translations.Culture,
            "{0:N0} / {1:N0}",
            MonthlySilverDonationAmount,
            MonthlySilverDonationGoal);

    public string MonthlyRealMoneyDonationProgressText =>
        string.Format(
            _translations.Culture,
            "{0:N2}\u20AC / {1:N0}\u20AC",
            MonthlyRealMoneyDonationAmount,
            MonthlyRealMoneyDonationGoal);

    public void ApplyDonations(
        IEnumerable<CurrentDonation>? donations,
        DateTime currentUtc)
    {
        var snapshot = CurrentDonationsProjector.Project(donations, currentUtc);

        ReplaceCollection(TopDonationsThisMonth, snapshot.TopDonationsThisMonth);
        ReplaceCollection(TopRealMoneyDonations, snapshot.TopRealMoneyDonations);
        ReplaceCollection(TopDonationsAllTime, snapshot.TopDonationsAllTime);

        MonthlySilverDonationAmount = snapshot.MonthlySilverDonationAmount;
        MonthlyRealMoneyDonationAmount = snapshot.MonthlyRealMoneyDonationAmount;

        OnPropertyChanged(nameof(HasDonationsThisMonth));
        OnPropertyChanged(nameof(ShowNoDonationsThisMonth));
        OnPropertyChanged(nameof(HasTopRealMoneyDonations));
        OnPropertyChanged(nameof(ShowNoTopRealMoneyDonations));
        OnPropertyChanged(nameof(HasDonationsAllTime));
        OnPropertyChanged(nameof(ShowNoDonationsAllTime));
    }

    public async Task<bool> LoadFromFeedAsync(
        HttpClient httpClient,
        DateTime? currentUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        try
        {
            using var response = await httpClient.GetAsync(
                CurrentDonationsProjector.DonationsFeedUrl,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var donations = await JsonSerializer.DeserializeAsync<List<CurrentDonation>>(
                stream,
                FeedJsonOptions,
                cancellationToken);
            ApplyDonations(donations, currentUtc ?? DateTime.UtcNow);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    private void ReplaceCollection(
        ObservableCollection<DonationEntryViewModel> target,
        IReadOnlyList<CurrentDonation> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(new DonationEntryViewModel(item, _translations));
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
