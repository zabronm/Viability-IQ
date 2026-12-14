using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace ViabilityIQ.Web.Services;

public sealed record AssessmentImportTable(
    IReadOnlyList<string> Headers,
    IReadOnlyList<IReadOnlyDictionary<string, string>> Rows);

public static class AssessmentImportFileParser
{
    public const int MaximumDataRows = 10_000;
    private const int MaximumColumns = 256;
    private const long MaximumExpandedXmlBytes = 50 * 1024 * 1024;
    private static readonly XNamespace SpreadsheetNamespace =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static async Task<AssessmentImportTable> ParseAsync(
        Stream stream,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var extension = Path.GetExtension(fileName);
        if (extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
        {
            using var reader = new StreamReader(
                stream,
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true,
                leaveOpen: true);
            var csv = await reader.ReadToEndAsync(cancellationToken);
            return BuildTable(ReadCsvRecords(csv, cancellationToken));
        }

        if (extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return await ReadXlsxAsync(stream, cancellationToken);
        }

        throw new InvalidDataException("Choose a CSV or Excel .xlsx file.");
    }

    private static List<List<string>> ReadCsvRecords(
        string csv,
        CancellationToken cancellationToken)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var value = new StringBuilder();
        var inQuotes = false;
        var fieldStarted = false;
        var skipLineFeed = false;

        for (var index = 0; index < csv.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var character = csv[index];
            if (skipLineFeed)
            {
                skipLineFeed = false;
                if (character == '\n')
                {
                    continue;
                }
            }

            if (inQuotes)
            {
                if (character == '"')
                {
                    if (index + 1 < csv.Length && csv[index + 1] == '"')
                    {
                        index++;
                        value.Append('"');
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    value.Append(character);
                }

                continue;
            }

            if (character == '"' && !fieldStarted && value.Length == 0)
            {
                inQuotes = true;
                fieldStarted = true;
            }
            else if (character == ',' )
            {
                record.Add(value.ToString());
                value.Clear();
                fieldStarted = false;
            }
            else if (character is '\r' or '\n')
            {
                record.Add(value.ToString());
                value.Clear();
                AddRecordIfNotBlank(records, record);
                record = new List<string>();
                fieldStarted = false;
                skipLineFeed = character == '\r';
                EnsureRowLimit(records.Count);
            }
            else
            {
                if (character == '"')
                {
                    throw new InvalidDataException("The CSV file contains an unexpected quote.");
                }

                value.Append(character);
                fieldStarted = true;
            }
        }

        if (inQuotes)
        {
            throw new InvalidDataException("The CSV file contains an unclosed quoted field.");
        }

        if (record.Count > 0 || value.Length > 0 || fieldStarted)
        {
            record.Add(value.ToString());
            AddRecordIfNotBlank(records, record);
        }

        EnsureRowLimit(records.Count);
        return records;
    }

    private static async Task<AssessmentImportTable> ReadXlsxAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var workbook = await ReadXmlEntryAsync(archive, "xl/workbook.xml", cancellationToken);
        var relationshipId = workbook
            .Descendants(SpreadsheetNamespace + "sheet")
            .Select(sheet => sheet.Attribute(
                XName.Get("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships"))?.Value)
            .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));
        if (relationshipId is null)
        {
            throw new InvalidDataException("The Excel workbook does not contain a worksheet.");
        }

        var relationships = await ReadXmlEntryAsync(
            archive,
            "xl/_rels/workbook.xml.rels",
            cancellationToken);
        XNamespace relationshipNamespace =
            "http://schemas.openxmlformats.org/package/2006/relationships";
        var worksheetTarget = relationships
            .Descendants(relationshipNamespace + "Relationship")
            .FirstOrDefault(item => item.Attribute("Id")?.Value == relationshipId)?
            .Attribute("Target")?.Value;
        if (string.IsNullOrWhiteSpace(worksheetTarget))
        {
            throw new InvalidDataException("The Excel workbook's first worksheet could not be located.");
        }

        var worksheetPath = ResolveWorksheetPath(worksheetTarget);
        var sharedStrings = await ReadSharedStringsAsync(archive, cancellationToken);
        var worksheet = await ReadXmlEntryAsync(archive, worksheetPath, cancellationToken);
        var records = ReadWorksheetRecords(worksheet, sharedStrings);
        EnsureRowLimit(records.Count);
        return BuildTable(records);
    }

    private static async Task<XDocument> ReadXmlEntryAsync(
        ZipArchive archive,
        string path,
        CancellationToken cancellationToken)
    {
        var entry = archive.GetEntry(path)
            ?? throw new InvalidDataException($"The Excel file is missing '{path}'.");
        if (entry.Length > MaximumExpandedXmlBytes)
        {
            throw new InvalidDataException("The Excel worksheet data is too large to import safely.");
        }

        await using var entryStream = entry.Open();
        using var reader = XmlReader.Create(entryStream, new XmlReaderSettings
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumExpandedXmlBytes
        });
        return await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
    }

    private static async Task<IReadOnlyList<string>> ReadSharedStringsAsync(
        ZipArchive archive,
        CancellationToken cancellationToken)
    {
        if (archive.GetEntry("xl/sharedStrings.xml") is null)
        {
            return Array.Empty<string>();
        }

        var sharedStrings = await ReadXmlEntryAsync(
            archive,
            "xl/sharedStrings.xml",
            cancellationToken);
        return sharedStrings
            .Descendants(SpreadsheetNamespace + "si")
            .Select(item => string.Concat(
                item.Descendants(SpreadsheetNamespace + "t").Select(text => text.Value)))
            .ToArray();
    }

    private static List<List<string>> ReadWorksheetRecords(
        XDocument worksheet,
        IReadOnlyList<string> sharedStrings)
    {
        var records = new List<List<string>>();
        foreach (var row in worksheet.Descendants(SpreadsheetNamespace + "row"))
        {
            var values = new SortedDictionary<int, string>();
            foreach (var cell in row.Elements(SpreadsheetNamespace + "c"))
            {
                var reference = cell.Attribute("r")?.Value;
                var columnIndex = GetColumnIndex(reference);
                if (columnIndex < 0 || columnIndex >= MaximumColumns)
                {
                    throw new InvalidDataException(
                        $"The Excel worksheet exceeds the supported {MaximumColumns}-column limit.");
                }

                var type = cell.Attribute("t")?.Value;
                var value = type == "inlineStr"
                    ? string.Concat(cell.Descendants(SpreadsheetNamespace + "t").Select(text => text.Value))
                    : cell.Element(SpreadsheetNamespace + "v")?.Value ?? string.Empty;

                if (type == "s" && value.Length > 0)
                {
                    if (!int.TryParse(value, out var sharedStringIndex)
                        || sharedStringIndex < 0
                        || sharedStringIndex >= sharedStrings.Count)
                    {
                        throw new InvalidDataException("The Excel file contains an invalid shared string reference.");
                    }

                    value = sharedStrings[sharedStringIndex];
                }
                else if (type == "b")
                {
                    value = value == "1" ? "true" : "false";
                }

                values[columnIndex] = value;
            }

            if (values.Count == 0)
            {
                continue;
            }

            var lastColumn = values.Keys.Max();
            var recordValues = Enumerable.Repeat(string.Empty, lastColumn + 1).ToList();
            foreach (var (column, value) in values)
            {
                recordValues[column] = value;
            }

            AddRecordIfNotBlank(records, recordValues);
            EnsureRowLimit(records.Count);
        }

        return records;
    }

    private static string ResolveWorksheetPath(string target)
    {
        var normalizedTarget = target.Replace('\\', '/');
        var segments = normalizedTarget.StartsWith("/", StringComparison.Ordinal)
            || normalizedTarget.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)
            ? new List<string>()
            : new List<string> { "xl" };
        foreach (var segment in normalizedTarget.Split('/'))
        {
            if (segment.Length == 0 || segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    throw new InvalidDataException("The Excel worksheet path is invalid.");
                }

                segments.RemoveAt(segments.Count - 1);
            }
            else
            {
                segments.Add(segment);
            }
        }

        return string.Join('/', segments);
    }

    private static int GetColumnIndex(string? cellReference)
    {
        if (string.IsNullOrWhiteSpace(cellReference))
        {
            return -1;
        }

        var index = 0;
        var foundLetters = false;
        foreach (var character in cellReference)
        {
            if (!char.IsLetter(character))
            {
                break;
            }

            foundLetters = true;
            index = (index * 26) + (char.ToUpperInvariant(character) - 'A' + 1);
        }

        return foundLetters ? index - 1 : -1;
    }

    private static AssessmentImportTable BuildTable(IReadOnlyList<List<string>> records)
    {
        if (records.Count == 0)
        {
            throw new InvalidDataException("The file is empty.");
        }

        var headers = records[0].Select(value => value.Trim()).ToArray();
        if (headers.Length == 0 || headers.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidDataException("Every column in the header row must have a name.");
        }

        if (headers.Length > MaximumColumns)
        {
            throw new InvalidDataException(
                $"Import files are limited to {MaximumColumns} columns.");
        }

        if (headers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Length)
        {
            throw new InvalidDataException("The file contains duplicate column names.");
        }

        var rows = new List<IReadOnlyDictionary<string, string>>(records.Count - 1);
        for (var index = 1; index < records.Count; index++)
        {
            var values = records[index];
            if (values.Count > headers.Length)
            {
                throw new InvalidDataException(
                    $"Row {index + 1} has more values than the header row.");
            }

            var row = new Dictionary<string, string>(headers.Length, StringComparer.OrdinalIgnoreCase);
            for (var column = 0; column < headers.Length; column++)
            {
                row[headers[column]] = column < values.Count ? values[column].Trim() : string.Empty;
            }

            rows.Add(row);
        }

        return new AssessmentImportTable(headers, rows);
    }

    private static void AddRecordIfNotBlank(List<List<string>> records, List<string> record)
    {
        if (record.Any(value => !string.IsNullOrWhiteSpace(value)))
        {
            records.Add(record);
        }
    }

    private static void EnsureRowLimit(int rowCount)
    {
        if (rowCount > MaximumDataRows + 1)
        {
            throw new InvalidDataException(
                $"Import files are limited to {MaximumDataRows:N0} data rows.");
        }
    }
}
