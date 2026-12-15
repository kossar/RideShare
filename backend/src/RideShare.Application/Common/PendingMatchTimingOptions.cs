namespace RideShare.Application.Common;

public sealed class PendingMatchTimingOptions
{
    public const string SectionName = "PendingMatch";
    public static readonly TimeSpan DefaultTriageReminderWindow = TimeSpan.FromHours(6);
    public static readonly TimeSpan DefaultDecisionCutoff = TimeSpan.FromMinutes(60);

    public TimeSpan TriageReminderWindow { get; set; } = DefaultTriageReminderWindow;
    public TimeSpan DecisionCutoff { get; set; } = DefaultDecisionCutoff;

    public TimeSpan ResolveTriageReminderWindow() =>
        TriageReminderWindow > TimeSpan.Zero
            ? TriageReminderWindow
            : DefaultTriageReminderWindow;

    public TimeSpan ResolveDecisionCutoff() =>
        DecisionCutoff >= TimeSpan.Zero
            ? DecisionCutoff
            : DefaultDecisionCutoff;
}