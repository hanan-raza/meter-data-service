# meter-data-service

> ASP.NET Core Web API for meter data management, gap filling, and anomaly detection in the German energy market.

![CI](https://github.com/hanan-raza/meter-data-service/actions/workflows/ci.yml/badge.svg)

---

## Portfolio Overview

This repo is one of four that together model a supplier's back office for the German electricity market:

| Repo | What it does |
|------|--------------|
| [meter-data-service](https://github.com/hanan-raza/meter-data-service) (this repo) | Meter data management: 15-minute values, CSV import with validation, gap filling (Ersatzwertbildung), aggregation and ML.NET anomaly detection. ASP.NET Core, PostgreSQL. |
| [edifact-energy-parser](https://github.com/hanan-raza/edifact-energy-parser) | Market communication: an F# + FParsec parser for MSCONS and UTILMD, composable validation, round-trip serialisation, a message workflow, an APERAK-style response generator, and MSCONS import into meter-data-service. |
| [energy-billing-engine](https://github.com/hanan-raza/energy-billing-engine) | Billing: contracts, tariffs, network fees, levies and VAT, pro-rata periods, "explain my bill" calculation trees, QuestPDF invoices, Storno and fixed vs dynamic tariff comparison. SQL Server and Oracle. |
| [energy-portal](https://github.com/hanan-raza/energy-portal) | The portal: React + TypeScript frontend and an ASP.NET Core backend-for-frontend over the three services, with a SignalR live meter, an ML.NET forecast, a CO₂ estimate and a tariff advisor. |

Start everything (all four services, both databases and the frontend) with the four repos cloned side by side:

```bash
git clone https://github.com/hanan-raza/meter-data-service
git clone https://github.com/hanan-raza/edifact-energy-parser
git clone https://github.com/hanan-raza/energy-billing-engine
git clone https://github.com/hanan-raza/energy-portal
cd energy-portal && docker compose up --build
```

Then open http://localhost:3000.

---

## Problem

In the liberalized German energy market, metering point operators (Messstellenbetreiber) must collect, validate, and forward 15-minute interval values (Lastgangdaten) for every interval-metered market location (Marktlokation), such as commercial customers, PV systems and smart-meter households. Real-world data is imperfect: sensors miss intervals during daylight saving transitions, communication failures create gaps, and faulty hardware produces spikes.

This service models the full meter data lifecycle: ingesting raw CSV readings, validating each value against plausibility rules, applying gap-filling algorithms (Ersatzwertbildung) with full traceability, and exposing aggregated consumption via a clean REST API.

Every import also runs ML.NET anomaly detection over the delivered days and rates them with a data-quality score, flagging suspicious patterns — giving grid operators an early warning before a bad value becomes a billing dispute.

---

## Features

- Model: `MeterLocation` (Messlokation), `MarketLocation` (Marktlokation), `Meter`, `MeasurementSeries`, 15-minute intervals
- Synthetic data generator: H0 household profile, commercial profile, PV feed-in profile, with injected gaps and outliers
- Import pipeline: CSV → validation (negative values, spikes, missing intervals, DST days) → per-value status (`Measured`, `Estimated`, `Replaced`)
- Gap filling (Ersatzwertbildung): linear interpolation for short gaps, similar-day method for long gaps — every replacement is traceable
- REST API: market locations, the 15-minute series with status and substitution trace, and consumption reports (hourly, daily, monthly) with completeness. Documented with OpenAPI + Scalar.
- Anomaly detection: ML.NET spike and change-point detection, stored as annotations per interval, plus an explainable data-quality score (0–100) per import
- Background ingestion via `Channel<T>` and `BackgroundService`
- OpenTelemetry metrics for import throughput
- BenchmarkDotNet import benchmarks: one week (672 intervals) through parse → validate → gap fill in ~2.6 ms, ~11 ms including ML.NET

---

## Innovation

Most meter data tools stop at "the gap was filled". This service also stores how each value came about, and shows it:

- **Every substitute can be recomputed from its own row.** A `Replaced` value stores its method plus the two anchor values (interpolation) or the source day (similar day). The API returns this trace per interval, so a disputed 15-minute value can be explained without opening a log or rerunning anything.
- **Anomaly detection that knows what a load profile looks like.** A raw household profile ramps up every morning, which naive change-point detection flags every day. Here change points run on the difference to the same local time one week earlier, which removes the daily and weekly shape. The comparison is by wall-clock time, so the week after a clock change compares 18:00 with 18:00. Findings are annotations; values are never changed by a model.
- **A data-quality score you can check by hand.** It is 0–100, built from counts in `decimal` (metered share, substitution share, anomalies per day) and returned with the counts it came from. The same data always gives the same score.
- **Ingestion with back-pressure.** A bounded `Channel<T>` answers `503 Retry-After` when full instead of buffering without limit. One reader keeps deliveries for a market location in order, and each file is saved in one transaction.
- **DST-correct from end to end.** 92 / 96 / 100 intervals per day, the repeated 02:00 hour as two distinct intervals and two hourly buckets, and German calendar days as the only period unit in the API. Dedicated test suites back all of it.
- **Measured, not guessed.** OpenTelemetry metrics for throughput and queue depth, and a BenchmarkDotNet suite that found and removed a quadratic lookup in the import.

---

## Architecture

```mermaid
flowchart TD
    client(["Client: curl, .http file, Scalar UI"])

    subgraph api["MeterDataService.Api"]
        importCtl["ImportController<br/>POST /api/import, GET /api/import/{id}"]
        readCtl["MarketLocation-, Measurement-,<br/>ConsumptionController"]
        otel["OpenTelemetry metrics exporter"]
    end

    subgraph app["MeterDataService.Application"]
        channel[["ImportChannel<br/>bounded Channel#60;ImportJob#62;, capacity 100"]]
        tracker["ImportJobTracker<br/>job state + summary, in memory"]
        worker["ImportBackgroundService<br/>one job at a time, DI scope per job"]
        parser["CsvImportParser"]
        validation["ValidationEngine"]
        gapFill["GapFillingService<br/>GapDetector → LinearInterpolationFiller → SimilarDayFiller"]
        scorer["DataQualityScorer"]
        metrics["ImportMetrics"]
        queries["MeasurementQueryService,<br/>ConsumptionQueryService"]
    end

    subgraph infra["MeterDataService.Infrastructure"]
        detector["AnomalyDetector<br/>ML.NET spike + change point"]
        seriesRepo["MeasurementSeriesRepository"]
        readRepos["MarketLocationReadRepository,<br/>MeasurementReadRepository,<br/>AggregationRepository"]
    end

    db[("PostgreSQL 17<br/>EF Core, numeric(18,5), timestamptz")]

    client -->|"multipart CSV"| importCtl
    importCtl -->|MarkQueued| tracker
    importCtl -->|"TryEnqueue, full → 503"| channel
    channel -->|ReadAllAsync| worker
    worker -->|"1 parse"| parser
    worker -->|"2 validate"| validation
    worker -->|"3 load period + 14 lookback days"| seriesRepo
    worker -->|"4 fill gaps"| gapFill
    worker -->|"5 annotate via IAnomalyDetector"| detector
    worker -->|"6 score"| scorer
    worker -->|"7 save in one transaction"| seriesRepo
    worker -->|"Completed / Failed + counts"| tracker
    worker --> metrics
    metrics --> otel
    seriesRepo --> db

    client -->|"GET market locations, measurements, consumption"| readCtl
    readCtl -->|"series, consumption"| queries
    readCtl -->|"master data"| readRepos
    queries --> readRepos
    readRepos --> db
```

The solution follows a light Clean Architecture with three dependency rules:

- **Domain** (`MarketLocation`, `MeterLocation`, `Meter`, `MeasurementSeries`, `MeasurementValue`, `SeriesAnnotation`, `GermanCalendar`) has no dependencies. Its entities guard their own invariants.
- **Application** holds the import pipeline, gap filling, quality scoring and query services. It defines the interfaces it needs (`IMeasurementSeriesRepository`, `IAnomalyDetector`, the read repositories) and doesn't know EF Core or ML.NET.
- **Infrastructure** implements those interfaces with EF Core/Npgsql and ML.NET. **Api** wires everything together and only translates HTTP to application calls.

Gap filling and scoring are pure in-memory work on the loaded `MeasurementSeries`, so they are unit-tested without a database. Only loading, saving and the SQL aggregation need PostgreSQL. Why PostgreSQL: [ADR 0004](docs/adr/0004-postgresql-over-sqlserver.md). Why a channel instead of a broker: [ADR 0005](docs/adr/0005-channel-background-service.md).

### Data model

```mermaid
erDiagram
    MARKET_LOCATION ||--o{ METER_LOCATION : "is measured at"
    METER_LOCATION ||--o{ METER : "has installed (over time)"
    METER_LOCATION ||--o{ MEASUREMENT_SERIES : "records"
    MEASUREMENT_SERIES ||--o{ MEASUREMENT_VALUE : "contains"
    MEASUREMENT_SERIES ||--o{ SERIES_ANNOTATION : "is annotated by"
    MARKET_LOCATION {
        uuid id
        char malo_id
        string direction
    }
    METER_LOCATION {
        uuid id
        char melo_id
    }
    METER {
        uuid id
        string serial_number
        timestamptz installed_at
        timestamptz removed_at
    }
    MEASUREMENT_SERIES {
        uuid id
        string obis_code
    }
    MEASUREMENT_VALUE {
        bigint id
        timestamptz interval_start
        numeric value
        string status
        string replaced_by
        numeric anchor_value_before
        numeric anchor_value_after
        date source_day
    }
    SERIES_ANNOTATION {
        bigint id
        timestamptz interval_start
        string type
        numeric score
    }
```

Domain entities live in `MeterDataService.Domain` and guard their own invariants (valid MaLo/MeLo IDs with check digit, one installed meter per meter location, 15-minute aligned UTC interval starts, at most 5 decimal places). `MeterDataService.Infrastructure` maps them to PostgreSQL with EF Core: energy values as `numeric(18,5)`, timestamps as `timestamptz`, and a unique index on `(measurement_series_id, interval_start)`.

### Synthetic data

`SyntheticProfileGenerator` (`MeterDataService.Application`) produces realistic 15-minute series for any range of German calendar days:

- **Household (H0)**: hourly weekday/Saturday/Sunday shapes plus the H0 dynamization polynomial (more load in winter), scaled to a given annual consumption.
- **Commercial**: a flat base load (Bandlast) with ±5 % noise.
- **PV feed-in**: a sine-shaped day around solar noon in UTC, so production doesn't jump by an hour at the DST switch. Day length and peak height follow the season, and a random cloud factor applies per day.

Defects arrive the way they do from the field: gaps are missing intervals (default 0.5 %), spikes are values multiplied by 4–8× that still carry status `Measured` (default 0.2 %). With a fixed `Seed`, a series can be reproduced exactly, and changing a probability doesn't change the undisturbed values.

### CSV import and validation

`CsvImportParser` (CsvHelper) reads files with the columns `timestamp`, `value` (kWh) and `status`:

```csv
timestamp;value;status
2026-10-25T02:00:00+02:00;0,412;Measured
2026-10-25T02:00:00+01:00;0,398;Measured
2026-10-25 03:00;0.405;Estimated
```

- Comma or semicolon separator, decimal point or decimal comma, any column order, case-insensitive header and status.
- Timestamps are the interval start in ISO 8601. With an offset (or `Z`) they are unambiguous. Without one they are German local time: the repeated 02:00 hour on the fall-back day is assigned by order (first summer time, then winter time), and local times skipped in spring are errors.
- A malformed row (bad timestamp, not on a quarter hour, more than 5 decimals, unknown status) becomes an error with its line number. The rest of the file is still read.

`ValidationEngine` then checks the readings over a period of German calendar days. It never changes a value. Every reading gets a `ValidationResult` (`Ok`, `Warning`, `Rejected`) with the rule and a plain-language reason:

| Rule | Level | Outcome |
|------|-------|---------|
| Negative value | value | Rejected |
| Spike: value > 3× the median of the surrounding hour (±2 intervals) | value | Rejected |
| Duplicate interval (first value is kept) / outside the period | value | Rejected |
| Missing intervals: every absent interval is listed, one finding per contiguous gap | period | Warning |
| DST day with an interval count other than 92 / 100, e.g. a sender that ignored the clock change | period | Warning |

The spike check uses the median of the neighbours, so one outlier can't hide another next to it. It is skipped when the median is zero (PV at night), because a ratio to zero means nothing.

### Background import

```mermaid
sequenceDiagram
    participant C as Client
    participant E as ImportController
    participant Q as ImportChannel (bounded)
    participant B as ImportBackgroundService
    participant T as ImportJobTracker
    participant R as IMeasurementSeriesRepository
    C->>E: POST /api/import (file, marketLocationId)
    E->>T: MarkQueued
    E->>Q: TryEnqueue
    E-->>C: 202 Accepted + Location
    B->>Q: ReadAllAsync
    B->>B: parse → validate
    B->>R: FindEnergySeriesAsync (period + 14 lookback days)
    B->>B: record accepted values → GapFillingService
    B->>B: AnomalyDetector → DataQualityScorer
    B->>R: SaveChangesAsync (one transaction)
    B->>T: Processing → Completed (summary) / Failed
    C->>E: GET /api/import/{id}
    E-->>C: state + counts
```

- The upload endpoint only checks the request (file present and non-empty, valid MaLo-ID with check digit, max 10 MB), reads the file, and queues an `ImportJob`. It never parses on the request thread.
- `ImportChannel` wraps a **bounded** `Channel<ImportJob>` (capacity 100). When it is full, the endpoint answers `503` with `Retry-After: 30` instead of buffering file contents without limit.
- `ImportBackgroundService` reads jobs one at a time, so two files for the same market location can never race on the same intervals. It runs `CsvImportParser` → `ValidationEngine` → `GapFillingService` → `IAnomalyDetector` → `DataQualityScorer` and persists the result, then stores the counts and the quality score in `ImportJobTracker`. A job that throws is marked `Failed` and the loop goes on. Rejected rows don't fail a job; they show up in the counts.
- **Persistence**: per job, a DI scope gives a fresh `DbContext` behind `IMeasurementSeriesRepository` (unit of work). It loads the market location's energy series (OBIS `1-1:1.29.0` for consumption, `1-1:2.29.0` for generation). Only the values of the file's days, the 14 lookback days of the similar-day method, and the first value after the period (the closing interpolation anchor) are loaded. Accepted values are recorded and gaps are filled, all in memory. Then everything is saved in one transaction, so a job is stored completely or not at all.
- **A later delivery wins**: an accepted value overwrites what is stored for its interval, including an earlier substitute, whose trace is dropped. A **rejected** reading is not stored at all. A good value from an earlier delivery stays, and an interval without one becomes a gap.
- A market location without master data (Stammdaten) is refused: the job ends `Failed` with the reason. Master data normally arrives via market communication (UTILMD). For the quick start, `SeedSampleMasterData` (on in `appsettings.Development.json`) creates the sample MaLo `41373559241` with one meter location and its consumption series. It also creates `51238696781` (consumption) and `51238696799` (PV feed-in), the two market locations that [edifact-energy-parser](https://github.com/hanan-raza/edifact-energy-parser) forwards its sample MSCONS to, so that hand-over works out of the box.
- Job statuses live in memory; the imported values are in the database.

### Gap filling (Ersatzwertbildung)

`GapFillingService` runs the whole chain for a period of German calendar days: `GapDetector` → `LinearInterpolationFiller` → `SimilarDayFiller`. Each step gets what the previous one left `Unfilled`. Interpolation runs first because next to a short gap, the neighbouring values are the best evidence there is. The service logs how many values each method produced.

`GapDetector` scans a `MeasurementSeries` over a period (UTC instants or whole German calendar days) and returns each run of consecutive unusable intervals as a `Gap`. An interval is unusable if it has no value, if its value is in the set of intervals that validation rejected, or if its value is only `Estimated`. Each gap carries its **anchors**: the usable value just before and just after it. These anchors may lie outside the period (e.g. the last value of yesterday's import). Gaps are measured in UTC, so a gap across the repeated hour on the fall-back day has its real length.

`LinearInterpolationFiller` fills gaps of **at most 4 intervals (one hour)** that have an anchor on both sides:

```
value(k) = before + (after − before) · k / (n + 1)     k = 1…n, n = gap length
```

- Results are rounded to 5 decimals (the persisted scale), with midpoints rounded away from zero (kaufmännisches Runden).
- A rejected value is overwritten in place. A missing value is added. Both get status `Replaced`.
- Every filled value stores `replaced_by = LinearInterpolation` and both anchor values. A substituted value can therefore be recomputed by hand from the database row alone.
- Longer gaps and gaps at the edge of the data (only one anchor) are returned as `Unfilled`, for the similar-day method. Extrapolating from a single anchor would invent a trend.
- Values a sender delivers as already `Replaced` keep an empty trace, because this service can't know how they were derived.

`SimilarDayFiller` (Vergleichstagverfahren) fills what is left with the same local time slice of a recent similar day:

- Day types: workday (Mon–Fri), Saturday, Sunday. Candidates lie within the last **14 days**. The same weekday comes first (a Wednesday gap is filled from last Wednesday, then the one before), then the other days of the same type, most recent first.
- A candidate counts only if every interval of the slice holds a `Measured`, non-rejected value. A substitute is never derived from another substitute.
- Slices are matched by local wall-clock time. Both passes of the repeated hour on the fall-back day get the single hour of the source day. A spring-forward source day lacks 02:00–03:00, so it can't serve that slice. A gap crossing midnight is split per day, and each part gets its own source.
- Every filled value stores `replaced_by = SimilarDay` and `source_day`, the German calendar day it was copied from.
- **Fallback:** without a candidate, the values are set to `0` with status `Estimated` and `replaced_by = ZeroFallback`. Because `Estimated` counts as a gap, the next run replaces these placeholders as soon as a similar day exists, and they never anchor an interpolation. An estimate the sender delivered itself is kept rather than overwritten with zero.

### Anomaly detection and data quality

After gap filling, the import runs `AnomalyDetector` (`MeterDataService.Infrastructure`, ML.NET `Microsoft.ML.TimeSeries`) over the file's days. Each finding is stored as a `SeriesAnnotation` on the interval: `type` (`Spike` / `ChangePoint`) and `score` (detector confidence 0–1, i.e. 1 − p-value). The value itself is never changed: an anomaly is a hint for a person to check, not proof that the value is wrong. Re-importing a day replaces its annotations instead of piling up duplicates.

- **Spike** (`DetectIidSpike`, 99 % confidence): each value against a sliding one-day history of raw values. Yesterday's evening peak is still in the window when today's arrives, so the daily shape of a household isn't flagged.
- **Change point** (`DetectIidChangePoint`, 95 % confidence, 3-hour martingale window): a lasting level shift, e.g. a new consumer or a wrong transformer factor. It runs on the **difference to the same local time one week earlier**, not on the raw values. Within a few hours a raw load profile is all ramps, and every morning would count as a change. The week-over-week difference removes the daily and weekday shape. Comparison is by local wall-clock time, so the week after a clock change compares 18:00 with 18:00 rather than with 17:00. Change points need seven days of history; the import loads 14 anyway for the similar-day method.
- `Estimated` placeholders (zero fallbacks) are left out of the input: a data gap is not a load anomaly, and the quality score counts it already.
- Same input, same findings: fixed ML.NET seed, deterministic transforms.

The tuning comes from synthetic profiles: a 1.5× shift in a household profile is found within two intervals, and clean profiles raise about one false alarm per hundred days. See [ADR 0003](docs/adr/0003-anomaly-detection-on-week-over-week-differences.md).

`DataQualityScorer` (`MeterDataService.Application`) rates a series over whole German calendar days from 0 to 100. It uses only `decimal` arithmetic over counts, so the score is deterministic and can be recomputed by hand:

| Points | Factor |
|-------:|--------|
| 70 | share of the expected intervals (92 / 96 / 100 per day) with a `Measured` value |
| 20 | share of the non-metered intervals that got an algorithmic substitute (`Replaced`); placeholders and missing values earn nothing; full points if nothing needed filling |
| 10 | share of intervals the detector could inspect × (1 − anomalies per day / 4), never below 0 |

`DataQualityScore` returns the score (2 decimals, half away from zero) together with the counts it came from. The import summary carries `anomalies` and `qualityScore` for the imported days.

### Aggregation

`IAggregationRepository` returns hourly, daily and monthly totals of a market location's energy series over a period of German calendar days. Each `EnergyTotal` has the bucket `Start` / `End` (with the German offset of that instant), `EnergyKwh`, the number of `Intervals` summed and how many of them are `MeasuredIntervals`.

- The sums run in PostgreSQL (`sum` over `numeric`), so they are exact `decimal`s with no floating point on the way.
- Days and months are cut at local midnight with `date_trunc(…, 'Europe/Berlin')`. The fall-back day is one 25-hour bucket with 100 intervals, the spring-forward day a 23-hour bucket with 92. Local midnight on 1 October (22:00 UTC on 30 September) counts for October.
- Hours are cut in UTC, which is the same as local hours because German offsets are whole hours. This keeps the two passes of the repeated 02:00 hour apart: the fall-back day has 25 hourly totals, `02:00+02:00` and `02:00+01:00`.
- Buckets without values are omitted, so "no data" is not shown as zero consumption.

See [ADR 0002](docs/adr/0002-aggregation-in-sql-with-german-time-buckets.md).

### Metrics (OpenTelemetry)

`ImportMetrics` (`MeterDataService.Application`) publishes the import pipeline's throughput on the meter `MeterDataService.Import`, created through `IMeterFactory`:

| Instrument | Type | Unit | Tags | Meaning |
|------------|------|------|------|---------|
| `meterdata.import.values` | Counter | `{value}` | `meterdata.validation.outcome` = `accepted` / `rejected` | Readings read from imported files |
| `meterdata.import.duration` | Histogram | `s` | `meterdata.import.result` = `completed` / `refused` / `failed` | Time per import job, from dequeue to persisted result |
| `meterdata.import.queue.depth` | Observable gauge | `{job}` | – | Jobs waiting in the import channel, read at export time |

The API exports these together with the ASP.NET Core HTTP server metrics via OpenTelemetry (resource `service.name = meter-data-service`). In Development the console exporter prints every 10 seconds (`OpenTelemetry:ConsoleExporter`, `OpenTelemetry:ExportIntervalSeconds`); in production it would be swapped for an OTLP or Prometheus exporter without touching the instruments. A refused job (unknown market location) records a duration but no values, since nothing was stored.

### REST API

| Method | Path | Returns |
|--------|------|---------|
| `POST` | `/api/import` | `202` + `Location`: queues a CSV file (see [Background import](#background-import)) |
| `GET` | `/api/import/{id}` | State and counts of an import job |
| `GET` | `/api/market-locations?offset=&limit=` | Market locations ordered by MaLo-ID, pages of up to 500 |
| `GET` | `/api/market-locations/{maLoId}` | Master data: direction, billed OBIS code, meter locations with installed meter and series |
| `GET` | `/api/market-locations/{maLoId}/measurements?from=&to=&granularity=` | The energy series (Lastgang) as points |
| `GET` | `/api/market-locations/{maLoId}/consumption?from=&to=&granularity=` | Consumption report: total, totals per bucket, completeness |

- `from` and `to` are **German calendar days, both inclusive** (`2026-10-25`). A client never has to work out where a 23- or 25-hour day starts and ends in UTC.
- **Measurements** at `QuarterHour` (default) return each stored value with its `status` and, for a substitute this service computed, its `substitution` (method, anchor values or source day). So a single interval can be explained from the API alone. `Hour`, `Day` and `Month` return sums with `intervals` and `measuredIntervals`. Every `start` / `end` carries the German offset of that instant: on 25 October 2026 the series has `02:00+02:00` and `02:00+01:00`.
- **Consumption** sums per `Hour`, `Day` (default) or `Month`. It adds `expectedIntervals` (92 / 96 / 100 per day), `completenessPercent` and `measuredPercent`. A total built from 60 % substitutes looks the same as a measured one; the percentages show the difference. A bucket at the edge of the period covers only the requested days: a `Month` report from the 10th to the 20th holds those 11 days, not the whole month.
- Missing intervals are left out, never returned as `0`.
- Limits per request: 31 days of quarter hours (~3,000 points), 92 days of hours (a quarter), 3 years of days or months.
- Errors are RFC 9457 problem details: `400` names the parameter (malformed MaLo-ID or check digit, missing or reversed dates, unknown granularity, period too long), `404` for a valid but unknown MaLo-ID.
- The OpenAPI document (`/openapi/v1.json`) and the Scalar UI (`/scalar/v1`) are served in Development. Summaries, parameter and schema descriptions come from the XML comments of the controllers and the Application records (built-in .NET 10 OpenAPI generator, no Swashbuckle).

---

## Quick Start

```bash
docker compose up -d
dotnet tool restore
dotnet dotnet-ef database update --project src/MeterDataService.Infrastructure --startup-project src/MeterDataService.Api
dotnet run --project src/MeterDataService.Api
```

The development connection string (`ConnectionStrings:MeterData` in `appsettings.Development.json`) matches the credentials in `docker-compose.yml`.

Instead of the `dotnet-ef` step, `Database__MigrateOnStartup=true` makes the service apply pending migrations when it starts. It is off by default, so a production database is never changed by a deploy without someone deciding to; the energy-portal compose stack turns it on. The container image is built by `src/MeterDataService.Api/Dockerfile` with the repository root as context.

Import a CSV file (a household day with one spike at 18:30 and a missing 03:00 value) into the sample market location, which is seeded on start-up in Development:

```bash
curl -i -F "file=@docs/samples/household-one-day.csv" -F "marketLocationId=41373559241" \
  http://localhost:5227/api/import
# HTTP/1.1 202 Accepted
# Location: http://localhost:5227/api/import/0199b9a1-...

curl http://localhost:5227/api/import/0199b9a1-...
# {"jobId":"0199b9a1-...","marketLocationId":"41373559241","fileName":"household-one-day.csv","state":"Completed",
#  ...,"summary":{"rowsRead":95,"parseErrors":0,"accepted":94,"rejected":1,"missingIntervals":1,"findings":1,"substituted":2,
#  "anomalies":0,"qualityScore":98.54}}
```

The spike and the missing value are both interpolated, so the day is stored with 96 values: 94 `Measured`, 2 `Replaced`. Quality score: 70 × 94/96 + 20 (both gaps filled) + 10 (no anomalies) = 98.54.

Read it back:

```bash
curl "http://localhost:5227/api/market-locations/41373559241/measurements?from=2026-06-10&to=2026-06-10"
# {"marketLocationId":"41373559241","obisCode":"1-1:1.29.0","granularity":"QuarterHour",...,"points":[
#   {"start":"2026-06-10T00:00:00+02:00","end":"2026-06-10T00:15:00+02:00","energyKwh":0.062,"intervals":1,
#    "measuredIntervals":1,"status":"Measured","substitution":null}, ...
#   {"start":"2026-06-10T03:00:00+02:00",...,"status":"Replaced",
#    "substitution":{"method":"LinearInterpolation","anchorValueBefore":...,"anchorValueAfter":...,"sourceDay":null}}, ...]}

curl "http://localhost:5227/api/market-locations/41373559241/consumption?from=2026-06-10&to=2026-06-10"
# {...,"granularity":"Day","totalEnergyKwh":...,"intervals":96,"expectedIntervals":96,"measuredIntervals":94,
#  "completenessPercent":100.00,"measuredPercent":97.92,"totals":[...]}
```

Browse and try all endpoints at `http://localhost:5227/scalar/v1`. [`docs/meter-data-service.http`](docs/meter-data-service.http) has a happy-path and an error request for every endpoint, for VS / Rider / VS Code.

---

## Domain Glossary

| German | English | Explanation |
|--------|---------|-------------|
| Marktlokation (MaLo) | Market location | The billing point for energy delivery; identified by an 11-digit ID with check digit |
| Messlokation (MeLo) | Meter location | The physical measurement point; identified by a 33-character ID starting with the country code |
| Zähler | Meter | The physical device; replaced over time (Zählerwechsel) while the meter location stays |
| Zählerstand | Meter reading | Cumulative counter value at a point in time |
| OBIS-Kennzahl | OBIS code | Identifies the measured quantity, e.g. `1-1:1.29.0` for consumed energy per interval |
| Messwertstatus | Measurement status | Whether a value is measured, estimated or replaced (`Measured`, `Estimated`, `Replaced`) |
| Einspeisung / Ausspeisung | Generation / consumption | Energy direction of a market location |
| Lastgang | Load profile | Time-series of interval (15-min) consumption values |
| Ersatzwertbildung | Gap filling | Substituting missing or invalid readings with estimated values |
| Ersatzwert | Substitute value | A value produced by gap filling; stored with status `Replaced` and its derivation |
| Messlücke | Gap | Consecutive intervals without a usable value (missing or rejected) |
| Lineare Interpolation | Linear interpolation | Straight line between the values before and after a short gap |
| Vergleichstag(verfahren) | Similar day (method) | Fill a long gap with the same time slice of a recent day of the same type (workday, Saturday, Sunday) |
| Vorläufiger Wert | Estimated value | Placeholder without a usable reference; replaced once a better substitute is possible |
| Messstellenbetreiber (MSB) | Metering point operator | Responsible for meter hardware and data delivery |
| Standardlastprofil (SLP) | Standard load profile | Synthetic daily shape (H0 = household, G0 = general commerce) |
| Dynamisierung | Dynamization | Seasonal scaling of the H0 profile by day of year (more load in winter) |
| Bandlast | Base load | Constant load over the whole day |
| Plausibilisierung | Validation | Checking delivered values against plausibility rules before they are used |
| Stammdaten | Master data | Market locations, meter locations and their series; must exist before values can be imported |
| Korrekturlieferung | Corrected delivery | A later delivery of values for intervals already sent; it supersedes the stored values |
| Energiemenge | Energy quantity | Energy over a period in kWh; the sum of the interval values |
| Vollständigkeit | Completeness | Share of a period's intervals that have a stored value |
| Zeitumstellung | Clock change | Switch to/from summer time; makes a market day 23 or 25 hours long |
| Auffälligkeit | Anomaly | An interval a detector finds suspicious; stored as an annotation, the value stays untouched |
| Ausreißer | Spike | A single value far off the recent level |
| Strukturbruch | Change point | The level of a load profile shifts and stays there |
| Datenqualität | Data quality | How complete, metered and inconspicuous a series is over a period; scored 0–100 |

---

## Testing

```bash
dotnet test                                  # unit + integration tests
dotnet test --filter Category=Integration    # only the integration tests (PostgreSQL + HTTP)
```

Integration tests use [Testcontainers](https://dotnet.testcontainers.org/). They need a running Docker engine and no other setup: no `docker compose up`, no connection string. Each test class gets its own `postgres:17` container, and the real EF Core migrations are applied to it (`IntegrationTestBase` + `PostgreSqlFixture`). If Docker isn't available, the integration tests are **skipped** locally. With the `CI` environment variable set (GitHub Actions sets it), they **fail**, so a broken pipeline can't pass silently.

The build itself is a check too: warnings are errors (`latest-recommended` analyzers), and every public member under `src/` must have an XML doc comment (CS1591), since those comments also feed the OpenAPI document.

Coverage highlights:
- Domain invariants: MaLo check digit, MeLo format, meter exchange rules, 15-minute alignment
- Persistence model: column types (`numeric(18,5)`, `timestamptz`), unique keys, migrations in sync with the model — checked without a database
- Against real PostgreSQL: migrations apply to an empty database; a `MeasurementValue` round-trips with all 5 decimals and a UTC timestamp; the repeated local 02:00 hour on the fall-back day is stored as two distinct intervals
- DST transition correctness: 23-hour and 25-hour days. The synthetic generator yields 96 / 92 / 100 intervals for a normal / spring-forward / fall-back day for all three profiles. Dedicated suites (`Tests.Unit/Dst/`) run both transition days through the real import pipeline: the spring-forward day has 92 intervals and no gap for the skipped hour; four missing intervals before, across or after the jump are one gap of one real hour and are interpolated; nonexistent local times are parse errors and a 96-row file still imports. The fall-back day has 100 intervals; the repeated hour (local times or explicit offsets, in any order) gives two distinct intervals instead of duplicates; a real duplicate is rejected; a 96-row file gets its missing winter-time pass interpolated. See [docs/dst-handling.md](docs/dst-handling.md).
- Synthetic profiles: H0 annual energy matches the requested consumption, PV is zero at night and stays centred on solar noon across the clock change, gap and spike rates match the configured probabilities
- CSV import: offset and local timestamps, the repeated hour on the fall-back day (100 rows → 100 distinct UTC intervals), skipped spring local times, per-line errors, semicolon + decimal comma
- Validation: all rule types (negative, spike, duplicate, outside period, missing intervals, DST interval count). A known spike in a CSV is rejected, a gap gives the exact missing-interval count, a 96-row fall-back day is flagged. Every spike injected by the synthetic generator is rejected, with no false positives on clean household, commercial and PV series (incl. sunrise ramps).
- Background import: `ImportBackgroundService` against a fake (unbounded, completed) channel and an in-memory repository: a job is parsed, validated, gap-filled, saved once and completed with exact counts; the series is loaded with the 14 lookback days and the closing anchor; an unknown market location fails the job without saving; a delivered value supersedes an earlier substitute; a rejected reading leaves the stored value untouched; an empty file completes with a parse error instead of failing; a throwing job doesn't stop the jobs behind it; host shutdown stops the loop cleanly. The bounded channel refuses jobs when full.
- Series repository (PostgreSQL): only values in the requested range are loaded; recorded and substituted values are saved in one unit of work; the series matching the MaLo's direction is picked when a meter location has both a consumption and a feed-in series; an unknown MaLo gives `null`
- Import endpoint (in-memory `WebApplicationFactory` against PostgreSQL): `202` with `Location` and the job completes in the background; the README sample file yields the documented counts and is stored as 96 values with the spike and the gap interpolated; a MaLo without master data fails with a reason; `400` for an invalid MaLo-ID, an empty file or no file; `404` for an unknown job; `503` + `Retry-After` when the queue is full
- Rounding: `decimal` arithmetic, no floating-point for energy quantities
- Gap detection: missing and rejected intervals merge into one gap; edge gaps have no anchor on the open side; anchors just outside the period are used unless they were rejected; a complete 92-interval spring-forward day has no gaps; a gap over both passes of the repeated fall-back hour is 8 intervals long
- Linear interpolation: gaps of exactly 1, 2, 3 and 4 intervals are filled with the exact expected values; every filled value stores the algorithm and both anchors; a 5-interval gap and a gap without a closing anchor are left unfilled; a rejected spike is overwritten in place; midpoint rounding to 5 decimals; a gap across the fall-back hour is interpolated in real time
- Similar-day filling: a Wednesday gap is copied from last Wednesday (preferred over the more recent Tuesday), then from two weeks back, then from another workday; Saturday uses Saturday; weekend days, days beyond 14 days, rejected or substituted source values disqualify a candidate; no candidate → `0` + `Estimated`, but a sender's estimate is kept; a zero fallback is replaced on the next run; a gap across midnight gets one source per day; DST: both passes of the repeated hour are filled from a normal Sunday, the CET pass is picked when the fall-back day is the source, the spring-forward day is skipped for its missing hour
- Gap-filling orchestration: short gaps are interpolated even when a similar day exists, long and edge gaps go to the similar-day method, a complete day writes nothing; the similar-day trace (`source_day`) round-trips through PostgreSQL
- Aggregation (PostgreSQL): daily totals over the 25-hour fall-back day (100 intervals, `+02:00` → `+01:00`) and the 23-hour spring-forward day (92 intervals); 25 hourly totals on the fall-back day with both 02:00 passes apart; local midnight on the 1st counts for the new month; `0.33333 × 3 + 0.00001` sums to exactly `1`; other market locations, the other direction's series and values outside the period are excluded; substituted values are counted apart from measured ones; an unknown MaLo has no totals
- Read API (in-memory `WebApplicationFactory` against PostgreSQL): market location master data with the installed meter (not the removed one) and all series; stable, non-overlapping pages; the fall-back day as 100 quarter-hour points from `00:00+02:00` to `00:00+01:00` with status and substitution trace (interpolation anchors, similar-day source day), as 25 hourly points with both 02:00 passes, and as one 10 kWh day; an empty period gives no points instead of zeros; a consumption report over the fall-back weekend expects 196 intervals and reports 99.49 % completeness with one missing; monthly buckets start at local midnight; `400` for a bad check digit, missing / malformed / reversed dates, unknown granularity, `QuarterHour` consumption and too-long periods; `404` for an unknown MaLo
- Reporting rules (unit): expected intervals for a 23-, 24- and 25-hour day, March (2,972), October (2,980) and a whole year (35,040); percentages rounded half away from zero; period limits per granularity at the boundary
- OpenAPI: every endpoint is in `/openapi/v1.json` with a summary, a success and an error response; parameter and schema descriptions come from the XML comments; the Scalar page is served in Development
- Anomaly detection (ML.NET, unit): two injected spikes produce `Spike` annotations at exactly those intervals; a tripled base load and a 1.5× household load give a `ChangePoint` within two hours of the shift; no findings on clean commercial, constant or household series (daily shape not flagged); at most one finding in three clean weeks for five seeds; no change points across the week after the spring-forward day (local-time comparison); no change points without a week of history; zero-fallback placeholders and history days are not annotated; a second run gives identical annotations and replaces the first
- Data-quality score (unit): 100 for a complete metered day; a mixed day (metered, replaced, estimated, missing, anomalies) gives the hand-calculated 75.52; 92 / 100 expected intervals on DST days; anomaly points per day and never negative; empty day 0; values and annotations outside the period ignored; identical input (in any order) gives an identical score
- Metrics (unit, `FakeMeterFactory` + `MetricCollector`): importing 96 values increments `meterdata.import.values` by exactly 96 (accepted) and 0 (rejected); a rejected spike is counted apart; each job records a duration tagged `completed`, `refused` or `failed`; a refused job counts no values; the queue-depth gauge reports the waiting jobs. In the API host, an uploaded file is counted on the meter that OpenTelemetry exports.
- Annotations (unit + PostgreSQL): score range and scale guarded; clearing removes only the half-open range; annotations in range are loaded with the series and replaced findings are deleted on save; the import summary carries anomalies and quality score
- Series lookup (unit): `Record` and `Substitute` find values by interval through an index that catches up with values added later or loaded straight into the backing list (as EF Core does); the first of duplicate values wins, as before

### Benchmarks

```bash
dotnet run -c Release --project benchmarks/MeterDataService.Benchmarks -- --filter '*'
```

One deterministic household week (672 intervals, with short and long gaps and a spike) is imported against an in-memory repository holding the 14 lookback days. Measured: each step on its own, the core pipeline (parse → validate → gap fill → repository), and the real `ImportBackgroundService` including ML.NET. The setup checks the import counts before measuring. The first run found `MeasurementSeries.Record` doing a linear search per value (quadratic per import); an interval index made the pipeline 2.4× faster (6.2 → 2.6 ms). Numbers and analysis are in [docs/benchmarks.md](docs/benchmarks.md).

---

## Design Decisions

See `docs/adr/` for Architecture Decision Records, and [docs/dst-handling.md](docs/dst-handling.md) for how 23- and 25-hour days are handled from CSV import to API output (UTC instants as keys, German calendar days as periods). [docs/benchmarks.md](docs/benchmarks.md) records the import benchmark baseline and why `MeasurementSeries` keeps an interval index next to its value list.

- [ADR 0001 — Persistence model for interval meter data](docs/adr/0001-persistence-model-for-interval-data.md): `decimal(18,5)`, UTC `timestamptz`, UUIDv7 keys, 1:n MaLo–MeLo simplification
- [ADR 0002 — Aggregation in SQL with German-time buckets](docs/adr/0002-aggregation-in-sql-with-german-time-buckets.md): exact `numeric` sums in PostgreSQL, days/months cut in `Europe/Berlin`, hours in UTC so the repeated hour stays two buckets
- [ADR 0003 — Anomaly detection on week-over-week differences](docs/adr/0003-anomaly-detection-on-week-over-week-differences.md): IID spike on raw values, IID change point on the difference to the same local time a week earlier; findings as annotations, values untouched
- [ADR 0004 — PostgreSQL over SQL Server](docs/adr/0004-postgresql-over-sqlserver.md): `date_trunc` with IANA zone names, `timestamptz` as a pure UTC instant, UUIDv7 keys in index order, a light Testcontainers image
- [ADR 0005 — Import via a bounded `Channel<T>` and one `BackgroundService`](docs/adr/0005-channel-background-service.md): `202` + polling, `503 Retry-After` when full, one reader for per-location ordering; not durable and single-instance by design, with the path to a broker

---

## Roadmap / Next Steps

- Authentication and per-tenant access to market locations
- Treat public holidays (bundeseinheitlich and per federal state) as Sundays in similar-day selection
- MSCONS import from `edifact-energy-parser` (cross-project)
- Move ML.NET anomaly detection to its own queue after the import commits, for high-volume bulk loads (it is ~75 % of the import time, see [docs/benchmarks.md](docs/benchmarks.md))
- Prometheus/Grafana dashboard for the OpenTelemetry metrics
- Durable import queue (broker partitioned by MaLo-ID or a job table) to survive restarts and run several instances (see [ADR 0005](docs/adr/0005-channel-background-service.md))

---

## Kurzfassung auf Deutsch

Dieser Dienst implementiert die Kernfunktionen eines Messdatenmanagement-Systems (MDM) für den deutschen Energiemarkt. Rohdaten aus 15-Minuten-Intervallzählungen werden über eine CSV-Importpipeline eingelesen, gegen Plausibilitätsregeln geprüft und mit Statusinformationen (gemessen, geschätzt, ersetzt) versehen. Fehlende Werte werden durch Ersatzwertbildung aufgefüllt — kurze Lücken durch lineare Interpolation, längere durch das Vergleichstagverfahren (gleicher Tagestyp der letzten 14 Tage) —, wobei Verfahren, Stützwerte bzw. Vergleichstag je Wert gespeichert werden und jede Ersetzung damit vollständig rückverfolgbar ist. Bei jedem Import markiert eine ML.NET-basierte Anomalieerkennung Ausreißer und Strukturbrüche im Lastgang als Vermerke, ohne die Werte zu verändern, und ein nachvollziehbarer Datenqualitäts-Score (0–100) bewertet die importierten Tage. Importe laufen über eine begrenzte `Channel<T>`-Warteschlange im Hintergrund, werden samt Ersatzwerten in einer Transaktion gespeichert (eine spätere Lieferung ersetzt frühere Werte) und als OpenTelemetry-Metriken (Durchsatz, Dauer, Warteschlangenlänge) überwacht. Aggregierte Verbrauchswerte (stündlich, täglich, monatlich) pro Marktlokation werden exakt als `numeric`-Summen in PostgreSQL berechnet, mit Tages- und Monatsgrenzen in deutscher Zeit. Eine dokumentierte REST-API (OpenAPI, Scalar) liefert Stammdaten, den Lastgang mit Status und Ersatzwert-Herkunft je Intervall sowie Verbrauchsberichte mit Vollständigkeitsgrad. Zeitzonenkorrektheit für die Mitteleuropäische Zeitzone (MEZ/MESZ) — insbesondere die 23- und 25-Stunden-Tage — wird durch dedizierte Tests abgesichert.
