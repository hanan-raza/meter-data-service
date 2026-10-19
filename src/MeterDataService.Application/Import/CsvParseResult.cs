namespace MeterDataService.Application.Import;

/// <summary>A row that could not be read at all, e.g. an unparseable timestamp.</summary>
public sealed record CsvParseError(int LineNumber, string Message);

/// <summary>Outcome of reading a CSV file.</summary>
/// <param name="Readings">Rows that could be read, in file order.</param>
/// <param name="Errors">Rows that could not be read.</param>
public sealed record CsvParseResult(IReadOnlyList<ImportedReading> Readings, IReadOnlyList<CsvParseError> Errors);
