using MeterDataService.Domain;
using Microsoft.EntityFrameworkCore;

namespace MeterDataService.Infrastructure.Persistence;

/// <summary>EF Core context of the PostgreSQL meter data store; tables and columns use snake_case.</summary>
/// <param name="options">Built with <see cref="DependencyInjection.UseMeterDataStore{TBuilder}"/>.</param>
public sealed class MeterDataDbContext(DbContextOptions<MeterDataDbContext> options) : DbContext(options)
{
    /// <summary>Market locations (Marktlokationen).</summary>
    public DbSet<MarketLocation> MarketLocations => Set<MarketLocation>();

    /// <summary>Meter locations (Messlokationen).</summary>
    public DbSet<MeterLocation> MeterLocations => Set<MeterLocation>();

    /// <summary>Meters (Zähler), including removed ones.</summary>
    public DbSet<Meter> Meters => Set<Meter>();

    /// <summary>Measurement series, one per meter location and OBIS code.</summary>
    public DbSet<MeasurementSeries> MeasurementSeries => Set<MeasurementSeries>();

    /// <summary>15-minute values; by far the largest table.</summary>
    public DbSet<MeasurementValue> MeasurementValues => Set<MeasurementValue>();

    /// <summary>Anomaly detector findings.</summary>
    public DbSet<SeriesAnnotation> SeriesAnnotations => Set<SeriesAnnotation>();

    /// <summary>Applies the <c>IEntityTypeConfiguration</c> classes of this assembly.</summary>
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MeterDataDbContext).Assembly);
}
