using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.Localization;

public sealed class LocalizationCatalog
{
    public const string DefaultCultureName = "en-US";

    private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>
        _translations;
    private readonly IReadOnlyDictionary<string, int> _cultureCounts;
    private readonly int _maximumCultureCount;

    private LocalizationCatalog(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> translations,
        IReadOnlyDictionary<string, int> cultureCounts)
    {
        _translations = translations;
        _cultureCounts = cultureCounts;
        _maximumCultureCount = cultureCounts.Count == 0 ? 0 : cultureCounts.Values.Max();
    }

    public IReadOnlyCollection<string> CultureNames => _cultureCounts.Keys.ToArray();

    public static LocalizationCatalog Load(Stream stream)
    {
        return LoadCore(stream, retainedCultureName: null);
    }

    public static LocalizationCatalog LoadForCulture(Stream stream, string? requestedCultureName)
    {
        return LoadCore(stream, string.IsNullOrWhiteSpace(requestedCultureName) ? DefaultCultureName : requestedCultureName);
    }

    private static LocalizationCatalog LoadCore(Stream stream, string? retainedCultureName)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var document = JsonSerializer.Deserialize<LocalizationDocument>(stream)
                       ?? throw new InvalidDataException(
                           "The localization document is empty.");
        var translations =
            new Dictionary<string, Dictionary<string, string>>(
                StringComparer.OrdinalIgnoreCase);
        var cultureCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var translation in document.Translations ?? [])
        {
            if (string.IsNullOrWhiteSpace(translation.Id))
            {
                continue;
            }

            var isLanguageNameKey = string.Equals(translation.Id, "LANGUAGE", StringComparison.OrdinalIgnoreCase);
            foreach (var value in translation.Values ?? [])
            {
                if (string.IsNullOrWhiteSpace(value.Language)
                    || string.IsNullOrEmpty(value.Text))
                {
                    continue;
                }

                cultureCounts[value.Language] = cultureCounts.GetValueOrDefault(value.Language) + 1;

                if (retainedCultureName is not null
                    && !isLanguageNameKey
                    && !string.Equals(value.Language, retainedCultureName, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(value.Language, DefaultCultureName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!translations.TryGetValue(value.Language, out var culture))
                {
                    culture = new Dictionary<string, string>(
                        StringComparer.OrdinalIgnoreCase);
                    translations[value.Language] = culture;
                }

                culture[translation.Id] = value.Text;
            }
        }

        return new LocalizationCatalog(
            translations.ToDictionary(
                x => x.Key,
                x => (IReadOnlyDictionary<string, string>) x.Value,
                StringComparer.OrdinalIgnoreCase),
            cultureCounts);
    }

    public bool SupportsCulture(string? cultureName)
    {
        return !string.IsNullOrWhiteSpace(cultureName)
               && _cultureCounts.ContainsKey(cultureName);
    }

    public double GetTranslationCoverage(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName)
            || !_cultureCounts.TryGetValue(cultureName, out var count)
            || _maximumCultureCount == 0)
        {
            return 0;
        }

        return (double) count / _maximumCultureCount * 100;
    }

    public string Translate(
        string key,
        string? cultureName,
        string defaultCultureName = DefaultCultureName)
    {
        if (string.IsNullOrEmpty(key))
        {
            return key;
        }

        if (TryGet(cultureName, key, out var translation)
            || TryGet(defaultCultureName, key, out translation))
        {
            return translation;
        }

        return key;
    }

    public string Format(
        string key,
        string? cultureName,
        CultureInfo formatCulture,
        params object[] arguments)
    {
        ArgumentNullException.ThrowIfNull(formatCulture);

        if (string.IsNullOrEmpty(key))
        {
            return key;
        }

        var translation = Translate(key, cultureName);
        var fallback = TryGet(DefaultCultureName, key, out var english) ? english : key;
        return FormatTemplate(key, translation, fallback, formatCulture, arguments);
    }

    public static string FormatTemplate(
        string key,
        string? translation,
        string? fallback,
        CultureInfo culture,
        params object[] arguments)
    {
        ArgumentNullException.ThrowIfNull(culture);

        string?[] templates = [translation, fallback];
        foreach (var template in templates)
        {
            if (string.IsNullOrEmpty(template))
            {
                continue;
            }

            try
            {
                return string.Format(culture, template, arguments);
            }
            catch (FormatException)
            {
            }
        }

        return key;
    }

    private bool TryGet(
        string? cultureName,
        string key,
        out string translation)
    {
        translation = string.Empty;
        if (!string.IsNullOrWhiteSpace(cultureName)
            && _translations.TryGetValue(cultureName, out var culture)
            && culture.TryGetValue(key, out var value)
            && !string.IsNullOrEmpty(value))
        {
            translation = value;
            return true;
        }

        return false;
    }

    private sealed class LocalizationDocument
    {
        [JsonPropertyName("translations")]
        public List<LocalizationEntry>? Translations { get; init; }
    }

    private sealed class LocalizationEntry
    {
        [JsonPropertyName("tuid")]
        public string? Id { get; init; }

        [JsonPropertyName("tuv")]
        public List<LocalizationValue>? Values { get; init; }
    }

    private sealed class LocalizationValue
    {
        [JsonPropertyName("lang")]
        public string? Language { get; init; }

        [JsonPropertyName("seg")]
        public string? Text { get; init; }
    }
}
