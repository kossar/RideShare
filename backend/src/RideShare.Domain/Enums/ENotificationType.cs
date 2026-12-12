namespace RideShare.Domain.Enums;

public enum ENotificationType
{
    OfferReceived = 0,
    RequestReceived = 1,
    MatchAccepted = 2,
    MatchDeclined = 3,
    MatchCancelled = 4,
    ChatMessageReceived = 5,
    AlertMatched = 6,
    ReviewReminder = 7,
    RideUpdated = 8,
    DepartureReminder = 9
}