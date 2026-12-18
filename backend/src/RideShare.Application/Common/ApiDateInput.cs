using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RideShare.Application.Common;

[TypeConverter(typeof(ApiDateInputTypeConverter))]
[JsonConverter(typeof(ApiDateInputJsonConverter))]
public readonly partial record struct ApiDateInput
{
    private const string InvalidFormatMessage =
        "Date/time value must be either 'yyyy-MM-dd' or an ISO-8601 timestamp with an explicit UTC offset (e.g. 'Z' or '+02:00').";

    private readonly bool? _isWholeDayOverride;

    public ApiDateInput(DateTimeOffset value, bool isDateOnly = false, bool isUnspecified = false)
        : this(value, isDateOnly, isUnspecified, isWholeDayOverride: null)
    {
    }

    private ApiDateInput(DateTimeOffset value, bool isDateOnly, bool isUnspecified, bool? isWholeDayOverride)
    {
        Value = value;
        IsDateOnly = isDateOnly;
        IsUnspecified = isUnspecified;
        _isWholeDayOverride = isWholeDayOverride;
    }

    public DateTimeOffset Value { get; }
    public bool IsDateOnly { get; }
    public bool IsUnspecified { get; }
    public bool IsWholeDay => _isWholeDayOverride ?? IsWholeDayToDate(Value, IsDateOnly);
    public DateTime UtcDateTime => Value.UtcDateTime;

    public static ApiDateInput FromExactUtc(DateTime utcDateTime) =>
        FromResolvedUtc(utcDateTime, isWholeDay: false);

    public static ApiDateInput FromResolvedUtc(DateTime utcDateTime, bool isWholeDay) =>
        new(
            new DateTimeOffset(DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc), TimeSpan.Zero),
            isDateOnly: isWholeDay,
            isUnspecified: false,
            isWholeDayOverride: isWholeDay);

    public static implicit operator ApiDateInput(DateTimeOffset value) => new(value, isDateOnly: false);

    public static implicit operator ApiDateInput(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => new ApiDateInput(new DateTimeOffset(value, TimeSpan.Zero)),
            DateTimeKind.Local => new ApiDateInput(new DateTimeOffset(value)),
            _ => new ApiDateInput(
                new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc), TimeSpan.Zero),
                isDateOnly: false,
                isUnspecified: true)
        };
    }

    public static bool TryParse(string? raw, out ApiDateInput result, out string? error)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            result = default;
            error = InvalidFormatMessage;
            return false;
        }

        var trimmed = raw.Trim();

        if (DateOnlyPattern().IsMatch(trimmed)
            && DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateOnly))
        {
            var utcMidnight = dateOnly.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            result = new ApiDateInput(new DateTimeOffset(utcMidnight, TimeSpan.Zero), isDateOnly: true);
            error = null;
            return true;
        }

        if (OffsetTimestampSuffixPattern().IsMatch(trimmed)
            && DateTimeOffset.TryParse(
                trimmed,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var dto))
        {
            result = new ApiDateInput(dto, isDateOnly: false);
            error = null;
            return true;
        }

        result = default;
        error = InvalidFormatMessage;
        return false;
    }

    public static bool IsWholeDayToDate(DateTimeOffset toDate, bool isDateOnly) =>
        isDateOnly || toDate.TimeOfDay == TimeSpan.Zero;

    public static (DateTime EndBoundary, bool IsExclusive) GetToDateBound(ApiDateInput toDate) =>
        GetToDateBoundFromUtc(toDate.UtcDateTime, toDate.IsWholeDay);

    public static (DateTime EndBoundary, bool IsExclusive) GetToDateBound(DateTimeOffset toDate, bool isDateOnly = false) =>
        GetToDateBoundFromUtc(toDate.UtcDateTime, IsWholeDayToDate(toDate, isDateOnly));

    public static (DateTime EndBoundary, bool IsExclusive) GetToDateBoundFromUtc(DateTime toDateUtc, bool isWholeDay)
    {
        var utc = DateTime.SpecifyKind(toDateUtc, DateTimeKind.Utc);
        if (isWholeDay)
        {
            if (utc.Date >= DateTime.MaxValue.Date)
            {
                return (DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc), false);
            }

            return (utc.AddDays(1), true);
        }

        return (utc, false);
    }

    public static bool IsValidUtcInstant(DateTime value)
    {
        if (value == default || value.Kind == DateTimeKind.Unspecified || value == DateTime.MinValue || value == DateTime.MaxValue)
        {
            return false;
        }

        try
        {
            var utc = value.ToUniversalTime();
            return utc != default && utc > DateTime.MinValue && utc < DateTime.MaxValue;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex DateOnlyPattern();

    [GeneratedRegex(@"T.*([Zz]|[+-](?:[01]\d|2[0-3]):?[0-5]\d)$", RegexOptions.CultureInvariant)]
    private static partial Regex OffsetTimestampSuffixPattern();
}

public sealed class ApiDateInputJsonConverter : JsonConverter<ApiDateInput>
{
    public override ApiDateInput Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Date/time value must be a JSON string.");
        }

        var raw = reader.GetString();
        if (!ApiDateInput.TryParse(raw, out var parsed, out var error))
        {
            throw new JsonException(error);
        }

        return parsed;
    }

    public override void Write(Utf8JsonWriter writer, ApiDateInput value, JsonSerializerOptions options)
    {
        if (value.IsDateOnly)
        {
            writer.WriteStringValue(value.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            return;
        }

        writer.WriteStringValue(value.Value.ToString("O", CultureInfo.InvariantCulture));
    }
}

public sealed class ApiDateInputTypeConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value)
    {
        if (value is string raw)
        {
            if (ApiDateInput.TryParse(raw, out var parsed, out var error))
            {
                return parsed;
            }

            throw new FormatException(error);
        }

        return base.ConvertFrom(context, culture, value);
    }

    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType) =>
        destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType)
    {
        if (destinationType == typeof(string) && value is ApiDateInput input)
        {
            return input.IsDateOnly
                ? input.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : input.Value.ToString("O", CultureInfo.InvariantCulture);
        }

        return base.ConvertTo(context, culture, value, destinationType);
    }
}