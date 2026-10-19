namespace MeterDataService.Domain;

/// <summary>
/// Market location (Marktlokation, MaLo): the point at which energy is supplied or fed in and
/// billed. Consumption is aggregated per market location, not per meter.
/// </summary>
public sealed class MarketLocation
{
    private readonly List<MeterLocation> _meterLocations = [];

    // Required by EF Core for materialization.
    private MarketLocation()
    {
        MaLoId = string.Empty;
    }

    /// <summary>Creates a market location; the ID's check digit is validated.</summary>
    /// <exception cref="ArgumentException"><paramref name="maLoId"/> is not a valid market location ID.</exception>
    public MarketLocation(string maLoId, EnergyDirection direction)
    {
        if (!MarketLocationId.IsValid(maLoId))
        {
            throw new ArgumentException($"'{maLoId}' is not a valid market location ID.", nameof(maLoId));
        }

        if (!Enum.IsDefined(direction))
        {
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "Unknown energy direction.");
        }

        Id = Guid.CreateVersion7();
        MaLoId = maLoId;
        Direction = direction;
    }

    /// <summary>Technical key; the business key is <see cref="MaLoId"/>.</summary>
    public Guid Id { get; private set; }

    /// <summary>11-digit market location ID (Marktlokations-ID).</summary>
    public string MaLoId { get; private set; }

    /// <summary>Whether energy is drawn (consumption) or fed in (generation) at this location.</summary>
    public EnergyDirection Direction { get; private set; }

    /// <summary>Meter locations whose measurements make up this market location's energy.</summary>
    public IReadOnlyCollection<MeterLocation> MeterLocations => _meterLocations;

    /// <summary>Assigns a meter location. Each meter location can be assigned only once.</summary>
    /// <exception cref="InvalidOperationException">The meter location is already assigned.</exception>
    public MeterLocation AddMeterLocation(string meLoId)
    {
        if (_meterLocations.Exists(m => m.MeLoId == meLoId))
        {
            throw new InvalidOperationException($"Meter location '{meLoId}' is already assigned to market location '{MaLoId}'.");
        }

        var meterLocation = new MeterLocation(Id, meLoId);
        _meterLocations.Add(meterLocation);
        return meterLocation;
    }
}
