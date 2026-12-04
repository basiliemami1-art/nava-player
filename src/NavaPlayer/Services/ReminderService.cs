namespace NavaPlayer.Services;

/// <summary>A programme the viewer asked to be told about when it starts.</summary>
public sealed class IptvReminder
{
    public string SourceKey { get; set; } = "";
    public string ChannelKey { get; set; } = "";
    public string ChannelName { get; set; } = "";
    public int ChannelNumber { get; set; }
    public string Title { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime Stop { get; set; }
    public bool Fired { get; set; }
}

/// <summary>
/// Programme reminders from the TV guide: when one starts (a minute early) <see cref="Due"/> fires once
/// and the main window offers to switch to it. Kept in the settings, so they survive a restart.
/// </summary>
public static class ReminderService
{
    /// <summary>Raised on the UI thread (from <see cref="Tick"/>).</summary>
    public static event Action<IptvReminder>? Due;

    private static List<IptvReminder> All => SettingsService.Current.IptvReminders;

    public static bool IsSet(string channelKey, DateTime start) => All.Any(r => r.ChannelKey == channelKey && r.Start == start);

    /// <summary>Sets or clears the reminder of a programme; true when it is now set.</summary>
    public static bool Toggle(string sourceKey, IptvChannel c, EpgProgramme p)
    {
        int removed = All.RemoveAll(r => r.ChannelKey == c.Key && r.Start == p.Start);
        if (removed == 0)
            All.Add(new IptvReminder
            {
                SourceKey = sourceKey, ChannelKey = c.Key, ChannelName = c.Name, ChannelNumber = c.Number,
                Title = p.Title, Start = p.Start, Stop = p.Stop,
            });
        SettingsService.Save(notify: false);
        return removed == 0;
    }

    /// <summary>The reminders still to come, soonest first.</summary>
    public static List<IptvReminder> Upcoming() => All.Where(r => r.Stop > DateTime.Now).OrderBy(r => r.Start).ToList();

    /// <summary>Called every few seconds by the main window.</summary>
    public static void Tick()
    {
        var now = DateTime.Now;
        bool changed = All.RemoveAll(r => r.Stop < now.AddMinutes(-5)) > 0;
        foreach (var r in All.Where(r => !r.Fired && r.Start - TimeSpan.FromMinutes(1) <= now && r.Stop > now).ToList())
        {
            r.Fired = true;
            changed = true;
            Due?.Invoke(r);
        }
        if (changed) SettingsService.Save(notify: false);
    }
}
