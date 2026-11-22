using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Shared.FinancialModels;

namespace ViabilityIQ.Application.FinancialCalculations;

public sealed record TradingStockProjectionAlert(string Code, string Title, string Message);

public sealed record TradingStockProjectionMonth(
    decimal ClosingStock,
    decimal CostOfGoodsSold,
    decimal CostOfGoodsSoldVatInclusive,
    decimal Purchases,
    decimal PurchasesVatInclusive,
    decimal TaxablePurchases,
    decimal StockInputVat,
    IReadOnlyDictionary<long, decimal> PurchasesByCategory,
    IReadOnlyDictionary<long, decimal> PurchasesVatInclusiveByCategory);

public sealed record TradingStockProjection(
    bool UsesClosingStockProfile,
    decimal OpeningStock,
    IReadOnlyList<TradingStockProjectionMonth> Months,
    IReadOnlyList<TradingStockProjectionAlert> Alerts);

public static class TradingStockProjectionCalculator
{
    private const int ProjectionMonths = 12;

    public static TradingStockProjection Calculate(
        IReadOnlyList<AssessmentSalesCategory> categories,
        IReadOnlyList<AssessmentSales> sales,
        IReadOnlyList<IncomeType> incomeTypes,
        IReadOnlyList<AssessmentStock> stock,
        decimal? costOfSalesPercentage)
    {
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(sales);
        ArgumentNullException.ThrowIfNull(incomeTypes);
        ArgumentNullException.ThrowIfNull(stock);

        var openingStock = stock.Sum(item => item.OpeningBalance);
        if (!stock.Any(item => item.MonthlyClosingStockValues.Any(value => value.HasValue)))
        {
            return new(false, openingStock, [], []);
        }

        var classifier = new IncomeTypeClassifier(incomeTypes);
        var salesCategories = categories
            .Where(category => classifier.Classify(category) == IncomeSourceKind.Sales)
            .ToList();
        var stockByCategory = stock
            .GroupBy(item => item.AssessmentSalesCategoryId)
            .ToDictionary(group => group.Key, group => group.ToList());
        var previousClosingByItem = stock.ToDictionary(
            item => item.AssessmentStockId,
            item => item.OpeningBalance);
        var previousClosingByCategory = stockByCategory.ToDictionary(
            group => group.Key,
            group => group.Value.Sum(item => item.OpeningBalance));
        var alerts = new List<TradingStockProjectionAlert>();
        var missingCostCategories = new HashSet<long>();
        var months = new List<TradingStockProjectionMonth>(ProjectionMonths);

        for (var monthIndex = 0; monthIndex < ProjectionMonths; monthIndex++)
        {
            var closingByCategory = stockByCategory.Keys.ToDictionary(
                categoryId => categoryId,
                _ => 0m);
            var closingStock = 0m;
            foreach (var item in stock)
            {
                var closingBalance = item.MonthlyClosingStockValues[monthIndex]
                    ?? previousClosingByItem[item.AssessmentStockId];
                closingByCategory[item.AssessmentSalesCategoryId] += closingBalance;
                closingStock += closingBalance;
                previousClosingByItem[item.AssessmentStockId] = closingBalance;
            }

            var purchasesByCategory = new Dictionary<long, decimal>();
            var purchasesVatInclusiveByCategory = new Dictionary<long, decimal>();
            var cogs = 0m;
            var purchases = 0m;
            var purchasesVatInclusive = 0m;
            var taxablePurchases = 0m;
            var stockInputVat = 0m;
            var cogsVatInclusive = 0m;

            foreach (var category in salesCategories)
            {
                var categorySales = sales
                    .Where(sale =>
                        sale.ProductCategoryId == category.AssessmentSalesCategoryId
                        && classifier.Classify(sale, category) == IncomeSourceKind.Sales)
                    .Sum(sale => MonthValue(sale.MonthlyValues, monthIndex));
                var categoryCogs = CalculateCategoryCogs(
                    category,
                    categorySales,
                    costOfSalesPercentage,
                    alerts,
                    missingCostCategories);
                var categoryChange = closingByCategory.GetValueOrDefault(category.AssessmentSalesCategoryId)
                    - previousClosingByCategory.GetValueOrDefault(category.AssessmentSalesCategoryId);
                var categoryPurchase = categoryCogs + categoryChange;
                var vatProfile = GetVatProfile(
                    stockByCategory.GetValueOrDefault(category.AssessmentSalesCategoryId));

                purchasesByCategory[category.AssessmentSalesCategoryId] = categoryPurchase;
                purchasesVatInclusiveByCategory[category.AssessmentSalesCategoryId] =
                    categoryPurchase * (1m + vatProfile.EffectiveRate);
                cogs += categoryCogs;
                purchases += categoryPurchase;
                cogsVatInclusive += categoryCogs * (1m + vatProfile.EffectiveRate);
                purchasesVatInclusive += categoryPurchase * (1m + vatProfile.EffectiveRate);
                taxablePurchases += categoryPurchase * vatProfile.TaxableShare;
                stockInputVat += categoryPurchase * vatProfile.EffectiveRate;

                if (categoryChange < 0m && categoryPurchase < 0m)
                {
                    alerts.Add(new(
                        $"stock-drawdown-{category.AssessmentSalesCategoryId}-{monthIndex + 1}",
                        "Stock reduction exceeds cost of sales",
                        $"{category.AssessmentSalesCategoryName ?? "Unnamed category"} closing stock falls by more than estimated cost of sales in Month {monthIndex + 1}. Review the stock count and sales assumptions."));
                }
            }

            foreach (var categoryId in stockByCategory.Keys.Except(purchasesByCategory.Keys))
            {
                var categoryChange = closingByCategory[categoryId]
                    - previousClosingByCategory.GetValueOrDefault(categoryId);
                var vatProfile = GetVatProfile(stockByCategory[categoryId]);
                purchasesByCategory[categoryId] = categoryChange;
                purchasesVatInclusiveByCategory[categoryId] =
                    categoryChange * (1m + vatProfile.EffectiveRate);
                purchases += categoryChange;
                purchasesVatInclusive += categoryChange * (1m + vatProfile.EffectiveRate);
                taxablePurchases += categoryChange * vatProfile.TaxableShare;
                stockInputVat += categoryChange * vatProfile.EffectiveRate;

                if (categoryChange < 0m)
                {
                    alerts.Add(new(
                        $"stock-drawdown-{categoryId}-{monthIndex + 1}",
                        "Stock reduction exceeds cost of sales",
                        $"Stock in category {categoryId} falls without a matching cost-of-sales estimate in Month {monthIndex + 1}. Review the stock count and sales assumptions."));
                }
            }

            months.Add(new(
                closingStock,
                cogs,
                cogsVatInclusive,
                purchases,
                purchasesVatInclusive,
                taxablePurchases,
                stockInputVat,
                purchasesByCategory,
                purchasesVatInclusiveByCategory));

            previousClosingByCategory = closingByCategory;
        }

        return new(true, openingStock, months, alerts);
    }

