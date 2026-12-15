namespace RideShare.Application.Common;

[AttributeUsage(AttributeTargets.Property)]
public sealed class QueryParamNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}