using System.Globalization;
using SimplePod.Core.Storage;

namespace SimplePod.Core.Playback;

/// <param name="Episode">The episode to cue, or null when there is nothing to play next.</param>
/// <param name="StartAutomatically">Whether to play it straight away. False means playback stops.</param>
public sealed record NextUp(Episode? Episode, bool StartAutomatically);

/// <summary>Holds the queue and decides what comes after the current episode.</summary>
public sealed class PlaybackQueue(PodcastStore store)
{
    private const string AutoplaySetting = "autoplay";
    private const string LastEpisodeSetting = "last_episode";

    private readonly Lock changeLock = new();

    public bool Autoplay
    {
        get => store.GetSetting(AutoplaySetting) == bool.TrueString;
        set => store.SetSetting(AutoplaySetting, value.ToString());
    }

    /// <summary>The episode most recently started, kept across restarts.</summary>
    public Episode? LastEpisode =>
        long.TryParse(store.GetSetting(LastEpisodeSetting), CultureInfo.InvariantCulture, out var id) ? store.FindEpisode(id) : null;

    public IReadOnlyList<Episode> Items => store.GetQueue();

    /// <summary>Adds an episode to the end, or moves it there.</summary>
    public void Add(Episode episode) => Change(ids =>
    {
        ids.Remove(episode.Id);
        ids.Add(episode.Id);
    });

    /// <summary>Adds an episode to the front, or moves it there.</summary>
    public void AddFirst(Episode episode) => Change(ids =>
    {
        ids.Remove(episode.Id);
        ids.Insert(0, episode.Id);
    });

    public void Remove(Episode episode) => Change(ids => ids.Remove(episode.Id));

    /// <summary>Moves a queued episode. Does nothing if it isn't in the queue.</summary>
    public void Move(Episode episode, int index) => Change(ids =>
    {
        if (ids.Remove(episode.Id))
        {
            ids.Insert(Math.Clamp(index, 0, ids.Count), episode.Id);
        }
    });

    /// <summary>
    /// What the Next button plays: the queue first, then the next newer episode of the last played show unless it is already played.
    /// </summary>
    public Episode? PeekNext()
    {
        var last = LastEpisode;
        if (Items.FirstOrDefault(e => e.Id != last?.Id) is { } queued)
        {
            return queued;
        }

        var newer = last == null ? null : store.FindNextNewer(last);
        return newer?.Status.State == PlayState.Played ? null : newer;
    }

    /// <summary>Call when an episode starts playing.</summary>
    public void OnStarted(Episode episode)
    {
        store.SetSetting(LastEpisodeSetting, episode.Id.ToString(CultureInfo.InvariantCulture));
        Remove(episode);
    }

    /// <summary>Call when an episode plays to its end. Marks it played.</summary>
    public NextUp OnEnded(Episode episode)
    {
        OnStarted(episode);
        store.SetPlayStatus(episode.ShowId, episode.Guid, PlayStatus.Played);
        var next = PeekNext();
        return new NextUp(next, next != null && Autoplay);
    }

    private void Change(Action<List<long>> change)
    {
        lock (changeLock)
        {
            var ids = store.GetQueue().Select(e => e.Id).ToList();
            change(ids);
            store.SaveQueue(ids);
        }
    }
}