    private static decimal CalculateCategoryCogs(
        AssessmentSalesCategory category,
        decimal categorySales,
        decimal? costOfSalesPercentage,
        ICollection<TradingStockProjectionAlert> alerts,
        ISet<long> missingCostCategories)
    {
        if (categorySales == 0m)
        {
            return 0m;
        }

        if (category.MarkupPercentage > 0m)
        {
            return categorySales / (1m + category.MarkupPercentage / 100m);
        }

        if (costOfSalesPercentage.HasValue)
        {
            return categorySales
                * Math.Clamp(costOfSalesPercentage.Value, 0m, 100m)
                / 100m;
        }

        if (missingCostCategories.Add(category.AssessmentSalesCategoryId))
        {
            alerts.Add(new(
                $"missing-cost-of-sales-{category.AssessmentSalesCategoryId}",
                "Missing cost-of-sales inputs",
                $"{category.AssessmentSalesCategoryName ?? "Unnamed category"} has no category markup or fallback cost-of-sales percentage. Cost of sales is estimated as zero for the stock-derived purchase calculation."));
        }

        return 0m;
    }

    private static StockVatProfile GetVatProfile(IReadOnlyCollection<AssessmentStock>? items)
    {
        if (items is null || items.Count == 0)
        {
            return new(0m, 0m);
        }

        var rows = items
            .Where(item => item.TotalNoVAT > 0m)
            .ToList();
        var totalNet = rows.Sum(item => item.TotalNoVAT);
        if (totalNet == 0m)
        {
            return new(0m, 0m);
        }

        var taxableRows = rows.Where(item =>
            item.blIncludeVAT && item.TotalWithVAT >= item.TotalNoVAT).ToList();
        var taxableNet = taxableRows.Sum(item => item.TotalNoVAT);
        var vatAmount = taxableRows.Sum(item => item.TotalWithVAT - item.TotalNoVAT);
        return new(
            vatAmount / totalNet,
            taxableNet / totalNet);
    }

    private static decimal MonthValue(decimal[] values, int monthIndex) =>
        values.Length > monthIndex ? values[monthIndex] : 0m;

    private sealed record StockVatProfile(decimal EffectiveRate, decimal TaxableShare);
}
