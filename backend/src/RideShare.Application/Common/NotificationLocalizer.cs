using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace RideShare.Application.Common;

public enum NotificationContentKey
{
    AlertMatchedOffer,
    AlertMatchedNeed,
    OfferReceived,
    RequestReceived,
    MatchAccepted,
    MatchDeclined,
    MatchCancelled,
    NoShowReported,
    NoShowDisputed,
    NoShowDismissed,
    NoShowCooldownWarning,
    LateCancellationCooldownWarning,
    ChatMessageReceived,
    RideOfferExpired,
    RideRequestExpired,
    ReviewReminder,
    MatchCancelledByCascade,
    RideDetailsUpdated,
    InstantBookDriverConfirmed,
    DepartureReminder,
    PendingMatchTriageReminder,
    SeatRequestUpdated,
    RideCheckInUpdated,
    CounterpartReviewSubmitted,
    WaitlistSeatOpened
}

public sealed record NotificationTemplate(
    NotificationContentKey Key,
    IReadOnlyDictionary<string, string> Params)
{
    public string TemplateKey => Key switch
    {
        NotificationContentKey.AlertMatchedOffer => "notification.alertMatchedOffer",
        NotificationContentKey.AlertMatchedNeed => "notification.alertMatchedNeed",
        NotificationContentKey.OfferReceived => "notification.offerReceived",
        NotificationContentKey.RequestReceived => "notification.requestReceived",
        NotificationContentKey.MatchAccepted => "notification.matchAccepted",
        NotificationContentKey.MatchDeclined => "notification.matchDeclined",
        NotificationContentKey.MatchCancelled => "notification.matchCancelled",
        NotificationContentKey.NoShowReported => "notification.noShowReported",
        NotificationContentKey.NoShowDisputed => "notification.noShowDisputed",
        NotificationContentKey.NoShowDismissed => "notification.noShowDismissed",
        NotificationContentKey.NoShowCooldownWarning => "notification.noShowCooldownWarning",
        NotificationContentKey.LateCancellationCooldownWarning => "notification.lateCancellationCooldownWarning",
        NotificationContentKey.ChatMessageReceived => "notification.chatMessageReceived",
        NotificationContentKey.RideOfferExpired => "notification.rideOfferExpired",
        NotificationContentKey.RideRequestExpired => "notification.rideRequestExpired",
        NotificationContentKey.ReviewReminder => "notification.reviewReminder",
        NotificationContentKey.MatchCancelledByCascade => "notification.matchCancelledByCascade",
        NotificationContentKey.RideDetailsUpdated => "notification.rideDetailsUpdated",
        NotificationContentKey.InstantBookDriverConfirmed => "notification.instantBookDriverConfirmed",
        NotificationContentKey.DepartureReminder => "notification.departureReminder",
        NotificationContentKey.PendingMatchTriageReminder => "notification.pendingMatchTriageReminder",
        NotificationContentKey.SeatRequestUpdated => "notification.seatRequestUpdated",
        NotificationContentKey.RideCheckInUpdated => "notification.rideCheckInUpdated",
        NotificationContentKey.CounterpartReviewSubmitted => "notification.counterpartReviewSubmitted",
        NotificationContentKey.WaitlistSeatOpened => "notification.waitlistSeatOpened",
        _ => "notification.generic"
    };

    public const int MaxSerializedParamsLength = 2048;

    private static readonly JsonSerializerOptions ParamsJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string? SerializeParams(
        IReadOnlyDictionary<string, string>? parameters,
        int maxLength = MaxSerializedParamsLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 2);

        if (parameters is not { Count: > 0 })
        {
            return null;
        }

        var serialized = JsonSerializer.Serialize(parameters, ParamsJsonOptions);
        if (serialized.Length <= maxLength)
        {
            return serialized;
        }

        var bounded = new Dictionary<string, string>(parameters.Count, StringComparer.Ordinal);
        foreach (var (key, value) in parameters)
        {
            bounded[key] = value ?? string.Empty;
        }

        while (serialized.Length > maxLength && bounded.Count > 0)
        {
            string? longestKey = null;
            var longestValueLength = 0;
            foreach (var (key, value) in bounded)
            {
                if (value.Length > longestValueLength)
                {
                    longestKey = key;
                    longestValueLength = value.Length;
                }
            }

            if (longestKey != null)
            {
                var currentValue = bounded[longestKey];
                bounded[longestKey] = string.Empty;
                var withEmpty = JsonSerializer.Serialize(bounded, ParamsJsonOptions);
                if (withEmpty.Length > maxLength)
                {
                    serialized = withEmpty;
                    continue;
                }

                var low = 0;
                var high = currentValue.Length - 1;
                var bestLength = 0;
                var bestSerialized = withEmpty;

                while (low <= high)
                {
                    var mid = low + ((high - low) / 2);
                    var safeMid = AdjustForSurrogateBoundary(currentValue, mid);
                    bounded[longestKey] = currentValue[..safeMid];
                    var candidate = JsonSerializer.Serialize(bounded, ParamsJsonOptions);
                    if (candidate.Length <= maxLength)
                    {
                        bestLength = safeMid;
                        bestSerialized = candidate;
                        low = mid + 1;
                    }
                    else
                    {
                        high = mid - 1;
                    }
                }

                bounded[longestKey] = currentValue[..bestLength];
                return bestSerialized;
            }

            var keyToRemove = bounded.Keys
                .OrderByDescending(k => k.Length)
                .ThenByDescending(k => k, StringComparer.Ordinal)
                .First();
            bounded.Remove(keyToRemove);
            if (bounded.Count == 0)
            {
                return null;
            }

            serialized = JsonSerializer.Serialize(bounded, ParamsJsonOptions);
        }

        return bounded.Count > 0 && serialized.Length <= maxLength ? serialized : null;
    }

    private static int AdjustForSurrogateBoundary(string value, int length)
    {
        if (length > 0 && length < value.Length && char.IsHighSurrogate(value[length - 1]))
        {
            return length - 1;
        }

        return length;
    }

    public static Dictionary<string, string>? DeserializeParams(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed record LocalizedNotificationText(
    string Title,
    string Body,
    string TemplateKey,
    IReadOnlyDictionary<string, string> TemplateParams);

public static class NotificationLocalizer
{
    public static LocalizedNotificationText Render(NotificationTemplate template, string? locale)
    {
        var effectiveLocale = SupportedLocales.ResolveEffectiveLocale(locale);
        var p = template.Params;

        var (title, body) = template.Key switch
        {
            NotificationContentKey.AlertMatchedOffer => RenderAlertMatched(p, effectiveLocale, isOffer: true),
            NotificationContentKey.AlertMatchedNeed => RenderAlertMatched(p, effectiveLocale, isOffer: false),
            NotificationContentKey.OfferReceived => effectiveLocale switch
            {
                SupportedLocales.Estonian => ("Uus sõidupakkumine", "Juht esitas sõidupakkumise sinu sõidusoovile."),
                SupportedLocales.Ukrainian => ("Нова пропозиція поїздки", "Водій надіслав пропозицію поїздки на ваш запит."),
                SupportedLocales.Russian => ("Новое предложение поездки", "Водитель отправил предложение поездки на ваш запрос."),
                _ => ("New ride offer received", "A driver submitted a ride offer for your ride need.")
            },
            NotificationContentKey.RequestReceived => effectiveLocale switch
            {
                SupportedLocales.Estonian => ("Uus kohasoov", "Reisija küsis kohta sinu sõidupakkumisel."),
                SupportedLocales.Ukrainian => ("Новий запит на місце", "Пасажир подав запит на місце у вашій поїздці."),
                SupportedLocales.Russian => ("Новый запрос на место", "Пассажир запросил место в вашей поездке."),
                _ => ("New seat request received", "A passenger requested a seat on your ride offer.")
            },
            NotificationContentKey.MatchAccepted => effectiveLocale switch
            {
                SupportedLocales.Estonian => ("Sõidupäring kinnitatud", "Sinu sõidusoov või pakkumine võeti vastu."),
                SupportedLocales.Ukrainian => ("Запит на поїздку підтверджено", "Ваш запит або пропозицію поїздки прийнято."),
                SupportedLocales.Russian => ("Запрос на поездку подтверждён", "Ваш запрос или предложение поездки приняты."),
                _ => ("Ride match accepted", "Your ride request or offer was accepted.")
            },
            NotificationContentKey.MatchDeclined => effectiveLocale switch
            {
                SupportedLocales.Estonian => ("Sõidupäring tagasi lükatud", "Sinu sõidusoov või pakkumine lükati tagasi."),
                SupportedLocales.Ukrainian => ("Запит на поїздку відхилено", "Ваш запит або пропозицію поїздки відхилено."),
                SupportedLocales.Russian => ("Запрос на поездку отклонён", "Ваш запрос или предложение поездки отклонены."),
                _ => ("Ride match declined", "Your ride request or offer was declined.")
            },
            NotificationContentKey.MatchCancelled => RenderMatchCancelled(p, effectiveLocale),
            NotificationContentKey.NoShowReported => RenderNoShowReported(p, effectiveLocale),
            NotificationContentKey.NoShowDisputed => RenderNoShowDisputed(p, effectiveLocale),
            NotificationContentKey.NoShowDismissed => RenderNoShowDismissed(p, effectiveLocale),
            NotificationContentKey.NoShowCooldownWarning => RenderNoShowCooldownWarning(p, effectiveLocale),
            NotificationContentKey.LateCancellationCooldownWarning => RenderLateCancellationCooldownWarning(p, effectiveLocale),
            NotificationContentKey.ChatMessageReceived => RenderChatMessage(p, effectiveLocale),
            NotificationContentKey.RideOfferExpired => RenderRideExpired(p, effectiveLocale, isOffer: true),
            NotificationContentKey.RideRequestExpired => RenderRideExpired(p, effectiveLocale, isOffer: false),
            NotificationContentKey.ReviewReminder => RenderReviewReminder(p, effectiveLocale),
            NotificationContentKey.MatchCancelledByCascade => RenderCascadeCancelled(p, effectiveLocale),
            NotificationContentKey.RideDetailsUpdated => RenderRideDetailsUpdated(p, effectiveLocale),
            NotificationContentKey.InstantBookDriverConfirmed => effectiveLocale switch
            {
                SupportedLocales.Estonian => ("Kiirbroneering kinnitatud", "Reisija broneeris automaatselt koha sinu sõidupakkumisel."),
                SupportedLocales.Ukrainian => ("Миттєве бронювання підтверджено", "Пасажир автоматично забронював місце у вашій поїздці."),
                SupportedLocales.Russian => ("Мгновенное бронирование подтверждено", "Пассажир автоматически забронировал место в вашей поездке."),
                _ => ("Instant booking confirmed", "A passenger instantly booked a seat on your ride offer.")
            },
            NotificationContentKey.DepartureReminder => RenderDepartureReminder(p, effectiveLocale),
            NotificationContentKey.PendingMatchTriageReminder => RenderPendingMatchTriageReminder(p, effectiveLocale),
            NotificationContentKey.SeatRequestUpdated => effectiveLocale switch
            {
                SupportedLocales.Estonian => ("Kohasoovi muudeti", "Reisija uuendas oma ootel kohasoovi sinu sõidupakkumisel."),
                SupportedLocales.Ukrainian => ("Запит на місце оновлено", "Пасажир оновив свій активний запит на місце у вашій поїздці."),
                SupportedLocales.Russian => ("Запрос на место обновлён", "Пассажир обновил свой ожидающий запрос на место в вашей поездке."),
                _ => ("Seat request updated", "A passenger updated their pending seat request on your ride offer.")
            },
            NotificationContentKey.RideCheckInUpdated => RenderRideCheckInUpdated(p, effectiveLocale),
            NotificationContentKey.CounterpartReviewSubmitted => RenderCounterpartReviewSubmitted(p, effectiveLocale),
            NotificationContentKey.WaitlistSeatOpened => RenderWaitlistSeatOpened(p, effectiveLocale),
            _ => (string.Empty, string.Empty)
        };

        return new LocalizedNotificationText(title, body, template.TemplateKey, template.Params);
    }

    private static (string Title, string Body) RenderAlertMatched(
        IReadOnlyDictionary<string, string> p,
        string locale,
        bool isOffer)
    {
        var origin = p.GetValueOrDefault("originCity") ?? string.Empty;
        var dest = p.GetValueOrDefault("destinationCity") ?? string.Empty;
        var routeLabel = $"{origin} → {dest}";

        var culture = SupportedLocales.GetCultureInfo(locale);
        var formattedDate = FormatDisplayDateTime(p.GetValueOrDefault("startAtUtc"), locale);

        var formattedPrice = string.Empty;
        if (p.TryGetValue("price", out var rawPrice)
            && decimal.TryParse(rawPrice, NumberStyles.Number, CultureInfo.InvariantCulture, out var price))
        {
            formattedPrice = FormatEuroPrice(price, culture, locale);
        }

        var count = 0;
        if (p.TryGetValue("count", out var rawCount))
        {
            int.TryParse(rawCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out count);
        }

        switch (locale)
        {
            case SupportedLocales.Estonian:
                {
                    var title = isOffer
                        ? $"Uus sõidupakkumine: {routeLabel}"
                        : $"Uus sõidusoov: {routeLabel}";
                    var adWord = isOffer ? "sõidupakkumine" : "sõidusoov";
                    var unitWord = isOffer
                        ? (count == 1 ? "koht" : "kohta")
                        : (count == 1 ? "reisija" : "reisijat");
                    var body = $"Uus {adWord} marsruudil {origin} → {dest} ({formattedDate}, {formattedPrice}, {count} {unitWord}) vastas sinu salvestatud teavitusele.";
                    return (title, body);
                }
            case SupportedLocales.Ukrainian:
                {
                    var title = isOffer
                        ? $"Нова пропозиція поїздки: {routeLabel}"
                        : $"Новий запит на поїздку: {routeLabel}";
                    var adPhrase = isOffer ? "Нова пропозиція поїздки" : "Новий запит на поїздку";
                    var unitWord = isOffer
                        ? SelectSlavicPlural(count, "місце", "місця", "місць")
                        : SelectSlavicPlural(count, "пасажир", "пасажири", "пасажирів");
                    var body = $"{adPhrase} за маршрутом {origin} → {dest} ({formattedDate}, {formattedPrice}, {count} {unitWord}) відповідає вашому збереженому сповіщенню.";
                    return (title, body);
                }
            case SupportedLocales.Russian:
                {
                    var title = isOffer
                        ? $"Новое предложение поездки: {routeLabel}"
                        : $"Новый запрос на поездку: {routeLabel}";
                    var adPhrase = isOffer ? "Новое предложение поездки" : "Новый запрос на поездку";
                    var unitWord = isOffer
                        ? SelectSlavicPlural(count, "место", "места", "мест")
                        : SelectSlavicPlural(count, "пассажир", "пассажира", "пассажиров");
                    var body = $"{adPhrase} по маршруту {origin} → {dest} ({formattedDate}, {formattedPrice}, {count} {unitWord}) соответствует вашему сохранённому уведомлению.";
                    return (title, body);
                }
            default:
                {
                    var title = isOffer
                        ? $"New ride offer: {routeLabel}"
                        : $"New ride request: {routeLabel}";
                    var adWord = isOffer ? "ride offer" : "ride request";
                    var unitWord = isOffer ? "seats" : "passengers";
                    var body = $"A new {adWord} from {origin} to {dest} on {formattedDate} ({formattedPrice}, {count} {unitWord}) matched your saved alert.";
                    return (title, body);
                }
        }
    }

    private static string FormatEuroPrice(decimal price, CultureInfo culture, string locale)
    {
        var nfi = (NumberFormatInfo)culture.NumberFormat.Clone();
        nfi.CurrencySymbol = "€";
        var hasFraction = price % 1m != 0m;
        var numeric = price.ToString(hasFraction ? "0.##" : "0", nfi);
        return locale is SupportedLocales.Estonian or SupportedLocales.Ukrainian or SupportedLocales.Russian
            ? $"{numeric} €"
            : $"€{numeric}";
    }

    private static (string Title, string Body) RenderWaitlistSeatOpened(
        IReadOnlyDictionary<string, string> p,
        string locale)
    {
        var origin = p.GetValueOrDefault("originCity")?.Trim();
        var dest = p.GetValueOrDefault("destinationCity")?.Trim();
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var formattedDate = FormatDisplayDateTime(p.GetValueOrDefault("startAtUtc"), locale);
        var dateSuffix = string.IsNullOrEmpty(formattedDate) ? string.Empty : $" ({formattedDate})";

        var remainingSeats = 1;
        if (p.TryGetValue("remainingSeats", out var rawSeats)
            && int.TryParse(rawSeats, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSeats)
            && parsedSeats > 0)
        {
            remainingSeats = parsedSeats;
        }

        switch (locale)
        {
            case SupportedLocales.Estonian:
                {
                    var routeLabel = hasRoute ? $"{origin} → {dest}" : "sõidupakkumisel";
                    var seatWord = remainingSeats == 1 ? "koht" : "kohta";
                    var title = hasRoute ? $"Koht vabanes: {routeLabel}" : "Ootenimekirja koht vabanes";
                    var body = $"Sõidupakkumisel {routeLabel}{dateSuffix} on nüüd vaba {remainingSeats} {seatWord}. Broneeri enne, kui sõit uuesti täitub.";
                    return (title, body);
                }
            case SupportedLocales.Ukrainian:
                {
                    var routeLabel = hasRoute ? $"{origin} → {dest}" : "поїздці";
                    var seatWord = SelectSlavicPlural(remainingSeats, "вільне місце", "вільні місця", "вільних місць");
                    var title = hasRoute ? $"Звільнилося місце: {routeLabel}" : "Звільнилося місце зі списку очікування";
                    var body = hasRoute
                        ? $"У поїздці {routeLabel}{dateSuffix} з'явилося {remainingSeats} {seatWord}. Забронюйте, поки місця знову не зайняли."
                        : $"У вашій поїздці зі списку очікування{dateSuffix} з'явилося {remainingSeats} {seatWord}. Забронюйте, поки місця знову не зайняли.";
                    return (title, body);
                }
            case SupportedLocales.Russian:
                {
                    var routeLabel = hasRoute ? $"{origin} → {dest}" : "поездке";
                    var seatWord = SelectSlavicPlural(remainingSeats, "свободное место", "свободных места", "свободных мест");
                    var title = hasRoute ? $"Освободилось место: {routeLabel}" : "Освободилось место из списка ожидания";
                    var body = hasRoute
                        ? $"В поездке {routeLabel}{dateSuffix} появилось {remainingSeats} {seatWord}. Забронируйте, пока места снова не заняли."
                        : $"В вашей поездке из списка ожидания{dateSuffix} появилось {remainingSeats} {seatWord}. Забронируйте, пока места снова не заняли.";
                    return (title, body);
                }
            default:
                {
                    var routeLabel = hasRoute ? $"{origin} → {dest}" : "ride offer";
                    var enSeatWord = remainingSeats == 1 ? "seat" : "seats";
                    var enTitle = hasRoute ? $"Seat available: {routeLabel}" : "Waitlisted seat available";
                    var enBody = $"{remainingSeats} {enSeatWord} opened up on {routeLabel}{dateSuffix}. Book now before it fills up again.";
                    return (enTitle, enBody);
                }
        }
    }

    private static (string Title, string Body) RenderMatchCancelled(IReadOnlyDictionary<string, string> p, string locale)
    {
        var reason = p.GetValueOrDefault("reason");
        return locale switch
        {
            SupportedLocales.Estonian => (
                "Sõit tühistatud",
                string.IsNullOrWhiteSpace(reason)
                    ? "Teine osapool tühistas kinnitatud sõidu."
                    : $"Teine osapool tühistas kinnitatud sõidu. Põhjus: {reason}"),
            SupportedLocales.Ukrainian => (
                "Поїздку скасовано",
                string.IsNullOrWhiteSpace(reason)
                    ? "Інший учасник скасував підтверджену поїздку."
                    : $"Інший учасник скасував підтверджену поїздку. Причина: {reason}"),
            SupportedLocales.Russian => (
                "Поездка отменена",
                string.IsNullOrWhiteSpace(reason)
                    ? "Другой участник отменил подтверждённую поездку."
                    : $"Другой участник отменил подтверждённую поездку. Причина: {reason}"),
            _ => (
                "Ride match cancelled",
                string.IsNullOrWhiteSpace(reason)
                    ? "A matched ride was cancelled by the other participant."
                    : $"A matched ride was cancelled by the other participant. Reason: {reason}")
        };
    }

    private static (string Title, string Body) RenderNoShowReported(IReadOnlyDictionary<string, string> p, string locale)
    {
        var reason = p.GetValueOrDefault("reason");
        return locale switch
        {
            SupportedLocales.Estonian => (
                "Mitteilmumisest teatatud",
                string.IsNullOrWhiteSpace(reason)
                    ? "Sinu sõidukaaslane teatas selle sõidu mitteilmumisest."
                    : $"Sinu sõidukaaslane teatas selle sõidu mitteilmumisest. Põhjus: {reason}"),
            SupportedLocales.Ukrainian => (
                "Повідомлено про неявку",
                string.IsNullOrWhiteSpace(reason)
                    ? "Ваш попутник повідомив про неявку на цю поїздку."
                    : $"Ваш попутник повідомив про неявку на цю поїздку. Причина: {reason}"),
            SupportedLocales.Russian => (
                "Сообщено о неявке",
                string.IsNullOrWhiteSpace(reason)
                    ? "Ваш попутчик сообщил о неявке на эту поездку."
                    : $"Ваш попутчик сообщил о неявке на эту поездку. Причина: {reason}"),
            _ => (
                "No-show reported",
                string.IsNullOrWhiteSpace(reason)
                    ? "Your ride companion reported a no-show for this ride."
                    : $"Your ride companion reported a no-show for this ride. Reason: {reason}")
        };
    }

    private static (string Title, string Body) RenderNoShowDisputed(IReadOnlyDictionary<string, string> p, string locale)
    {
        var reason = p.GetValueOrDefault("reason");
        return locale switch
        {
            SupportedLocales.Estonian => (
                "Mitteilmumise teade vaidlustati",
                string.IsNullOrWhiteSpace(reason)
                    ? "Teine osapool vaidlustas sinu mitteilmumise teate. Moderaator vaatab selle üle."
                    : $"Teine osapool vaidlustas sinu mitteilmumise teate. Põhjus: {reason}"),
            SupportedLocales.Ukrainian => (
                "Повідомлення про неявку оскаржено",
                string.IsNullOrWhiteSpace(reason)
                    ? "Інший учасник оскаржив ваше повідомлення про неявку. Модератор розгляне його."
                    : $"Інший учасник оскаржив ваше повідомлення про неявку. Причина: {reason}"),
            SupportedLocales.Russian => (
                "Сообщение о неявке оспорено",
                string.IsNullOrWhiteSpace(reason)
                    ? "Другой участник оспорил ваше сообщение о неявке. Модератор рассмотрит его."
                    : $"Другой участник оспорил ваше сообщение о неявке. Причина: {reason}"),
            _ => (
                "No-show report disputed",
                string.IsNullOrWhiteSpace(reason)
                    ? "The other participant disputed your no-show report. Moderation will review it."
                    : $"The other participant disputed your no-show report. Reason: {reason}")
        };
    }

    private static (string Title, string Body) RenderNoShowDismissed(IReadOnlyDictionary<string, string> p, string locale)
    {
        var note = p.GetValueOrDefault("note");
        return locale switch
        {
            SupportedLocales.Estonian => (
                "Mitteilmumise teade tühistati",
                string.IsNullOrWhiteSpace(note)
                    ? "Moderaator tühistas sinu vastu esitatud mitteilmumise teate ja taastas sõidu lõpetatud staatuse."
                    : $"Moderaator tühistas sinu vastu esitatud mitteilmumise teate ja taastas sõidu lõpetatud staatuse. Märkus: {note}"),
            SupportedLocales.Ukrainian => (
                "Повідомлення про неявку відхилено",
                string.IsNullOrWhiteSpace(note)
                    ? "Модератор скасував повідомлення про неявку проти вас і відновив статус поїздки «Завершено»."
                    : $"Модератор скасував повідомлення про неявку проти вас і відновив статус поїздки «Завершено». Примітка: {note}"),
            SupportedLocales.Russian => (
                "Сообщение о неявке отклонено",
                string.IsNullOrWhiteSpace(note)
                    ? "Модератор отменил сообщение о неявке против вас и восстановил статус поездки «Завершена»."
                    : $"Модератор отменил сообщение о неявке против вас и восстановил статус поездки «Завершена». Примечание: {note}"),
            _ => (
                "No-show report dismissed",
                string.IsNullOrWhiteSpace(note)
                    ? "Moderation dismissed the no-show report against you and restored the ride to Completed."
                    : $"Moderation dismissed the no-show report against you and restored the ride to Completed. Note: {note}")
        };
    }

    private static (string Title, string Body) RenderNoShowCooldownWarning(IReadOnlyDictionary<string, string> p, string locale)
    {
        var untilUtc = p.GetValueOrDefault("untilUtc") ?? string.Empty;
        return locale switch
        {
            SupportedLocales.Estonian => (
                "Ajutine broneerimispiirang",
                $"Sul on viimase 30 päeva jooksul kogunenud mitu kinnitatud mitteilmumist. Uute sõidupakkumiste ja kohasoovide loomine on ajutiselt peatatud kuni {untilUtc}."),
            SupportedLocales.Ukrainian => (
                "Тимчасове обмеження бронювання",
                $"За останні 30 днів у вас накопичилося кілька підтверджених неявок. Створення нових пропозицій поїздок і запитів на місця тимчасово обмежено до {untilUtc}."),
            SupportedLocales.Russian => (
                "Временное ограничение бронирования",
                $"За последние 30 дней у вас накопилось несколько подтверждённых неявок. Создание новых предложений поездок и запросов на места временно ограничено до {untilUtc}."),
            _ => (
                "Temporary booking restriction",
                $"You have accumulated multiple confirmed no-shows within the last 30 days. Creating new ride offers and seat requests is temporarily restricted until {untilUtc}.")
        };
    }

    private static (string Title, string Body) RenderLateCancellationCooldownWarning(IReadOnlyDictionary<string, string> p, string locale)
    {
        var untilUtc = p.GetValueOrDefault("untilUtc") ?? string.Empty;
        return locale switch
        {
            SupportedLocales.Estonian => (
                "Ajutine broneerimispiirang",
                $"Oled viimase 30 päeva jooksul tühistanud mitu kinnitatud sõitu vähem kui 24 tundi enne väljumist. Uute sõidupakkumiste ja kohasoovide loomine on ajutiselt peatatud kuni {untilUtc}."),
            SupportedLocales.Ukrainian => (
                "Тимчасове обмеження бронювання",
                $"За останні 30 днів ви скасували кілька підтверджених поїздок менш ніж за 24 години до відправлення. Створення нових пропозицій поїздок і запитів на місця тимчасово обмежено до {untilUtc}."),
            SupportedLocales.Russian => (
                "Временное ограничение бронирования",
                $"За последние 30 дней вы отменили несколько подтверждённых поездок менее чем за 24 часа до отправления. Создание новых предложений поездок и запросов на места временно ограничено до {untilUtc}."),
            _ => (
                "Temporary booking restriction",
                $"You have cancelled multiple confirmed rides within 24 hours of departure in the last 30 days. Creating new ride offers and seat requests is temporarily restricted until {untilUtc}.")
        };
    }

    private static (string Title, string Body) RenderChatMessage(IReadOnlyDictionary<string, string> p, string locale)
    {
        var sender = p.GetValueOrDefault("senderName");
        var preview = p.GetValueOrDefault("preview") ?? string.Empty;
        return locale switch
        {
            SupportedLocales.Estonian => (
                $"Uus sõnum: {(string.IsNullOrWhiteSpace(sender) ? "Sõidukaaslane" : sender)}",
                preview),
            SupportedLocales.Ukrainian => (
                $"Нове повідомлення від {(string.IsNullOrWhiteSpace(sender) ? "учасника поїздки" : sender)}",
                preview),
            SupportedLocales.Russian => (
                $"Новое сообщение от {(string.IsNullOrWhiteSpace(sender) ? "участника поездки" : sender)}",
                preview),
            _ => (
                $"New message from {(string.IsNullOrWhiteSpace(sender) ? "Ride participant" : sender)}",
                preview)
        };
    }

    private static (string Title, string Body) RenderRideExpired(
        IReadOnlyDictionary<string, string> p,
        string locale,
        bool isOffer)
    {
        var origin = p.GetValueOrDefault("originCity");
        var dest = p.GetValueOrDefault("destinationCity");
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        int? cutoffMinutes = null;
        if (p.TryGetValue("cutoffMinutes", out var rawCutoff)
            && int.TryParse(rawCutoff, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCutoff)
            && parsedCutoff >= 0)
        {
            cutoffMinutes = parsedCutoff;
        }

        switch (locale)
        {
            case SupportedLocales.Estonian:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "sinu sõit";
                    var title = isOffer ? $"Sõidupakkumine aegus: {route}" : $"Kohasoov aegus: {route}";
                    string reason;
                    if (cutoffMinutes is > 0)
                    {
                        var duration = FormatBeforeDepartureDuration(cutoffMinutes.Value, locale);
                        reason = $"kuna seda ei kinnitatud vähemalt {duration} enne väljumist.";
                    }
                    else if (cutoffMinutes == 0)
                    {
                        reason = "kuna väljumisaeg möödus ilma kinnituseta.";
                    }
                    else
                    {
                        reason = "kuna väljumiseelne kinnitamise tähtaeg möödus ilma kinnituseta.";
                    }

                    var body = isOffer
                        ? $"Sinu ootel sõidupakkumine ({route}) aegus, {reason}"
                        : $"Sinu ootel kohasoov ({route}) aegus, {reason}";
                    return (title, body);
                }
            case SupportedLocales.Ukrainian:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "ваша поїздка";
                    var title = isOffer ? $"Термін пропозиції поїздки минув: {route}" : $"Термін запиту на місце минув: {route}";
                    string reason;
                    if (cutoffMinutes is > 0)
                    {
                        var duration = FormatBeforeDepartureDuration(cutoffMinutes.Value, locale);
                        reason = $"оскільки її не було підтверджено щонайменше за {duration} до відправлення.";
                    }
                    else if (cutoffMinutes == 0)
                    {
                        reason = "оскільки час відправлення минув без підтвердження.";
                    }
                    else
                    {
                        reason = "оскільки термін підтвердження перед відправленням минув без підтвердження.";
                    }

                    var body = isOffer
                        ? $"Термін дії вашої пропозиції поїздки ({route}) минув, {reason}"
                        : $"Термін дії вашого запиту на місце ({route}) минув, {(cutoffMinutes is > 0 ? $"оскільки його не було підтверджено щонайменше за {FormatBeforeDepartureDuration(cutoffMinutes.Value, locale)} до відправлення." : reason)}";
                    return (title, body);
                }
            case SupportedLocales.Russian:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "ваша поездка";
                    var title = isOffer ? $"Срок предложения поездки истёк: {route}" : $"Срок запроса на место истёк: {route}";
                    string reason;
                    if (cutoffMinutes is > 0)
                    {
                        var duration = FormatBeforeDepartureDuration(cutoffMinutes.Value, locale);
                        reason = isOffer
                            ? $"поскольку оно не было подтверждено минимум за {duration} до отправления."
                            : $"поскольку он не был подтверждён минимум за {duration} до отправления.";
                    }
                    else if (cutoffMinutes == 0)
                    {
                        reason = "поскольку время отправления прошло без подтверждения.";
                    }
                    else
                    {
                        reason = "поскольку срок подтверждения перед отправлением истёк без подтверждения.";
                    }

                    var body = isOffer
                        ? $"Срок действия вашего предложения поездки ({route}) истёк, {reason}"
                        : $"Срок действия вашего запроса на место ({route}) истёк, {reason}";
                    return (title, body);
                }
            default:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "your ride";
                    var title = isOffer ? $"Ride offer expired: {route}" : $"Ride request expired: {route}";
                    string reason;
                    if (cutoffMinutes is > 0)
                    {
                        var duration = FormatBeforeDepartureDuration(cutoffMinutes.Value, locale);
                        reason = $"because it was not confirmed at least {duration} before departure.";
                    }
                    else if (cutoffMinutes == 0)
                    {
                        reason = "because the departure time passed without confirmation.";
                    }
                    else
                    {
                        reason = "because the pre-departure confirmation cutoff passed without confirmation.";
                    }

                    var body = isOffer
                        ? $"Your pending ride offer ({route}) expired {reason}"
                        : $"Your pending seat request ({route}) expired {reason}";
                    return (title, body);
                }
        }
    }

    private static (string Title, string Body) RenderReviewReminder(IReadOnlyDictionary<string, string> p, string locale)
    {
        var origin = p.GetValueOrDefault("originCity");
        var dest = p.GetValueOrDefault("destinationCity");
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var counterpart = p.GetValueOrDefault("counterpartName");

        switch (locale)
        {
            case SupportedLocales.Estonian:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "hiljutine sõit";
                    var title = $"Hinda oma sõitu: {route}";
                    var body = string.IsNullOrWhiteSpace(counterpart)
                        ? $"Sinu sõit ({route}) on lõppenud. Jäta hinnang ja tagasiside, et aidata kogukonda."
                        : $"Sinu sõit ({route}) kasutajaga {counterpart.Trim()} on lõppenud. Jäta hinnang ja tagasiside, et aidata kogukonda.";
                    return (title, body);
                }
            case SupportedLocales.Ukrainian:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "нещодавня поїздка";
                    var title = $"Оцініть свою поїздку: {route}";
                    var body = string.IsNullOrWhiteSpace(counterpart)
                        ? $"Ваша поїздка ({route}) завершена. Залиште оцінку та відгук, щоб допомогти спільноті."
                        : $"Ваша поїздка ({route}) з {counterpart.Trim()} завершена. Залиште оцінку та відгук, щоб допомогти спільноті.";
                    return (title, body);
                }
            case SupportedLocales.Russian:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "недавняя поездка";
                    var title = $"Оцените свою поездку: {route}";
                    var body = string.IsNullOrWhiteSpace(counterpart)
                        ? $"Ваша поездка ({route}) завершена. Оставьте оценку и отзыв, чтобы помочь сообществу."
                        : $"Ваша поездка ({route}) с {counterpart.Trim()} завершена. Оставьте оценку и отзыв, чтобы помочь сообществу.";
                    return (title, body);
                }
            default:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "your recent ride";
                    var title = $"Rate your ride: {route}";
                    var body = string.IsNullOrWhiteSpace(counterpart)
                        ? $"Your ride ({route}) is complete. Leave a rating and review to help the community."
                        : $"Your ride ({route}) with {counterpart.Trim()} is complete. Leave a rating and review to help the community.";
                    return (title, body);
                }
        }
    }

    private static (string Title, string Body) RenderCounterpartReviewSubmitted(IReadOnlyDictionary<string, string> p, string locale)
    {
        var origin = p.GetValueOrDefault("originCity");
        var dest = p.GetValueOrDefault("destinationCity");
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var counterpart = p.GetValueOrDefault("counterpartName");

        switch (locale)
        {
            case SupportedLocales.Estonian:
                {
                    var title = hasRoute
                        ? $"Uus hinnang ootab: {origin!.Trim()} → {dest!.Trim()}"
                        : "Sinu sõidukaaslane jättis sulle hinnangu";
                    var body = string.IsNullOrWhiteSpace(counterpart)
                        ? "Sinu sõidukaaslane jättis sulle hinnangu — saada oma hinnang 14 päeva jooksul, et seda näha."
                        : $"{counterpart.Trim()} jättis sulle hinnangu — saada oma hinnang 14 päeva jooksul, et seda näha.";
                    return (title, body);
                }
            case SupportedLocales.Ukrainian:
                {
                    var title = hasRoute
                        ? $"Очікує новий відгук: {origin!.Trim()} → {dest!.Trim()}"
                        : "Ваш попутник залишив вам відгук";
                    var body = string.IsNullOrWhiteSpace(counterpart)
                        ? "Ваш попутник залишив вам відгук — надішліть свій протягом 14 днів, щоб побачити його."
                        : $"{counterpart.Trim()} залишив(ла) вам відгук — надішліть свій протягом 14 днів, щоб побачити його.";
                    return (title, body);
                }
            case SupportedLocales.Russian:
                {
                    var title = hasRoute
                        ? $"Вас ждёт новый отзыв: {origin!.Trim()} → {dest!.Trim()}"
                        : "Ваш попутчик оставил вам отзыв";
                    var body = string.IsNullOrWhiteSpace(counterpart)
                        ? "Ваш попутчик оставил вам отзыв — отправьте свой в течение 14 дней, чтобы увидеть его."
                        : $"{counterpart.Trim()} оставил(а) вам отзыв — отправьте свой в течение 14 дней, чтобы увидеть его.";
                    return (title, body);
                }
            default:
                {
                    var title = hasRoute
                        ? $"New review waiting: {origin!.Trim()} → {dest!.Trim()}"
                        : "Your co-traveler left you a review";
                    var body = string.IsNullOrWhiteSpace(counterpart)
                        ? "Your co-traveler left you a review — submit yours within 14 days to view it."
                        : $"{counterpart.Trim()} left you a review — submit yours within 14 days to view it.";
                    return (title, body);
                }
        }
    }

    private static (string Title, string Body) RenderCascadeCancelled(IReadOnlyDictionary<string, string> p, string locale)
    {
        var origin = p.GetValueOrDefault("originCity");
        var dest = p.GetValueOrDefault("destinationCity");
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var reasonKey = p.GetValueOrDefault("reasonKey");
        var fallbackReason = p.GetValueOrDefault("reason") ?? string.Empty;
        var ownerReason = p.GetValueOrDefault("ownerReason")?.Trim();

        switch (locale)
        {
            case SupportedLocales.Estonian:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "tulevane sõit";
                    var reason = reasonKey switch
                    {
                        "listingDeletedByOwner" => "kuulutuse omanik kustutas kuulutuse.",
                        "accountDeletedByParticipant" => "teine osapool kustutas oma konto.",
                        "listingRemovedByModeration" => "administraator eemaldas kuulutuse.",
                        "accountLockedByModeration" => "teise osapoole konto peatati modereerimise käigus.",
                        _ => fallbackReason
                    };
                    var ownerReasonSuffix = string.IsNullOrWhiteSpace(ownerReason)
                        ? string.Empty
                        : $" Põhjus: {ownerReason}";
                    return ("Sõit tühistatud", $"Sinu sõit ({route}) tühistati, kuna {reason}{ownerReasonSuffix}");
                }
            case SupportedLocales.Ukrainian:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "майбутня поїздка";
                    var reason = reasonKey switch
                    {
                        "listingDeletedByOwner" => "власник видалив оголошення.",
                        "accountDeletedByParticipant" => "інший учасник видалив свій обліковий запис.",
                        "listingRemovedByModeration" => "адміністратор видалив оголошення.",
                        "accountLockedByModeration" => "обліковий запис іншого учасника було призупинено модерацією.",
                        _ => fallbackReason
                    };
                    var ownerReasonSuffix = string.IsNullOrWhiteSpace(ownerReason)
                        ? string.Empty
                        : $" Причина: {ownerReason}";
                    return ("Поїздку скасовано", $"Вашу поїздку ({route}) було скасовано, оскільки {reason}{ownerReasonSuffix}");
                }
            case SupportedLocales.Russian:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "предстоящая поездка";
                    var reason = reasonKey switch
                    {
                        "listingDeletedByOwner" => "владелец удалил объявление.",
                        "accountDeletedByParticipant" => "другой участник удалил свой аккаунт.",
                        "listingRemovedByModeration" => "администратор удалил объявление.",
                        "accountLockedByModeration" => "аккаунт другого участника был приостановлен модерацией.",
                        _ => fallbackReason
                    };
                    var ownerReasonSuffix = string.IsNullOrWhiteSpace(ownerReason)
                        ? string.Empty
                        : $" Причина: {ownerReason}";
                    return ("Поездка отменена", $"Ваша поездка ({route}) была отменена, поскольку {reason}{ownerReasonSuffix}");
                }
            default:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "upcoming ride";
                    var reason = reasonKey switch
                    {
                        "listingDeletedByOwner" => "the listing was deleted by its owner.",
                        "accountDeletedByParticipant" => "the other participant deleted their account.",
                        "listingRemovedByModeration" => "the listing was removed by an administrator.",
                        "accountLockedByModeration" => "the other participant's account was suspended by moderation.",
                        _ => fallbackReason
                    };
                    var ownerReasonSuffix = string.IsNullOrWhiteSpace(ownerReason)
                        ? string.Empty
                        : $" Reason: {ownerReason}";
                    return ("Ride match cancelled", $"Your ride match ({route}) was cancelled because {reason}{ownerReasonSuffix}");
                }
        }
    }

    private static (string Title, string Body) RenderRideDetailsUpdated(IReadOnlyDictionary<string, string> p, string locale)
    {
        var origin = p.GetValueOrDefault("originCity");
        var dest = p.GetValueOrDefault("destinationCity");
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var rawFieldKeys = (p.GetValueOrDefault("changedFields") ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var localizedFields = string.Join(", ", rawFieldKeys.Select(k => LocalizeChangedField(k, locale)));

        switch (locale)
        {
            case SupportedLocales.Estonian:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "sinu sõit";
                    return (
                        $"Sõidu andmed uuendatud: {route}",
                        $"Kuulutuse omanik muutis sõidu ({route}) andmeid: {localizedFields}. Palun vaata sõidu üksikasjad üle.");
                }
            case SupportedLocales.Ukrainian:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "ваша поїздка";
                    return (
                        $"Деталі поїздки оновлено: {route}",
                        $"Власник оголошення оновив деталі поїздки ({route}): {localizedFields}. Будь ласка, перегляньте деталі поїздки.");
                }
            case SupportedLocales.Russian:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "ваша поездка";
                    return (
                        $"Детали поездки обновлены: {route}",
                        $"Владелец объявления обновил детали поездки ({route}): {localizedFields}. Пожалуйста, проверьте детали поездки.");
                }
            default:
                {
                    var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "your ride";
                    return (
                        $"Ride details updated: {route}",
                        $"The listing owner updated {localizedFields} for {route}. Please review the ride details.");
                }
        }
    }

    private static string LocalizeChangedField(string key, string locale) => locale switch
    {
        SupportedLocales.Estonian => key switch
        {
            "departureTime" => "väljumisaega",
            "originLocation" => "lähtekohta",
            "destinationLocation" => "sihtkohta",
            "price" => "hinda",
            "passengerCount" => "reisijate arvu",
            "vehicle" => "sõidukit",
            "intermediateStops" => "vahepeatusi",
            _ => key
        },
        SupportedLocales.Ukrainian => key switch
        {
            "departureTime" => "час відправлення",
            "originLocation" => "місце відправлення",
            "destinationLocation" => "місце призначення",
            "price" => "ціну",
            "passengerCount" => "кількість пасажирів",
            "vehicle" => "автомобіль",
            "intermediateStops" => "проміжні зупинки",
            _ => key
        },
        SupportedLocales.Russian => key switch
        {
            "departureTime" => "время отправления",
            "originLocation" => "место отправления",
            "destinationLocation" => "место назначения",
            "price" => "цену",
            "passengerCount" => "количество пассажиров",
            "vehicle" => "автомобиль",
            "intermediateStops" => "промежуточные остановки",
            _ => key
        },
        _ => key switch
        {
            "departureTime" => "departure time",
            "originLocation" => "origin location",
            "destinationLocation" => "destination location",
            "price" => "price",
            "passengerCount" => "passenger count",
            "vehicle" => "vehicle",
            "intermediateStops" => "intermediate stops",
            _ => key
        }
    };

    private static (string Title, string Body) RenderDepartureReminder(IReadOnlyDictionary<string, string> p, string locale)
    {
        var origin = p.GetValueOrDefault("originCity")?.Trim();
        var dest = p.GetValueOrDefault("destinationCity")?.Trim();
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var counterpart = p.GetValueOrDefault("counterpartName")?.Trim();

        var leadMinutes = 60;
        if (p.TryGetValue("leadMinutes", out var rawLead)
            && int.TryParse(rawLead, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLead)
            && parsedLead > 0)
        {
            leadMinutes = parsedLead;
        }

        var formattedDate = FormatDisplayDateTime(p.GetValueOrDefault("startAtUtc"), locale);
        var leadLabel = FormatLeadTime(leadMinutes, locale);
        var isAttendanceConfirmationPrompt = leadMinutes == 1440;
        var timePart = string.IsNullOrEmpty(formattedDate) ? string.Empty : $" ({formattedDate})";

        switch (locale)
        {
            case SupportedLocales.Estonian:
                {
                    var routeLabel = hasRoute ? $"{origin} → {dest}" : "sinu sõit";
                    var title = isAttendanceConfirmationPrompt
                        ? $"Kinnita osalemine ({leadLabel}): {routeLabel}"
                        : $"Meeldetuletus ({leadLabel}): {routeLabel}";
                    var withPart = string.IsNullOrWhiteSpace(counterpart) ? string.Empty : $" Sõidukaaslane: {counterpart}.";
                    var actionPart = isAttendanceConfirmationPrompt
                        ? " Kinnita oma osalemine või tühista varakult lehel Minu graafik."
                        : string.Empty;
                    var body = $"Sinu sõit ({routeLabel}) väljub {leadLabel} pärast{timePart}.{withPart}{actionPart}";
                    return (title, body);
                }
            case SupportedLocales.Ukrainian:
                {
                    var routeLabel = hasRoute ? $"{origin} → {dest}" : "ваша поїздка";
                    var title = isAttendanceConfirmationPrompt
                        ? $"Підтвердіть участь (через {leadLabel}): {routeLabel}"
                        : $"Нагадування (через {leadLabel}): {routeLabel}";
                    var withPart = string.IsNullOrWhiteSpace(counterpart) ? string.Empty : $" Попутник: {counterpart}.";
                    var actionPart = isAttendanceConfirmationPrompt
                        ? " Будь ласка, підтвердіть участь або скасуйте завчасно в розділі «Мій розклад»."
                        : string.Empty;
                    var body = $"Ваша поїздка ({routeLabel}) вирушає через {leadLabel}{timePart}.{withPart}{actionPart}";
                    return (title, body);
                }
            case SupportedLocales.Russian:
                {
                    var routeLabel = hasRoute ? $"{origin} → {dest}" : "ваша поездка";
                    var title = isAttendanceConfirmationPrompt
                        ? $"Подтвердите участие (через {leadLabel}): {routeLabel}"
                        : $"Напоминание (через {leadLabel}): {routeLabel}";
                    var withPart = string.IsNullOrWhiteSpace(counterpart) ? string.Empty : $" Попутчик: {counterpart}.";
                    var actionPart = isAttendanceConfirmationPrompt
                        ? " Пожалуйста, подтвердите участие или отмените заранее в разделе «Моё расписание»."
                        : string.Empty;
                    var body = $"Ваша поездка ({routeLabel}) отправляется через {leadLabel}{timePart}.{withPart}{actionPart}";
                    return (title, body);
                }
            default:
                {
                    var routeLabel = hasRoute ? $"{origin} → {dest}" : "your ride";
                    var title = isAttendanceConfirmationPrompt
                        ? $"Confirm your ride ({leadLabel}): {routeLabel}"
                        : $"Upcoming ride in {leadLabel}: {routeLabel}";
                    var withPart = string.IsNullOrWhiteSpace(counterpart) ? string.Empty : $" Ride companion: {counterpart}.";
                    var actionPart = isAttendanceConfirmationPrompt
                        ? " Please confirm your attendance or cancel early in My Schedule."
                        : string.Empty;
                    var body = $"Your ride ({routeLabel}) departs in {leadLabel}{timePart}.{withPart}{actionPart}";
                    return (title, body);
                }
        }
    }

    private static (string Title, string Body) RenderPendingMatchTriageReminder(
        IReadOnlyDictionary<string, string> p,
        string locale)
    {
        var origin = p.GetValueOrDefault("originCity")?.Trim();
        var dest = p.GetValueOrDefault("destinationCity")?.Trim();
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);

        var pendingCount = 1;
        if (p.TryGetValue("pendingCount", out var rawCount)
            && int.TryParse(rawCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCount)
            && parsedCount > 0)
        {
            pendingCount = parsedCount;
        }

        var isNeedAd = string.Equals(p.GetValueOrDefault("targetAdType"), "Need", StringComparison.OrdinalIgnoreCase);
        var formattedStart = FormatDisplayDateTime(p.GetValueOrDefault("startAtUtc"), locale);
        var formattedCutoff = FormatDisplayDateTime(p.GetValueOrDefault("decisionCutoffAtUtc"), locale);

        switch (locale)
        {
            case SupportedLocales.Estonian:
                {
                    var routeLabel = hasRoute ? $"{origin} → {dest}" : "sinu sõit";
                    var itemWord = isNeedAd
                        ? (pendingCount == 1 ? "sõidupakkumine" : "sõidupakkumist")
                        : (pendingCount == 1 ? "kohasoov" : "kohasoovi");
                    var title = $"Ootab kinnitust: {pendingCount} {itemWord} ({routeLabel})";
                    var departurePart = string.IsNullOrEmpty(formattedStart) ? string.Empty : $" (väljub {formattedStart})";
                    var cutoffPart = string.IsNullOrEmpty(formattedCutoff)
                        ? "enne kinnitamise tähtaega"
                        : $"hiljemalt {formattedCutoff}";
                    var body = $"Sul on {pendingCount} ootel {itemWord} sõidule {routeLabel}{departurePart}. Vasta {cutoffPart}, enne kui vastamata taotlused automaatselt aeguvad.";
                    return (title, body);
                }
            case SupportedLocales.Ukrainian:
                {
                    var routeLabel = hasRoute ? $"{origin} → {dest}" : "ваша поїздка";
                    var itemWord = isNeedAd
                        ? SelectSlavicPlural(pendingCount, "пропозиція поїздки", "пропозиції поїздки", "пропозицій поїздки")
                        : SelectSlavicPlural(pendingCount, "запит на місце", "запити на місце", "запитів на місце");
                    var title = $"Очікує підтвердження: {pendingCount} {itemWord} ({routeLabel})";
                    var departurePart = string.IsNullOrEmpty(formattedStart) ? string.Empty : $" (відправлення {formattedStart})";
                    var cutoffPart = string.IsNullOrEmpty(formattedCutoff)
                        ? "до кінцевого терміну підтвердження"
                        : $"до {formattedCutoff}";
                    var pluralSubject = isNeedAd ? "пропозиції без відповіді" : "запити без відповіді";
                    var body = $"У вас є {pendingCount} {itemWord}, що очікують на рішення, для поїздки {routeLabel}{departurePart}. Відповідайте {cutoffPart}, перш ніж {pluralSubject} автоматично втратять чинність.";
                    return (title, body);
                }
            case SupportedLocales.Russian:
                {
                    var routeLabel = hasRoute ? $"{origin} → {dest}" : "ваша поездка";
                    var itemWord = isNeedAd
                        ? SelectSlavicPlural(pendingCount, "предложение поездки", "предложения поездки", "предложений поездки")
                        : SelectSlavicPlural(pendingCount, "запрос на место", "запроса на место", "запросов на место");
                    var title = $"Ожидает подтверждения: {pendingCount} {itemWord} ({routeLabel})";
                    var departurePart = string.IsNullOrEmpty(formattedStart) ? string.Empty : $" (отправление {formattedStart})";
                    var cutoffPart = string.IsNullOrEmpty(formattedCutoff)
                        ? "до крайнего срока подтверждения"
                        : $"до {formattedCutoff}";
                    var pluralSubject = isNeedAd ? "предложения без ответа" : "запросы без ответа";
                    var body = $"У вас есть {pendingCount} {itemWord}, ожидающих решения, для поездки {routeLabel}{departurePart}. Ответьте {cutoffPart}, прежде чем {pluralSubject} автоматически истекут.";
                    return (title, body);
                }
            default:
                {
                    var routeLabel = hasRoute ? $"{origin} → {dest}" : "your ride";
                    var itemWord = isNeedAd
                        ? (pendingCount == 1 ? "ride offer" : "ride offers")
                        : (pendingCount == 1 ? "seat request" : "seat requests");
                    var title = $"Action needed: {pendingCount} pending {itemWord} ({routeLabel})";
                    var departurePart = string.IsNullOrEmpty(formattedStart) ? string.Empty : $" (departs {formattedStart})";
                    var cutoffPart = string.IsNullOrEmpty(formattedCutoff)
                        ? "before the decision cutoff"
                        : $"by {formattedCutoff}";
                    var pluralSubject = isNeedAd ? "unanswered offers" : "unanswered requests";
                    var body = $"You have {pendingCount} pending {itemWord} for {routeLabel}{departurePart}. Respond {cutoffPart} before {pluralSubject} expire automatically.";
                    return (title, body);
                }
        }
    }

    private static string FormatDisplayDateTime(string? rawUtc, string locale)
    {
        if (string.IsNullOrWhiteSpace(rawUtc)
            || !DateTime.TryParse(rawUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var utc))
        {
            return string.Empty;
        }

        var culture = SupportedLocales.GetCultureInfo(locale);
        var tz = SupportedLocales.GetDisplayTimeZone(locale);
        var localTime = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
        var tzOffset = tz.GetUtcOffset(localTime);
        var offsetText = tzOffset == TimeSpan.Zero
            ? "UTC"
            : $"UTC{(tzOffset >= TimeSpan.Zero ? "+" : "-")}{tzOffset:hh\\:mm}";
        var datePattern = locale is SupportedLocales.Estonian or SupportedLocales.Ukrainian or SupportedLocales.Russian
            ? "dd.MM.yyyy HH:mm"
            : "yyyy-MM-dd HH:mm";
        return $"{localTime.ToString(datePattern, culture)} ({offsetText})";
    }

    private static string FormatBeforeDepartureDuration(int minutes, string locale)
    {
        switch (locale)
        {
            case SupportedLocales.Estonian:
                if (minutes >= 2880 && minutes % 1440 == 0)
                {
                    var days = minutes / 1440;
                    return days == 1 ? "1 päev" : $"{days} päeva";
                }

                if (minutes % 60 == 0)
                {
                    var hours = minutes / 60;
                    return hours == 1 ? "1 tund" : $"{hours} tundi";
                }

                return minutes == 1 ? "1 minut" : $"{minutes} minutit";

            case SupportedLocales.Ukrainian:
                if (minutes >= 2880 && minutes % 1440 == 0)
                {
                    var days = minutes / 1440;
                    return $"{days} {SelectSlavicPlural(days, "день", "дні", "днів")}";
                }

                if (minutes % 60 == 0)
                {
                    var hours = minutes / 60;
                    return $"{hours} {SelectSlavicPlural(hours, "годину", "години", "годин")}";
                }

                return $"{minutes} {SelectSlavicPlural(minutes, "хвилину", "хвилини", "хвилин")}";

            case SupportedLocales.Russian:
                if (minutes >= 2880 && minutes % 1440 == 0)
                {
                    var days = minutes / 1440;
                    return $"{days} {SelectSlavicPlural(days, "день", "дня", "дней")}";
                }

                if (minutes % 60 == 0)
                {
                    var hours = minutes / 60;
                    return $"{hours} {SelectSlavicPlural(hours, "час", "часа", "часов")}";
                }

                return $"{minutes} {SelectSlavicPlural(minutes, "минуту", "минуты", "минут")}";

            default:
                if (minutes >= 2880 && minutes % 1440 == 0)
                {
                    var days = minutes / 1440;
                    return days == 1 ? "1 day" : $"{days} days";
                }

                if (minutes % 60 == 0)
                {
                    var hours = minutes / 60;
                    return hours == 1 ? "1 hour" : $"{hours} hours";
                }

                return minutes == 1 ? "1 minute" : $"{minutes} minutes";
        }
    }

    private static string FormatLeadTime(int leadMinutes, string locale)
    {
        switch (locale)
        {
            case SupportedLocales.Estonian:
                if (leadMinutes >= 2880 && leadMinutes % 1440 == 0)
                {
                    return $"{leadMinutes / 1440} päeva";
                }

                if (leadMinutes % 60 == 0)
                {
                    return $"{leadMinutes / 60} tunni";
                }

                return $"{leadMinutes} minuti";

            case SupportedLocales.Ukrainian:
                if (leadMinutes >= 2880 && leadMinutes % 1440 == 0)
                {
                    var days = leadMinutes / 1440;
                    return $"{days} {SelectSlavicPlural(days, "день", "дні", "днів")}";
                }

                if (leadMinutes % 60 == 0)
                {
                    var hours = leadMinutes / 60;
                    return $"{hours} {SelectSlavicPlural(hours, "годину", "години", "годин")}";
                }

                return $"{leadMinutes} {SelectSlavicPlural(leadMinutes, "хвилину", "хвилини", "хвилин")}";

            case SupportedLocales.Russian:
                if (leadMinutes >= 2880 && leadMinutes % 1440 == 0)
                {
                    var days = leadMinutes / 1440;
                    return $"{days} {SelectSlavicPlural(days, "день", "дня", "дней")}";
                }

                if (leadMinutes % 60 == 0)
                {
                    var hours = leadMinutes / 60;
                    return $"{hours} {SelectSlavicPlural(hours, "час", "часа", "часов")}";
                }

                return $"{leadMinutes} {SelectSlavicPlural(leadMinutes, "минуту", "минуты", "минут")}";

            default:
                if (leadMinutes >= 2880 && leadMinutes % 1440 == 0)
                {
                    return $"{leadMinutes / 1440} days";
                }

                if (leadMinutes % 60 == 0)
                {
                    var hours = leadMinutes / 60;
                    return hours == 1 ? "1 hour" : $"{hours} hours";
                }

                return leadMinutes == 1 ? "1 minute" : $"{leadMinutes} minutes";
        }
    }

    private static (string Title, string Body) RenderRideCheckInUpdated(IReadOnlyDictionary<string, string> p, string locale)
    {
        var origin = p.GetValueOrDefault("originCity")?.Trim();
        var dest = p.GetValueOrDefault("destinationCity")?.Trim();
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var route = hasRoute ? $"{origin} → {dest}" : null;

        var isDriver = string.Equals(p.GetValueOrDefault("actorRole"), "Driver", StringComparison.OrdinalIgnoreCase);
        var roleLabel = locale switch
        {
            SupportedLocales.Estonian => isDriver ? "Juht" : "Reisija",
            SupportedLocales.Ukrainian => isDriver ? "Водій" : "Пасажир",
            SupportedLocales.Russian => isDriver ? "Водитель" : "Пассажир",
            _ => isDriver ? "Driver" : "Passenger"
        };
        var actorName = p.GetValueOrDefault("actorName")?.Trim();
        var actorDisplay = string.IsNullOrWhiteSpace(actorName) ? roleLabel : actorName;
        var status = p.GetValueOrDefault("checkInStatus") ?? string.Empty;

        int? delayMinutes = null;
        if (p.TryGetValue("delayMinutes", out var rawDelay)
            && int.TryParse(rawDelay, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedDelay)
            && parsedDelay > 0)
        {
            delayMinutes = parsedDelay;
        }

        var routeSuffix = route != null ? $": {route}" : string.Empty;

        switch (locale)
        {
            case SupportedLocales.Estonian:
                {
                    var routeInBody = route != null ? $" sõidul ({route})" : string.Empty;
                    return status switch
                    {
                        "Confirmed" => (
                            $"{roleLabel} kinnitas osalemise{routeSuffix}",
                            $"{actorDisplay} kinnitas, et osaleb{routeInBody}."),
                        "OnTheWay" => (
                            $"{roleLabel} on teel{routeSuffix}",
                            $"{actorDisplay} on teel{routeInBody}."),
                        "ArrivedAtPickup" => (
                            $"{roleLabel} on pealevõtmiskohas{routeSuffix}",
                            $"{actorDisplay} saabus pealevõtmiskohta{routeInBody}."),
                        "RunningLate" => (
                            delayMinutes.HasValue
                                ? $"{roleLabel} hilineb ~{delayMinutes.Value} min{routeSuffix}"
                                : $"{roleLabel} hilineb{routeSuffix}",
                            delayMinutes.HasValue
                                ? $"{actorDisplay} hilineb umbes {delayMinutes.Value} minutit{routeInBody}."
                                : $"{actorDisplay} andis teada hilinemisest{routeInBody}."),
                        _ => (
                            $"Sõidu olek uuendatud{routeSuffix}",
                            $"{actorDisplay} uuendas oma sõidueelse oleku{routeInBody}.")
                    };
                }
            case SupportedLocales.Ukrainian:
                {
                    var routeInBody = route != null ? $" у поїздці ({route})" : string.Empty;
                    return status switch
                    {
                        "Confirmed" => (
                            $"{roleLabel} підтвердив(ла) участь{routeSuffix}",
                            $"{actorDisplay} підтвердив(ла), що планує поїздку{routeInBody}."),
                        "OnTheWay" => (
                            $"{roleLabel} уже в дорозі{routeSuffix}",
                            $"{actorDisplay} уже в дорозі{routeInBody}."),
                        "ArrivedAtPickup" => (
                            $"{roleLabel} на місці посадки{routeSuffix}",
                            $"{actorDisplay} прибув(ла) на місце посадки{routeInBody}."),
                        "RunningLate" => (
                            delayMinutes.HasValue
                                ? $"{roleLabel} запізнюється на ~{delayMinutes.Value} хв{routeSuffix}"
                                : $"{roleLabel} запізнюється{routeSuffix}",
                            delayMinutes.HasValue
                                ? $"{actorDisplay} запізнюється приблизно на {delayMinutes.Value} {SelectSlavicPlural(delayMinutes.Value, "хвилину", "хвилини", "хвилин")}{routeInBody}."
                                : $"{actorDisplay} повідомив(ла) про запізнення{routeInBody}."),
                        _ => (
                            $"Статус поїздки оновлено{routeSuffix}",
                            $"{actorDisplay} оновив(ла) статус перед поїздкою{routeInBody}.")
                    };
                }
            case SupportedLocales.Russian:
                {
                    var routeInBody = route != null ? $" для поездки ({route})" : string.Empty;
                    return status switch
                    {
                        "Confirmed" => (
                            $"{roleLabel} подтвердил(а) участие{routeSuffix}",
                            $"{actorDisplay} подтвердил(а), что поездка состоится{routeInBody}."),
                        "OnTheWay" => (
                            $"{roleLabel} уже в пути{routeSuffix}",
                            $"{actorDisplay} уже в пути{routeInBody}."),
                        "ArrivedAtPickup" => (
                            $"{roleLabel} на месте посадки{routeSuffix}",
                            $"{actorDisplay} прибыл(а) на место посадки{routeInBody}."),
                        "RunningLate" => (
                            delayMinutes.HasValue
                                ? $"{roleLabel} опаздывает на ~{delayMinutes.Value} мин{routeSuffix}"
                                : $"{roleLabel} опаздывает{routeSuffix}",
                            delayMinutes.HasValue
                                ? $"{actorDisplay} опаздывает примерно на {delayMinutes.Value} {SelectSlavicPlural(delayMinutes.Value, "минуту", "минуты", "минут")}{routeInBody}."
                                : $"{actorDisplay} сообщил(а) об опоздании{routeInBody}."),
                        _ => (
                            $"Статус поездки обновлён{routeSuffix}",
                            $"{actorDisplay} обновил(а) статус перед поездкой{routeInBody}.")
                    };
                }
            default:
                {
                    var routeInBody = route != null ? $" for your ride ({route})" : string.Empty;
                    return status switch
                    {
                        "Confirmed" => (
                            $"{roleLabel} confirmed attendance{routeSuffix}",
                            $"{actorDisplay} confirmed they are still going{routeInBody}."),
                        "OnTheWay" => (
                            $"{roleLabel} is on the way{routeSuffix}",
                            $"{actorDisplay} is on the way{routeInBody}."),
                        "ArrivedAtPickup" => (
                            $"{roleLabel} is at pickup{routeSuffix}",
                            $"{actorDisplay} has arrived at the pickup point{routeInBody}."),
                        "RunningLate" => (
                            delayMinutes.HasValue
                                ? $"{roleLabel} running ~{delayMinutes.Value} min late{routeSuffix}"
                                : $"{roleLabel} running late{routeSuffix}",
                            delayMinutes.HasValue
                                ? $"{actorDisplay} is running about {delayMinutes.Value} minutes late{routeInBody}."
                                : $"{actorDisplay} is running late{routeInBody}."),
                        _ => (
                            $"Ride check-in updated{routeSuffix}",
                            $"{actorDisplay} updated their ride check-in status{routeInBody}.")
                    };
                }
        }
    }

    private static string SelectSlavicPlural(int value, string one, string few, string many)
    {
        var abs = Math.Abs(value);
        var mod100 = abs % 100;
        if (mod100 is >= 11 and <= 19)
        {
            return many;
        }

        return (abs % 10) switch
        {
            1 => one,
            2 or 3 or 4 => few,
            _ => many
        };
    }
}