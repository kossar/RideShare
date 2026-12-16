using System.Globalization;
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

    public static string? SerializeParams(IReadOnlyDictionary<string, string>? parameters) =>
        parameters is { Count: > 0 } ? JsonSerializer.Serialize(parameters) : null;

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
        var isEstonian = effectiveLocale == SupportedLocales.Estonian;
        var p = template.Params;

        var (title, body) = template.Key switch
        {
            NotificationContentKey.AlertMatchedOffer => RenderAlertMatched(p, isEstonian, isOffer: true),
            NotificationContentKey.AlertMatchedNeed => RenderAlertMatched(p, isEstonian, isOffer: false),
            NotificationContentKey.OfferReceived => isEstonian
                ? ("Uus sõidupakkumine", "Juht esitas sõidupakkumise sinu sõidusoovile.")
                : ("New ride offer received", "A driver submitted a ride offer for your ride need."),
            NotificationContentKey.RequestReceived => isEstonian
                ? ("Uus kohasoov", "Reisija küsis kohta sinu sõidupakkumisel.")
                : ("New seat request received", "A passenger requested a seat on your ride offer."),
            NotificationContentKey.MatchAccepted => isEstonian
                ? ("Sõidupäring kinnitatud", "Sinu sõidusoov või pakkumine võeti vastu.")
                : ("Ride match accepted", "Your ride request or offer was accepted."),
            NotificationContentKey.MatchDeclined => isEstonian
                ? ("Sõidupäring tagasi lükatud", "Sinu sõidusoov või pakkumine lükati tagasi.")
                : ("Ride match declined", "Your ride request or offer was declined."),
            NotificationContentKey.MatchCancelled => RenderMatchCancelled(p, isEstonian),
            NotificationContentKey.NoShowReported => RenderNoShowReported(p, isEstonian),
            NotificationContentKey.NoShowDisputed => RenderNoShowDisputed(p, isEstonian),
            NotificationContentKey.NoShowDismissed => RenderNoShowDismissed(p, isEstonian),
            NotificationContentKey.NoShowCooldownWarning => RenderNoShowCooldownWarning(p, isEstonian),
            NotificationContentKey.LateCancellationCooldownWarning => RenderLateCancellationCooldownWarning(p, isEstonian),
            NotificationContentKey.ChatMessageReceived => RenderChatMessage(p, isEstonian),
            NotificationContentKey.RideOfferExpired => RenderRideExpired(p, isEstonian, isOffer: true),
            NotificationContentKey.RideRequestExpired => RenderRideExpired(p, isEstonian, isOffer: false),
            NotificationContentKey.ReviewReminder => RenderReviewReminder(p, isEstonian),
            NotificationContentKey.MatchCancelledByCascade => RenderCascadeCancelled(p, isEstonian),
            NotificationContentKey.RideDetailsUpdated => RenderRideDetailsUpdated(p, isEstonian),
            NotificationContentKey.InstantBookDriverConfirmed => isEstonian
                ? ("Kiirbroneering kinnitatud", "Reisija broneeris automaatselt koha sinu sõidupakkumisel.")
                : ("Instant booking confirmed", "A passenger instantly booked a seat on your ride offer."),
            NotificationContentKey.DepartureReminder => RenderDepartureReminder(p, isEstonian),
            NotificationContentKey.PendingMatchTriageReminder => RenderPendingMatchTriageReminder(p, isEstonian),
            NotificationContentKey.SeatRequestUpdated => isEstonian
                ? ("Kohasoovi muudeti", "Reisija uuendas oma ootel kohasoovi sinu sõidupakkumisel.")
                : ("Seat request updated", "A passenger updated their pending seat request on your ride offer."),
            NotificationContentKey.RideCheckInUpdated => RenderRideCheckInUpdated(p, isEstonian),
            NotificationContentKey.CounterpartReviewSubmitted => RenderCounterpartReviewSubmitted(p, isEstonian),
            NotificationContentKey.WaitlistSeatOpened => RenderWaitlistSeatOpened(p, isEstonian),
            _ => (string.Empty, string.Empty)
        };

        return new LocalizedNotificationText(title, body, template.TemplateKey, template.Params);
    }

    private static (string Title, string Body) RenderAlertMatched(
        IReadOnlyDictionary<string, string> p,
        bool isEstonian,
        bool isOffer)
    {
        var origin = p.GetValueOrDefault("originCity") ?? string.Empty;
        var dest = p.GetValueOrDefault("destinationCity") ?? string.Empty;
        var routeLabel = $"{origin} → {dest}";

        var locale = isEstonian ? SupportedLocales.Estonian : SupportedLocales.EnglishUk;
        var culture = SupportedLocales.GetCultureInfo(locale);

        var formattedDate = FormatDisplayDateTime(p.GetValueOrDefault("startAtUtc"), isEstonian);

        var formattedPrice = string.Empty;
        if (p.TryGetValue("price", out var rawPrice)
            && decimal.TryParse(rawPrice, NumberStyles.Number, CultureInfo.InvariantCulture, out var price))
        {
            formattedPrice = FormatEuroPrice(price, culture, isEstonian);
        }

        var count = 0;
        if (p.TryGetValue("count", out var rawCount))
        {
            int.TryParse(rawCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out count);
        }

        if (isEstonian)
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
        else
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

    private static string FormatEuroPrice(decimal price, CultureInfo culture, bool isEstonian)
    {
        var nfi = (NumberFormatInfo)culture.NumberFormat.Clone();
        nfi.CurrencySymbol = "€";
        var hasFraction = price % 1m != 0m;
        var numeric = price.ToString(hasFraction ? "0.##" : "0", nfi);
        return isEstonian ? $"{numeric} €" : $"€{numeric}";
    }

    private static (string Title, string Body) RenderWaitlistSeatOpened(
        IReadOnlyDictionary<string, string> p,
        bool isEstonian)
    {
        var origin = p.GetValueOrDefault("originCity")?.Trim();
        var dest = p.GetValueOrDefault("destinationCity")?.Trim();
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var routeLabel = hasRoute ? $"{origin} → {dest}" : (isEstonian ? "sõidupakkumisel" : "ride offer");
        var formattedDate = FormatDisplayDateTime(p.GetValueOrDefault("startAtUtc"), isEstonian);
        var dateSuffix = string.IsNullOrEmpty(formattedDate) ? string.Empty : $" ({formattedDate})";

        var remainingSeats = 1;
        if (p.TryGetValue("remainingSeats", out var rawSeats)
            && int.TryParse(rawSeats, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSeats)
            && parsedSeats > 0)
        {
            remainingSeats = parsedSeats;
        }

        if (isEstonian)
        {
            var seatWord = remainingSeats == 1 ? "koht" : "kohta";
            var title = hasRoute ? $"Koht vabanes: {routeLabel}" : "Ootenimekirja koht vabanes";
            var body = $"Sõidupakkumisel {routeLabel}{dateSuffix} on nüüd vaba {remainingSeats} {seatWord}. Broneeri enne, kui sõit uuesti täitub.";
            return (title, body);
        }

        var enSeatWord = remainingSeats == 1 ? "seat" : "seats";
        var enTitle = hasRoute ? $"Seat available: {routeLabel}" : "Waitlisted seat available";
        var enBody = $"{remainingSeats} {enSeatWord} opened up on {routeLabel}{dateSuffix}. Book now before it fills up again.";
        return (enTitle, enBody);
    }

    private static (string Title, string Body) RenderMatchCancelled(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var reason = p.GetValueOrDefault("reason");
        if (isEstonian)
        {
            return (
                "Sõit tühistatud",
                string.IsNullOrWhiteSpace(reason)
                    ? "Teine osapool tühistas kinnitatud sõidu."
                    : $"Teine osapool tühistas kinnitatud sõidu. Põhjus: {reason}");
        }

        return (
            "Ride match cancelled",
            string.IsNullOrWhiteSpace(reason)
                ? "A matched ride was cancelled by the other participant."
                : $"A matched ride was cancelled by the other participant. Reason: {reason}");
    }

    private static (string Title, string Body) RenderNoShowReported(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var reason = p.GetValueOrDefault("reason");
        if (isEstonian)
        {
            return (
                "Mitteilmumisest teatatud",
                string.IsNullOrWhiteSpace(reason)
                    ? "Sinu sõidukaaslane teatas selle sõidu mitteilmumisest."
                    : $"Sinu sõidukaaslane teatas selle sõidu mitteilmumisest. Põhjus: {reason}");
        }

        return (
            "No-show reported",
            string.IsNullOrWhiteSpace(reason)
                ? "Your ride companion reported a no-show for this ride."
                : $"Your ride companion reported a no-show for this ride. Reason: {reason}");
    }

    private static (string Title, string Body) RenderNoShowDisputed(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var reason = p.GetValueOrDefault("reason");
        if (isEstonian)
        {
            return (
                "Mitteilmumise teade vaidlustati",
                string.IsNullOrWhiteSpace(reason)
                    ? "Teine osapool vaidlustas sinu mitteilmumise teate. Moderaator vaatab selle üle."
                    : $"Teine osapool vaidlustas sinu mitteilmumise teate. Põhjus: {reason}");
        }

        return (
            "No-show report disputed",
            string.IsNullOrWhiteSpace(reason)
                ? "The other participant disputed your no-show report. Moderation will review it."
                : $"The other participant disputed your no-show report. Reason: {reason}");
    }

    private static (string Title, string Body) RenderNoShowDismissed(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var note = p.GetValueOrDefault("note");
        if (isEstonian)
        {
            return (
                "Mitteilmumise teade tühistati",
                string.IsNullOrWhiteSpace(note)
                    ? "Moderaator tühistas sinu vastu esitatud mitteilmumise teate ja taastas sõidu lõpetatud staatuse."
                    : $"Moderaator tühistas sinu vastu esitatud mitteilmumise teate ja taastas sõidu lõpetatud staatuse. Märkus: {note}");
        }

        return (
            "No-show report dismissed",
            string.IsNullOrWhiteSpace(note)
                ? "Moderation dismissed the no-show report against you and restored the ride to Completed."
                : $"Moderation dismissed the no-show report against you and restored the ride to Completed. Note: {note}");
    }

    private static (string Title, string Body) RenderNoShowCooldownWarning(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var untilUtc = p.GetValueOrDefault("untilUtc") ?? string.Empty;
        if (isEstonian)
        {
            return (
                "Ajutine broneerimispiirang",
                $"Sul on viimase 30 päeva jooksul kogunenud mitu kinnitatud mitteilmumist. Uute sõidupakkumiste ja kohasoovide loomine on ajutiselt peatatud kuni {untilUtc}.");
        }

        return (
            "Temporary booking restriction",
            $"You have accumulated multiple confirmed no-shows within the last 30 days. Creating new ride offers and seat requests is temporarily restricted until {untilUtc}.");
    }

    private static (string Title, string Body) RenderLateCancellationCooldownWarning(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var untilUtc = p.GetValueOrDefault("untilUtc") ?? string.Empty;
        if (isEstonian)
        {
            return (
                "Ajutine broneerimispiirang",
                $"Oled viimase 30 päeva jooksul tühistanud mitu kinnitatud sõitu vähem kui 24 tundi enne väljumist. Uute sõidupakkumiste ja kohasoovide loomine on ajutiselt peatatud kuni {untilUtc}.");
        }

        return (
            "Temporary booking restriction",
            $"You have cancelled multiple confirmed rides within 24 hours of departure in the last 30 days. Creating new ride offers and seat requests is temporarily restricted until {untilUtc}.");
    }

    private static (string Title, string Body) RenderChatMessage(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var sender = p.GetValueOrDefault("senderName");
        var preview = p.GetValueOrDefault("preview") ?? string.Empty;
        if (isEstonian)
        {
            var senderLabel = string.IsNullOrWhiteSpace(sender) ? "Sõidukaaslane" : sender;
            return ($"Uus sõnum: {senderLabel}", preview);
        }

        var enSender = string.IsNullOrWhiteSpace(sender) ? "Ride participant" : sender;
        return ($"New message from {enSender}", preview);
    }

    private static (string Title, string Body) RenderRideExpired(
        IReadOnlyDictionary<string, string> p,
        bool isEstonian,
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

        if (isEstonian)
        {
            var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "sinu sõit";
            var title = isOffer ? $"Sõidupakkumine aegus: {route}" : $"Kohasoov aegus: {route}";
            string reason;
            if (cutoffMinutes is > 0)
            {
                var duration = FormatBeforeDepartureDuration(cutoffMinutes.Value, isEstonian: true);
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
        else
        {
            var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "your ride";
            var title = isOffer ? $"Ride offer expired: {route}" : $"Ride request expired: {route}";
            string reason;
            if (cutoffMinutes is > 0)
            {
                var duration = FormatBeforeDepartureDuration(cutoffMinutes.Value, isEstonian: false);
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

    private static (string Title, string Body) RenderReviewReminder(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var origin = p.GetValueOrDefault("originCity");
        var dest = p.GetValueOrDefault("destinationCity");
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var counterpart = p.GetValueOrDefault("counterpartName");

        if (isEstonian)
        {
            var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "hiljutine sõit";
            var title = $"Hinda oma sõitu: {route}";
            var body = string.IsNullOrWhiteSpace(counterpart)
                ? $"Sinu sõit ({route}) on lõppenud. Jäta hinnang ja tagasiside, et aidata kogukonda."
                : $"Sinu sõit ({route}) kasutajaga {counterpart.Trim()} on lõppenud. Jäta hinnang ja tagasiside, et aidata kogukonda.";
            return (title, body);
        }
        else
        {
            var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "your recent ride";
            var title = $"Rate your ride: {route}";
            var body = string.IsNullOrWhiteSpace(counterpart)
                ? $"Your ride ({route}) is complete. Leave a rating and review to help the community."
                : $"Your ride ({route}) with {counterpart.Trim()} is complete. Leave a rating and review to help the community.";
            return (title, body);
        }
    }

    private static (string Title, string Body) RenderCounterpartReviewSubmitted(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var origin = p.GetValueOrDefault("originCity");
        var dest = p.GetValueOrDefault("destinationCity");
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var counterpart = p.GetValueOrDefault("counterpartName");

        if (isEstonian)
        {
            var title = hasRoute
                ? $"Uus hinnang ootab: {origin!.Trim()} → {dest!.Trim()}"
                : "Sinu sõidukaaslane jättis sulle hinnangu";
            var body = string.IsNullOrWhiteSpace(counterpart)
                ? "Sinu sõidukaaslane jättis sulle hinnangu — saada oma hinnang 14 päeva jooksul, et seda näha."
                : $"{counterpart.Trim()} jättis sulle hinnangu — saada oma hinnang 14 päeva jooksul, et seda näha.";
            return (title, body);
        }
        else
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

    private static (string Title, string Body) RenderCascadeCancelled(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var origin = p.GetValueOrDefault("originCity");
        var dest = p.GetValueOrDefault("destinationCity");
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var reasonKey = p.GetValueOrDefault("reasonKey");
        var fallbackReason = p.GetValueOrDefault("reason") ?? string.Empty;
        var ownerReason = p.GetValueOrDefault("ownerReason")?.Trim();

        if (isEstonian)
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
        else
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

    private static (string Title, string Body) RenderRideDetailsUpdated(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var origin = p.GetValueOrDefault("originCity");
        var dest = p.GetValueOrDefault("destinationCity");
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var rawFieldKeys = (p.GetValueOrDefault("changedFields") ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (isEstonian)
        {
            var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "sinu sõit";
            var localizedFields = string.Join(", ", rawFieldKeys.Select(k => LocalizeChangedField(k, isEstonian: true)));
            return (
                $"Sõidu andmed uuendatud: {route}",
                $"Kuulutuse omanik muutis sõidu ({route}) andmeid: {localizedFields}. Palun vaata sõidu üksikasjad üle.");
        }
        else
        {
            var route = hasRoute ? $"{origin!.Trim()} → {dest!.Trim()}" : "your ride";
            var localizedFields = string.Join(", ", rawFieldKeys.Select(k => LocalizeChangedField(k, isEstonian: false)));
            return (
                $"Ride details updated: {route}",
                $"The listing owner updated {localizedFields} for {route}. Please review the ride details.");
        }
    }

    private static string LocalizeChangedField(string key, bool isEstonian) => key switch
    {
        "departureTime" => isEstonian ? "väljumisaega" : "departure time",
        "originLocation" => isEstonian ? "lähtekohta" : "origin location",
        "destinationLocation" => isEstonian ? "sihtkohta" : "destination location",
        "price" => isEstonian ? "hinda" : "price",
        "passengerCount" => isEstonian ? "reisijate arvu" : "passenger count",
        "vehicle" => isEstonian ? "sõidukit" : "vehicle",
        "intermediateStops" => isEstonian ? "vahepeatusi" : "intermediate stops",
        _ => key
    };

    private static (string Title, string Body) RenderDepartureReminder(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var origin = p.GetValueOrDefault("originCity")?.Trim();
        var dest = p.GetValueOrDefault("destinationCity")?.Trim();
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var routeLabel = hasRoute ? $"{origin} → {dest}" : (isEstonian ? "sinu sõit" : "your ride");
        var counterpart = p.GetValueOrDefault("counterpartName")?.Trim();

        var leadMinutes = 60;
        if (p.TryGetValue("leadMinutes", out var rawLead)
            && int.TryParse(rawLead, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLead)
            && parsedLead > 0)
        {
            leadMinutes = parsedLead;
        }

        var formattedDate = FormatDisplayDateTime(p.GetValueOrDefault("startAtUtc"), isEstonian);

        var leadLabel = FormatLeadTime(leadMinutes, isEstonian);
        var isAttendanceConfirmationPrompt = leadMinutes == 1440;

        if (isEstonian)
        {
            var title = isAttendanceConfirmationPrompt
                ? $"Kinnita osalemine ({leadLabel}): {routeLabel}"
                : $"Meeldetuletus ({leadLabel}): {routeLabel}";
            var timePart = string.IsNullOrEmpty(formattedDate) ? string.Empty : $" ({formattedDate})";
            var withPart = string.IsNullOrWhiteSpace(counterpart) ? string.Empty : $" Sõidukaaslane: {counterpart}.";
            var actionPart = isAttendanceConfirmationPrompt
                ? " Kinnita oma osalemine või tühista varakult lehel Minu graafik."
                : string.Empty;
            var body = $"Sinu sõit ({routeLabel}) väljub {leadLabel} pärast{timePart}.{withPart}{actionPart}";
            return (title, body);
        }
        else
        {
            var title = isAttendanceConfirmationPrompt
                ? $"Confirm your ride ({leadLabel}): {routeLabel}"
                : $"Upcoming ride in {leadLabel}: {routeLabel}";
            var timePart = string.IsNullOrEmpty(formattedDate) ? string.Empty : $" ({formattedDate})";
            var withPart = string.IsNullOrWhiteSpace(counterpart) ? string.Empty : $" Ride companion: {counterpart}.";
            var actionPart = isAttendanceConfirmationPrompt
                ? " Please confirm your attendance or cancel early in My Schedule."
                : string.Empty;
            var body = $"Your ride ({routeLabel}) departs in {leadLabel}{timePart}.{withPart}{actionPart}";
            return (title, body);
        }
    }

    private static (string Title, string Body) RenderPendingMatchTriageReminder(
        IReadOnlyDictionary<string, string> p,
        bool isEstonian)
    {
        var origin = p.GetValueOrDefault("originCity")?.Trim();
        var dest = p.GetValueOrDefault("destinationCity")?.Trim();
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var routeLabel = hasRoute ? $"{origin} → {dest}" : (isEstonian ? "sinu sõit" : "your ride");

        var pendingCount = 1;
        if (p.TryGetValue("pendingCount", out var rawCount)
            && int.TryParse(rawCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCount)
            && parsedCount > 0)
        {
            pendingCount = parsedCount;
        }

        var isNeedAd = string.Equals(p.GetValueOrDefault("targetAdType"), "Need", StringComparison.OrdinalIgnoreCase);
        var formattedStart = FormatDisplayDateTime(p.GetValueOrDefault("startAtUtc"), isEstonian);
        var formattedCutoff = FormatDisplayDateTime(p.GetValueOrDefault("decisionCutoffAtUtc"), isEstonian);

        if (isEstonian)
        {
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
        else
        {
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

    private static string FormatDisplayDateTime(string? rawUtc, bool isEstonian)
    {
        if (string.IsNullOrWhiteSpace(rawUtc)
            || !DateTime.TryParse(rawUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var utc))
        {
            return string.Empty;
        }

        var locale = isEstonian ? SupportedLocales.Estonian : SupportedLocales.EnglishUk;
        var culture = SupportedLocales.GetCultureInfo(locale);
        var tz = SupportedLocales.GetDisplayTimeZone(locale);
        var localTime = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
        var tzOffset = tz.GetUtcOffset(localTime);
        var offsetText = tzOffset == TimeSpan.Zero
            ? "UTC"
            : $"UTC{(tzOffset >= TimeSpan.Zero ? "+" : "-")}{tzOffset:hh\\:mm}";
        var datePattern = isEstonian ? "dd.MM.yyyy HH:mm" : "yyyy-MM-dd HH:mm";
        return $"{localTime.ToString(datePattern, culture)} ({offsetText})";
    }

    private static string FormatBeforeDepartureDuration(int minutes, bool isEstonian)
    {
        if (isEstonian)
        {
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
        }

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

    private static string FormatLeadTime(int leadMinutes, bool isEstonian)
    {
        if (isEstonian)
        {
            if (leadMinutes >= 2880 && leadMinutes % 1440 == 0)
            {
                return $"{leadMinutes / 1440} päeva";
            }

            if (leadMinutes % 60 == 0)
            {
                return $"{leadMinutes / 60} tunni";
            }

            return $"{leadMinutes} minuti";
        }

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

    private static (string Title, string Body) RenderRideCheckInUpdated(IReadOnlyDictionary<string, string> p, bool isEstonian)
    {
        var origin = p.GetValueOrDefault("originCity")?.Trim();
        var dest = p.GetValueOrDefault("destinationCity")?.Trim();
        var hasRoute = !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(dest);
        var route = hasRoute ? $"{origin} → {dest}" : null;

        var isDriver = string.Equals(p.GetValueOrDefault("actorRole"), "Driver", StringComparison.OrdinalIgnoreCase);
        var roleLabel = isEstonian
            ? (isDriver ? "Juht" : "Reisija")
            : (isDriver ? "Driver" : "Passenger");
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

        if (isEstonian)
        {
            var routeSuffix = route != null ? $": {route}" : string.Empty;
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
        else
        {
            var routeSuffix = route != null ? $": {route}" : string.Empty;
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