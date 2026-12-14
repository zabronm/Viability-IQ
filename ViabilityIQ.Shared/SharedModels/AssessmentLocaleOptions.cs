using System.Globalization;

namespace ViabilityIQ.Shared.SharedModels;

public sealed record AssessmentLocaleOption(
    string CultureName,
    string CountryCode,
    string DisplayName,
    string DefaultCurrencyCode);

public static class AssessmentLocaleOptions
{
    public static IReadOnlyList<AssessmentLocaleOption> SupportedCultures { get; } =
        BuildSupportedCultures();

    public static IReadOnlyList<string> CurrencyCodes { get; } =
        SupportedCultures
            .Select(option => option.DefaultCurrencyCode)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(code => string.Equals(code, "ZAR", StringComparison.OrdinalIgnoreCase))
            .ThenBy(code => code, StringComparer.Ordinal)
            .ToArray();

    private static IReadOnlyList<AssessmentLocaleOption> BuildSupportedCultures()
    {
        var options = new List<AssessmentLocaleOption>();
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            try
            {
                var region = new RegionInfo(culture.Name);
                if (region.TwoLetterISORegionName.Length != 2
                    || region.ISOCurrencySymbol.Length != 3)
                {
                    continue;
                }

                options.Add(new(
                    culture.Name,
                    region.TwoLetterISORegionName,
                    $"{region.EnglishName} ({culture.DisplayName} - {culture.Name})",
                    region.ISOCurrencySymbol));
            }
            catch (ArgumentException)
            {
                // Some framework cultures do not map to an ISO country/region.
            }
        }

        return options
            .GroupBy(option => option.CultureName, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderByDescending(option => string.Equals(option.CultureName, "en-ZA", StringComparison.OrdinalIgnoreCase))
            .ThenBy(option => option.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
