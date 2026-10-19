namespace MeterDataService.Application.Aggregation;

/// <summary>
/// Totals of the billed energy of a market location (Marktlokation, MaLo) over a period of German calendar days:
/// the values of its energy series (OBIS code by direction), summed per bucket.
/// </summary>
/// <remarks>
/// Buckets without any value are left out, so a caller can tell "no data" from "zero consumption". Buckets at the
/// edge of the period only hold the period's values, e.g. a monthly total for the 10th to the 20th.
/// </remarks>
public interface IAggregationRepository
{
    /// <summary>Totals per hour, in UTC order; the fall-back day has two distinct 02:00 buckets.</summary>
    Task<IReadOnlyList<EnergyTotal>> GetHourlyTotalsAsync(string maLoId, DateOnly firstDay, DateOnly lastDay, CancellationToken cancellationToken);

    /// <summary>Totals per German calendar day (local midnight to local midnight, 23 to 25 hours).</summary>
    Task<IReadOnlyList<EnergyTotal>> GetDailyTotalsAsync(string maLoId, DateOnly firstDay, DateOnly lastDay, CancellationToken cancellationToken);

    /// <summary>Totals per German calendar month.</summary>
    Task<IReadOnlyList<EnergyTotal>> GetMonthlyTotalsAsync(string maLoId, DateOnly firstDay, DateOnly lastDay, CancellationToken cancellationToken);
}
