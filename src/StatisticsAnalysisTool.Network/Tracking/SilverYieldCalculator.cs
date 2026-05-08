namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record SilverTaxAmounts(
    long ClusterTaxInternal,
    long GuildTaxInternal,
    long AlliancePenaltyInternal);

public sealed record SilverYieldCalculation(
    long YieldAfterTaxInternal,
    long ClusterYieldPreTaxInternal,
    long ClusterYieldAfterTaxInternal,
    long PremiumAfterTaxInternal);

/// <summary>The current Windows fixed-point Silver and tax contract.</summary>
public static class SilverYieldCalculator
{
    public const long InternalFactor = 10_000;
    public const int ContractVersion = 10;

    public static SilverYieldCalculation Calculate(
        long yieldPreTaxInternal,
        SilverTaxAmounts taxes,
        bool isPremium,
        long multiplierInternal = InternalFactor)
    {
        var totalTaxInternal = taxes.ClusterTaxInternal
            + taxes.GuildTaxInternal + taxes.AlliancePenaltyInternal;
        var netInternal = Math.Max(0, yieldPreTaxInternal - totalTaxInternal);
        if (yieldPreTaxInternal <= 0)
        {
            return new SilverYieldCalculation(netInternal, 0, 0, 0);
        }

        var gross = ToValue(yieldPreTaxInternal);
        var beforePremium = gross / (isPremium ? 1.5 : 1);
        var baseYield = beforePremium / Math.Max(1, ToValue(multiplierInternal));
        var clusterPreTax = Math.Max(0, beforePremium - baseYield);
        var premiumPreTax = Math.Max(0, gross - beforePremium);
        var netFactor = ToValue(netInternal) / gross;
        return new SilverYieldCalculation(
            netInternal,
            FromFloatingPointValue(clusterPreTax),
            FromFloatingPointValue(clusterPreTax * netFactor),
            FromFloatingPointValue(premiumPreTax * netFactor));
    }

    public static bool IsAccepted(bool isLocal, bool isParty, bool objectIsTarget)
        => isLocal || (isParty && !objectIsTarget);

    public static double CalculateTaxPercentage(long grossInternal, long taxInternal)
        => grossInternal > 0 ? 100 / ToValue(grossInternal) * ToValue(taxInternal) : 0;

    public static long CalculateTax(long grossInternal, double percentage)
        => FromFloatingPointValue(ToValue(grossInternal) / 100 * percentage);

    private static double ToValue(long value) => (double)value / InternalFactor;

    private static long FromFloatingPointValue(double value)
    {
        value = Math.Min(Math.Max(value, double.MinValue), double.MaxValue);
        return (long)Math.Round(value * InternalFactor);
    }
}

/// <summary>Rates live for the capture/controller lifetime, across map and UI resets.</summary>
public sealed class SilverTaxContext
{
    private double _clusterPercent;
    private double _guildPercent;
    private double _alliancePercent;

    public SilverTaxAmounts Resolve(
        long grossInternal,
        SilverTaxAmounts packetTaxes,
        bool isLocal,
        bool isParty,
        bool objectIsTarget)
    {
        if (!SilverYieldCalculator.IsAccepted(isLocal, isParty, objectIsTarget))
        {
            return null;
        }

        if (isLocal && !objectIsTarget)
        {
            _clusterPercent = SilverYieldCalculator.CalculateTaxPercentage(
                grossInternal, packetTaxes.ClusterTaxInternal);
            _guildPercent = SilverYieldCalculator.CalculateTaxPercentage(
                grossInternal, packetTaxes.GuildTaxInternal);
            _alliancePercent = SilverYieldCalculator.CalculateTaxPercentage(
                grossInternal, packetTaxes.AlliancePenaltyInternal);
        }

        return isLocal ? packetTaxes : new SilverTaxAmounts(
            SilverYieldCalculator.CalculateTax(grossInternal, _clusterPercent),
            SilverYieldCalculator.CalculateTax(grossInternal, _guildPercent),
            SilverYieldCalculator.CalculateTax(grossInternal, _alliancePercent));
    }
}
