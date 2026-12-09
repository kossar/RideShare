namespace RideShare.Application.Common;

/// <summary>
/// Documents the allowed string enum values for a DTO property or action parameter in OpenAPI schemas.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class OpenApiStringEnumAttribute : Attribute
{
    public IReadOnlyList<string> Values { get; }

    public OpenApiStringEnumAttribute(params string[] values)
    {
        Values = values;
    }

    public OpenApiStringEnumAttribute(Type enumType)
    {
        if (!enumType.IsEnum)
        {
            throw new ArgumentException($"Type '{enumType.FullName}' must be an enum.", nameof(enumType));
        }

        Values = Enum.GetNames(enumType);
    }
}