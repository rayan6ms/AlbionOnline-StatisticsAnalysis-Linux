using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.Localization;

public sealed class LocalizationCatalog
{
    public const string DefaultCultureName = "en-US";

    private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>
        _translations;

    private LocalizationCatalog(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> translations)
    {
        _translations = translations;
    }

    public IReadOnlyCollection<string> CultureNames => _translations.Keys.ToArray();

    public static LocalizationCatalog Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var document = JsonSerializer.Deserialize<LocalizationDocument>(stream)
                       ?? throw new InvalidDataException(
                           "The localization document is empty.");
        var translations =
            new Dictionary<string, Dictionary<string, string>>(
                StringComparer.OrdinalIgnoreCase);

        foreach (var translation in document.Translations ?? [])
        {
            if (string.IsNullOrWhiteSpace(translation.Id))
            {
                continue;
            }

            foreach (var value in translation.Values ?? [])
            {
                if (string.IsNullOrWhiteSpace(value.Language)
                    || string.IsNullOrEmpty(value.Text))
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
                StringComparer.OrdinalIgnoreCase));
    }

    public bool SupportsCulture(string? cultureName)
    {
        return !string.IsNullOrWhiteSpace(cultureName)
               && _translations.ContainsKey(cultureName);
    }

    public double GetTranslationCoverage(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName)
            || !_translations.TryGetValue(cultureName, out var culture)
            || _translations.Count == 0)
        {
            return 0;
        }

        var maximumCount = _translations.Values.Max(x => x.Count);
        return maximumCount == 0
            ? 0
            : (double) culture.Count / maximumCount * 100;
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
