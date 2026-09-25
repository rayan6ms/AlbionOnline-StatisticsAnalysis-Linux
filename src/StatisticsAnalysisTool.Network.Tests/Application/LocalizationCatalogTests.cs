using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Localization;
using System.Globalization;
using System.Text;

namespace StatisticsAnalysisTool.Network.Tests.Application;

public sealed class LocalizationCatalogTests
{
    [Test]
    public void TranslationCoverage_IsRelativeToMostCompleteCulture()
    {
        using var stream = new MemoryStream(
            System.Text.Encoding.UTF8.GetBytes(
                """
                {
                  "translations": [
                    { "tuid": "A", "tuv": [
                      { "lang": "en-US", "seg": "A" },
                      { "lang": "pt-BR", "seg": "A" }
                    ] },
                    { "tuid": "B", "tuv": [
                      { "lang": "en-US", "seg": "B" }
                    ] }
                  ]
                }
                """));
        var catalog = LocalizationCatalog.Load(stream);

        catalog.GetTranslationCoverage("en-US").Should().Be(100);
        catalog.GetTranslationCoverage("pt-BR").Should().Be(50);
        catalog.GetTranslationCoverage("unknown").Should().Be(0);
    }

    [Test]
    public void Load_UsesRequestedCultureAndEnglishFallback()
    {
        using var stream = Json(
            """
            {
              "translations": [
                {
                  "tuid": "DASHBOARD",
                  "tuv": [
                    { "lang": "en-US", "seg": "Dashboard" },
                    { "lang": "pt-BR", "seg": "Painel" }
                  ]
                },
                {
                  "tuid": "HISTORY",
                  "tuv": [
                    { "lang": "en-US", "seg": "History" }
                  ]
                }
              ]
            }
            """);

        var catalog = LocalizationCatalog.Load(stream);

        catalog.SupportsCulture("PT-br").Should().BeTrue();
        catalog.Translate("DASHBOARD", "pt-BR").Should().Be("Painel");
        catalog.Translate("HISTORY", "pt-BR").Should().Be("History");
        catalog.Translate("MISSING", "pt-BR").Should().Be("MISSING");
    }

    [Test]
    public void Load_IgnoresEmptyValuesAndMatchesKeysCaseInsensitively()
    {
        using var stream = Json(
            """
            {
              "translations": [
                {
                  "tuid": "FAME",
                  "tuv": [
                    { "lang": "en-US", "seg": "Fame" },
                    { "lang": "de-DE", "seg": "" }
                  ]
                }
              ]
            }
            """);

        var catalog = LocalizationCatalog.Load(stream);

        catalog.Translate("fame", "de-DE").Should().Be("Fame");
        catalog.SupportsCulture("de-DE").Should().BeFalse();
    }

    [Test]
    public void Format_PreservesCultureAndFallsBackOnInvalidTranslationTemplate()
    {
        using var stream = Json(
            """
            {
              "translations": [
                {
                  "tuid": "READY",
                  "tuv": [
                    { "lang": "en-US", "seg": "{0:N0} days · {1:g}" },
                    { "lang": "tr-TR", "seg": "{0:N0} gününüzden {7} gün · {1:g}" },
                    { "lang": "de-DE", "seg": "{1:g} · {0:N0} Tage" }
                  ]
                },
                {
                  "tuid": "BROKEN",
                  "tuv": [
                    { "lang": "en-US", "seg": "{0:Q}" },
                    { "lang": "tr-TR", "seg": "{7}" }
                  ]
                },
                {
                  "tuid": "ESCAPED",
                  "tuv": [
                    { "lang": "en-US", "seg": "{{{0}}}" }
                  ]
                }
              ]
            }
            """);

        var catalog = LocalizationCatalog.Load(stream);
        var tr = CultureInfo.GetCultureInfo("tr-TR");
        var de = CultureInfo.GetCultureInfo("de-DE");
        var timestamp = new DateTime(2026, 10, 22, 14, 1, 10);

        catalog.Format("READY", "de-DE", de, 1234, timestamp)
            .Should().Be($"{timestamp.ToString("g", de)} · {1234.ToString("N0", de)} Tage");
        catalog.Format("READY", "tr-TR", tr, 3, timestamp)
            .Should().Be($"3 days · {timestamp.ToString("g", tr)}");
        catalog.Format("BROKEN", "tr-TR", CultureInfo.InvariantCulture, 3)
            .Should().Be("BROKEN");
        catalog.Format("ESCAPED", "en-US", CultureInfo.InvariantCulture, 3)
            .Should().Be("{3}");
    }

    private static MemoryStream Json(string value)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(value));
    }
}
