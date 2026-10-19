namespace MeterDataService.Application.Import;

/// <summary>Lifecycle of an import job: Queued → Processing → Completed or Failed.</summary>
public enum ImportJobState
{
    /// <summary>Accepted by the endpoint and waiting in the channel.</summary>
    Queued = 1,

    /// <summary>Taken off the channel by the background service.</summary>
    Processing = 2,

    /// <summary>Values are persisted; the summary has the counts, including rejected rows.</summary>
    Completed = 3,

    /// <summary>Processing threw; the file itself may be fine. Rejected rows don't make a job fail.</summary>
    Failed = 4,
}

/// <summary>Counts from parsing and validating one file.</summary>
/// <param name="RowsRead">Data rows that could be parsed.</param>
/// <param name="ParseErrors">Rows that could not be read at all (see <see cref="CsvImportParser"/>).</param>
/// <param name="Accepted">Parsed values that passed every plausibility rule.</param>
/// <param name="Rejected">Parsed values rejected by a plausibility rule; candidates for gap filling.</param>
/// <param name="MissingIntervals">Intervals in the covered days without any value.</param>
/// <param name="Findings">Period-level warnings, e.g. one per contiguous gap or wrong DST interval count.</param>
/// <param name="Substituted">
/// Values written by gap filling (Ersatzwertbildung) for the covered days, including zero fallbacks. Can exceed
/// <paramref name="Rejected"/> + <paramref name="MissingIntervals"/> when earlier placeholders are replaced too.
/// </param>
/// <param name="Anomalies">Spikes and change points the anomaly detector found in the covered days.</param>
/// <param name="QualityScore">
/// <see cref="Quality.DataQualityScorer"/> score (0–100) of the stored series over the covered days after gap filling;
/// null when the file held no readable values.
/// </param>
public sealed record ImportSummary(
    int RowsRead,
    int ParseErrors,
    int Accepted,
    int Rejected,
    int MissingIntervals,
    int Findings,
    int Substituted,
    int Anomalies = 0,
    decimal? QualityScore = null);

/// <summary>Where a job stands; what the client sees when polling.</summary>
public sealed record ImportJobStatus(
    Guid JobId,
    string MarketLocationId,
    string FileName,
    ImportJobState State,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? FinishedAt = null,
    ImportSummary? Summary = null,
    string? Error = null);
