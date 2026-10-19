namespace MeterDataService.Domain;

/// <summary>Physical metering device (Zähler) installed at a meter location for a period of time.</summary>
public sealed class Meter
{
    /// <summary>Longest serial number the database column holds.</summary>
    public const int SerialNumberMaxLength = 64;

    // Required by EF Core for materialization.
    private Meter()
    {
        SerialNumber = string.Empty;
    }

    internal Meter(Guid meterLocationId, string serialNumber, DateTimeOffset installedAt)
    {
        if (string.IsNullOrWhiteSpace(serialNumber) || serialNumber.Length > SerialNumberMaxLength)
        {
            throw new ArgumentException($"Serial number must be 1–{SerialNumberMaxLength} characters.", nameof(serialNumber));
        }

        Id = Guid.CreateVersion7();
        MeterLocationId = meterLocationId;
        SerialNumber = serialNumber;
        InstalledAt = installedAt.ToUniversalTime();
    }

    /// <summary>Technical key of the meter.</summary>
    public Guid Id { get; private set; }

    /// <summary>Manufacturer serial number (Zählernummer).</summary>
    public string SerialNumber { get; private set; }

    /// <summary>Technical key of the meter location the meter is installed at.</summary>
    public Guid MeterLocationId { get; private set; }

    /// <summary>Installation instant (Einbaudatum), stored in UTC.</summary>
    public DateTimeOffset InstalledAt { get; private set; }

    /// <summary>Removal instant (Ausbaudatum), stored in UTC; <c>null</c> while installed.</summary>
    public DateTimeOffset? RemovedAt { get; private set; }

    /// <summary>Records the removal (Ausbau), e.g. for a meter swap.</summary>
    /// <exception cref="InvalidOperationException">The meter has already been removed.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The removal is not after the installation.</exception>
    public void Remove(DateTimeOffset removedAt)
    {
        if (RemovedAt is not null)
        {
            throw new InvalidOperationException($"Meter '{SerialNumber}' has already been removed.");
        }

        var utc = removedAt.ToUniversalTime();
        if (utc <= InstalledAt)
        {
            throw new ArgumentOutOfRangeException(nameof(removedAt), removedAt, "Removal must be after installation.");
        }

        RemovedAt = utc;
    }
}
