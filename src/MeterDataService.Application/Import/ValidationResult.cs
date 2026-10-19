namespace MeterDataService.Application.Import;

/// <summary>Severity of a plausibility check (Plausibilisierung).</summary>
public enum ValidationOutcome
{
    /// <summary>Value passed every check.</summary>
    Ok = 0,

    /// <summary>Value or period is usable but needs attention, e.g. missing intervals.</summary>
    Warning = 1,

    /// <summary>Value is implausible and must not be used; it becomes a candidate for gap filling.</summary>
    Rejected = 2,
}

/// <summary>Plausibility rule that produced a result.</summary>
public enum ValidationRule
{
    /// <summary>Value: the interval lies outside the import period. Rejected.</summary>
    OutsidePeriod = 1,

    /// <summary>Value: the interval was already delivered in the same file; the first value is kept. Rejected.</summary>
    DuplicateInterval = 2,

    /// <summary>Value: negative energy, which a single-direction register cannot measure. Rejected.</summary>
    NegativeValue = 3,

    /// <summary>Value: more than the spike factor times the median of the surrounding hour. Rejected.</summary>
    Spike = 4,

    /// <summary>Period: a run of intervals without any reading. Warning.</summary>
    MissingInterval = 5,

    /// <summary>Period: a clock-change day without 92 or 100 intervals. Warning.</summary>
    DstIntervalCount = 6,
}

/// <summary>Result of validating a single value; <see cref="Reason"/> says why, in plain language.</summary>
public sealed record ValidationResult(ValidationOutcome Outcome, ValidationRule? Rule, string? Reason)
{
    /// <summary>The shared result of a value that passed every check.</summary>
    public static ValidationResult Ok { get; } = new(ValidationOutcome.Ok, null, null);

    /// <summary>A value rejected by <paramref name="rule"/>.</summary>
    public static ValidationResult Rejected(ValidationRule rule, string reason) => new(ValidationOutcome.Rejected, rule, reason);
}

/// <summary>An imported reading together with its validation result.</summary>
/// <param name="Reading">The reading as parsed.</param>
/// <param name="Result">Outcome of the per-value checks.</param>
public sealed record ValidatedReading(ImportedReading Reading, ValidationResult Result);

/// <summary>Finding about the period rather than a single value, e.g. a gap or a wrong interval count on a DST day.</summary>
/// <param name="Rule">Plausibility rule that produced the finding.</param>
/// <param name="Outcome">Severity of the finding.</param>
/// <param name="From">Inclusive start of the affected range, in UTC.</param>
/// <param name="To">Exclusive end of the affected range, in UTC.</param>
/// <param name="Reason">What is wrong, in plain language.</param>
public sealed record ValidationFinding(
    ValidationRule Rule, ValidationOutcome Outcome, DateTimeOffset From, DateTimeOffset To, string Reason);

/// <param name="Values">One entry per input reading, in input order.</param>
/// <param name="MissingIntervals">UTC starts of all intervals in the period without any reading.</param>
/// <param name="Findings">Period-level findings.</param>
public sealed record ValidationReport(
    IReadOnlyList<ValidatedReading> Values,
    IReadOnlyList<DateTimeOffset> MissingIntervals,
    IReadOnlyList<ValidationFinding> Findings);
