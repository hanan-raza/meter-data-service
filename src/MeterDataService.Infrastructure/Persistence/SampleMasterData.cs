using MeterDataService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MeterDataService.Infrastructure.Persistence;

/// <summary>
/// Master data (Stammdaten) for the market locations used in the README, the <c>.http</c> file and the
/// edifact-energy-parser demo. Values for an unknown market location are refused, so without them the
/// quick start's first import and every MSCONS forwarded by the parser would fail.
/// </summary>
public static class SampleMasterData
{
    /// <summary>Household market location (consumption) the sample CSV files are imported into.</summary>
    public const string MaLoId = "41373559241";

    /// <summary>Meter location measuring <see cref="MaLoId"/>.</summary>
    public const string MeLoId = "DE0001234567890000000000000041373";

    /// <summary>
    /// Consumption market location that edifact-energy-parser forwards metering point 1 of its sample MSCONS to.
    /// </summary>
    public const string MsconsConsumptionMaLoId = "51238696781";

    /// <summary>Meter location (Messlokation) of <see cref="MsconsConsumptionMaLoId"/>, as sent in the MSCONS LOC+172.</summary>
    public const string MsconsConsumptionMeLoId = "DE0001234567800000000000000000001";

    /// <summary>
    /// Generation (PV feed-in) market location that edifact-energy-parser forwards metering point 2 of its sample
    /// MSCONS to.
    /// </summary>
    public const string MsconsGenerationMaLoId = "51238696799";

    /// <summary>Meter location (Messlokation) of <see cref="MsconsGenerationMaLoId"/>, as sent in the MSCONS LOC+172.</summary>
    public const string MsconsGenerationMeLoId = "DE0001234567800000000000000000002";

    private static readonly (string MaLoId, string MeLoId, EnergyDirection Direction)[] Locations =
    [
        (MaLoId, MeLoId, EnergyDirection.Consumption),
        (MsconsConsumptionMaLoId, MsconsConsumptionMeLoId, EnergyDirection.Consumption),
        (MsconsGenerationMaLoId, MsconsGenerationMeLoId, EnergyDirection.Generation),
    ];

    /// <summary>
    /// Creates each sample market location with one meter location and its energy series, unless it exists.
    /// Checked one by one, so a database seeded by an older version gets the locations added later.
    /// </summary>
    public static async Task EnsureAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MeterDataDbContext>();

        var sampleIds = Locations.Select(l => l.MaLoId).ToList();
        var existing = await context.MarketLocations
            .Where(m => sampleIds.Contains(m.MaLoId))
            .Select(m => m.MaLoId)
            .ToListAsync(cancellationToken);

        foreach (var (maLoId, meLoId, direction) in Locations.Where(l => !existing.Contains(l.MaLoId)))
        {
            var marketLocation = new MarketLocation(maLoId, direction);
            marketLocation.AddMeterLocation(meLoId).AddSeries(MeasurementSeries.EnergyObisCodeFor(direction));
            context.MarketLocations.Add(marketLocation);
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
