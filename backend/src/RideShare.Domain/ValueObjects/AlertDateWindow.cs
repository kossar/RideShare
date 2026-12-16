namespace RideShare.Domain.ValueObjects;

/// <summary>
/// Immutable date window for saved alerts enforcing ordered bounds and tying whole-day end semantics to a present ToDate.
/// </summary>
public sealed record AlertDateWindow
{
    public static readonly AlertDateWindow Unbounded = new(null, null, false);

    public DateTime? FromDate { get; }
    public DateTime? ToDate { get; }
    public bool IsToDateWholeDay { get; }

    private AlertDateWindow(DateTime? fromDate, DateTime? toDate, bool isToDateWholeDay)
    {
        FromDate = fromDate;
        ToDate = toDate;
        IsToDateWholeDay = isToDateWholeDay;
    }

    public static AlertDateWindow Create(DateTime? fromDate, DateTime? toDate, bool isToDateWholeDay = false)
    {
        DateTime? normalizedFrom = fromDate.HasValue
            ? DateTime.SpecifyKind(fromDate.Value, DateTimeKind.Utc)
            : null;
        DateTime? normalizedTo = toDate.HasValue
            ? DateTime.SpecifyKind(toDate.Value, DateTimeKind.Utc)
            : null;

        if (!normalizedTo.HasValue && isToDateWholeDay)
        {
            throw new ArgumentException(
                "IsToDateWholeDay cannot be true when ToDate is null.",
                nameof(isToDateWholeDay));
        }

        if (normalizedFrom.HasValue && normalizedTo.HasValue)
        {
            if (isToDateWholeDay)
            {
                var maxDateFloor = DateTime.SpecifyKind(DateTime.MaxValue.Date, DateTimeKind.Utc);
                var exclusiveEnd = normalizedTo.Value >= maxDateFloor
                    ? DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc)
                    : normalizedTo.Value.AddDays(1);
                var isValid = normalizedTo.Value >= maxDateFloor
                    ? normalizedFrom.Value <= exclusiveEnd
                    : normalizedFrom.Value < exclusiveEnd;
                if (!isValid)
                {
                    throw new ArgumentException(
                        "FromDate must be less than or equal to ToDate.",
                        nameof(fromDate));
                }
            }
            else if (normalizedFrom.Value > normalizedTo.Value)
            {
                throw new ArgumentException(
                    "FromDate must be less than or equal to ToDate.",
                    nameof(fromDate));
            }
        }

        if (!normalizedFrom.HasValue && !normalizedTo.HasValue)
        {
            return Unbounded;
        }

        return new AlertDateWindow(normalizedFrom, normalizedTo, isToDateWholeDay);
    }

    public static AlertDateWindow FromPersisted(DateTime? fromDate, DateTime? toDate, bool isToDateWholeDay)
    {
        if (!fromDate.HasValue && !toDate.HasValue)
        {
            return Unbounded;
        }

        var normalizedFrom = fromDate.HasValue ? DateTime.SpecifyKind(fromDate.Value, DateTimeKind.Utc) : (DateTime?)null;
        var normalizedTo = toDate.HasValue ? DateTime.SpecifyKind(toDate.Value, DateTimeKind.Utc) : (DateTime?)null;
        var normalizedWholeDay = normalizedTo.HasValue && isToDateWholeDay;
        if (normalizedFrom.HasValue && normalizedTo.HasValue && !normalizedWholeDay && normalizedFrom.Value > normalizedTo.Value)
        {
            normalizedTo = normalizedFrom;
        }

        return new AlertDateWindow(normalizedFrom, normalizedTo, normalizedWholeDay);
    }
}