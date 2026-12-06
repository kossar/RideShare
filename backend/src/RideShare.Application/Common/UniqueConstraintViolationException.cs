namespace RideShare.Application.Common;

public sealed class UniqueConstraintViolationException : Exception
{
    public string? ConstraintName { get; }

    public UniqueConstraintViolationException(string? constraintName, Exception innerException)
        : base("A database unique constraint violation occurred.", innerException)
    {
        ConstraintName = constraintName;
    }
}