using RideShare.Domain.Enums;

namespace RideShare.Application.Helpers;

public static class PaymentMethodHelper
{
    public static bool IsValidPaymentMethod(string? value) =>
        TryParsePaymentMethod(value, out _);

    public static bool TryParsePaymentMethod(string? value, out EPaymentMethod parsed) =>
        EnumParsingHelper.TryParseNamed(value, out parsed);

    public static IReadOnlyList<EPaymentMethod> ParseMethods(IEnumerable<string>? values)
    {
        if (values == null)
        {
            return Array.Empty<EPaymentMethod>();
        }

        var result = new List<EPaymentMethod>(2);
        foreach (var raw in values)
        {
            if (TryParsePaymentMethod(raw, out var parsed) && !result.Contains(parsed))
            {
                result.Add(parsed);
            }
        }

        return result;
    }

    public static List<string> ToMethodNames(bool acceptsCash, bool acceptsBankTransfer)
    {
        var result = new List<string>(2);
        if (acceptsCash)
        {
            result.Add(nameof(EPaymentMethod.Cash));
        }

        if (acceptsBankTransfer)
        {
            result.Add(nameof(EPaymentMethod.BankTransfer));
        }

        return result;
    }
}