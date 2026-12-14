# Accounting data imports

The assessment **Import Data** tab, located after **Funding & Assets** on the **Assumptions/Baseline** page, imports Sales, Expenses, Assets, and Stock from CSV or Excel `.xlsx` files. Imports are mapped, validated, previewed, and explicitly confirmed before saving. They add records unless the user explicitly enables **Overwrite matching existing records**.

## Import workflow

1. Open an assessment, navigate to **Assumptions/Baseline**, then choose the **Import Data** tab.
2. Select **Sales**, **Expenses**, **Assets**, or **Stock**. Sales and Expenses also require a monthly-summary or transaction-level file layout.
3. Download any template from the **CSV templates** list; templates are available without changing the selected import type. Select a `.csv` or `.xlsx` file. Files are limited to 10 MB and 10,000 data rows. Excel workbooks use the first worksheet.
4. Map file columns to assessment fields. For Sales, map each file category to a Sales Category selected for this assessment from active Product/Service Categories in Settings. For Expenses, map preset items or retain an unmatched item name as an assessment-specific expense item.
5. Validate and review the preview. Resolve global issues such as missing required mappings or currency mismatch. Row-level validation and duplicate issues can be skipped by selecting **Skip invalid or duplicate rows and import valid records**.
6. To replace a matching existing record, explicitly select **Overwrite matching existing records**. Review the matching rules below before confirming.
7. Select **Import records**. The page reports added, updated, and skipped counts; successful or partial imports also refresh the assessment navigation indicators.

## Templates

- Sales monthly summary: `ViabilityIQ.Web\wwwroot\templates\assessment-sales-monthly-template.csv`
- Sales transactions: `ViabilityIQ.Web\wwwroot\templates\assessment-sales-transactions-template.csv`
- Expenses monthly summary: `ViabilityIQ.Web\wwwroot\templates\assessment-expenses-monthly-template.csv`
- Expenses transactions: `ViabilityIQ.Web\wwwroot\templates\assessment-expenses-transactions-template.csv`
- Asset register: `ViabilityIQ.Web\wwwroot\templates\assessment-assets-template.csv`
- Stock opening balances and monthly profile: `ViabilityIQ.Web\wwwroot\templates\assessment-stock-template.csv`

## Data interpretation and matching

- Monthly summary rows map directly to months 1–12 of the assessment projection.
- Transaction dates map to the assessment month containing the transaction date. A transaction outside the assessment's 12-month forecast is rejected.
- Transaction rows are grouped by category/type plus description; amounts are summed into the corresponding month. Sales rows with different VAT settings remain separate.
- Asset records remain individual records. If an asset acquisition month is not mapped, an acquisition date within the projection is used to infer it; a date before the assessment start denotes a pre-existing asset.
- Expense item names can match an existing preset by name or ID, or be retained as assessment-specific text. Custom names do not add records to the tenant's shared preset list. Expense types and other required categories must still match an existing active value.
- Blank currency fields are treated as the assessment's reporting currency. A populated currency must match the assessment currency; no exchange-rate conversion occurs.
- Numbers and dates are parsed using the assessment's selected locale, with invariant parsing accepted as a fallback for common exported formats. Boolean fields accept `true`/`false`, `yes`/`no`, and `1`/`0`.
- Duplicate rows within the uploaded file are flagged and must be corrected or skipped; overwrite applies only to a matching record that already exists in the assessment.
- Sales matches use the mapped assessment category, income type, and normalized description. Expense matching also checks the expense type and description; near-duplicates are reported and are not overwritten automatically. Asset matches use the asset reference when provided, otherwise the name. Stock matches use the assessment Sales Category and item description.
- Overwrite is offered only when exactly one existing record matches. If multiple existing records match, resolve those duplicates in the assessment before importing. When overwrite is off, a matching existing record is reported as a duplicate and is not added.

Locale choices include supported country-specific cultures and the currencies represented by those cultures. The locale affects assessment number/date parsing and formatting; it does not translate application labels or convert amounts. The assessment continues to use one reporting currency throughout.

## Persistence and feedback

All rows are validated before the first write. Each record is saved through the existing assessment repository, which applies the normal audit, authorization, and assessment-write checks. A database or authorization failure during the save phase can occur after earlier records have committed because the generic repository owns a transaction per record, not one transaction for the whole import. The page reports the number saved; refreshes duplicate checks and assessment navigation indicators after successful or partial saves; and displays both the normal success toast and the on-page result. If refreshing import data also fails, reload the page before creating another preview.

The Stock navigation indicator requires active stock inputs with at least one nonzero quantity or financial value. Empty rows and rows containing only zero values do not mark Stock as populated. Manufacturing readiness checks include active raw-material and WIP/finished-goods inputs.

The implementation is in `ViabilityIQ.Web\Components\Pages_Assessments\AssessmentDataImportPage.razor(.cs)` and `ViabilityIQ.Web\Services\AssessmentImportFileParser.cs`. CSV parsing supports quoted fields and embedded newlines. XLSX parsing reads the first worksheet without enabling external XML entities. Install `ViabilityIQ.Modules\Database_Sql\2026-12-13_AssessmentCustomExpenseItems.sql` before deploying assessment-specific expense names; it adds the name column, makes the preset-item reference optional, and backfills names for existing expense records.
