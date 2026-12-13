using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.MedicPosters.Configuration;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MedicPosters.Posters;

/// <summary>What a theme song is made from: a film or episode, which sound track, and the spots to try, best first.</summary>
public sealed record ThemePlan(BaseItem Source, int? AudioIndex, IReadOnlyList<Stretch> Spots, string From);

/// <summary>
/// Cuts a theme song from each film and series with Jellyfin's own FFmpeg and puts it in the title's folder as
/// theme.mp3, where Jellyfin finds it and plays it on the title's page. Sound only, so it takes a second or two of
/// processor time per title, and no graphics card. A theme.mp3 or theme-music folder that was there already is left
/// alone, and only theme songs it made itself are ever replaced or taken away.
/// </summary>
public class ThemeSongService
{
    public const string FileName = "theme.mp3";

    // The names Jellyfin plays as a theme song: theme.mp3 and the like in the folder, or anything in theme-music.
    private static readonly string[] AudioExtensions = { ".mp3", ".flac", ".m4a", ".aac", ".ogg", ".opus", ".wav", ".wma" };

    private readonly ILibraryManager _libraryManager;
    private readonly PosterService _posters;
    private readonly PosterStore _store;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IMediaSegmentManager _segments;
    private readonly IChapterManager _chapters;
    private readonly IProviderManager _providerManager;
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<ThemeSongService> _logger;
    private readonly SemaphoreSlim _running = new(1, 1);
    private volatile RunProgress? _progress;

    public ThemeSongService(
        ILibraryManager libraryManager,
        PosterService posters,
        PosterStore store,
        IMediaEncoder mediaEncoder,
        IMediaSegmentManager segments,
        IChapterManager chapters,
        IProviderManager providerManager,
        IFileSystem fileSystem,
        ILogger<ThemeSongService> logger)
    {
        _libraryManager = libraryManager;
        _posters = posters;
        _store = store;
        _mediaEncoder = mediaEncoder;
        _segments = segments;
        _chapters = chapters;
        _providerManager = providerManager;
        _fileSystem = fileSystem;
        _logger = logger;
    }

    public RunProgress? Progress => _progress;

    /// <summary>Set by "Make all theme songs again": the next run also redoes the ones it made already.</summary>
    public bool RedoAllNextRun { get; set; }

    /// <summary>The title and plan the preview was last made from, so "Use this one" can put it in.</summary>
    public (Guid ItemId, Guid SourceId, Stretch At, string From)? LastPreview { get; private set; }

    /// <summary>
    /// The films and series in the chosen libraries that get a theme song, as the settings say. Libraries left out,
    /// such as IPTV ones, and streams never do.
    /// </summary>
    public IReadOnlyList<BaseItem> Titles(PluginConfiguration? settings = null)
    {
        var config = settings ?? Plugin.Instance!.Configuration;
        return _posters.Titles(config)
            .Where(t => (t is Movie && config.ThemeSongsForFilms) || (t is Series && config.ThemeSongsForSeries))
            .Where(t => !PosterService.IsStream(t))
            .ToList();
    }

    /// <summary>The folder a title's theme song goes in, or why it can't have one.</summary>
    public static (string? Folder, string? Error) FolderFor(BaseItem item)
    {
        if (PosterService.IsStream(item))
        {
            return (null, "It's a stream, not a file on this server.");
        }

        if (item is Series)
        {
            return Directory.Exists(item.Path) ? (item.Path, null) : (null, "Its folder wasn't found.");
        }

        if (item is not Movie)
        {
            return (null, "Only films and series have theme songs.");
        }

        if (item.IsInMixedFolder)
        {
            // Jellyfin plays a folder's theme.mp3 for whatever is in it, so it would play for every film there.
            return (null, "It shares its folder with other films, so a theme song there would play for all of them. Give it a folder of its own.");
        }

        string? folder = item.ContainingFolderPath;
        return !string.IsNullOrEmpty(folder) && Directory.Exists(folder) ? (folder, null) : (null, "Its folder wasn't found.");
    }

    /// <summary>
    /// Whether the folder has a theme song that isn't one this plugin made: a theme.mp3 (or .flac and so on) or a
    /// theme-music folder with something in it, put there by hand or by another plugin.
    /// </summary>
    public static bool HasOwnTheme(string folder, ThemeSongRecord? ours)
    {
        string music = Path.Combine(folder, "theme-music");
        if (Directory.Exists(music) && Directory.EnumerateFiles(music).Any())
        {
            return true;
        }

        foreach (var file in Directory.EnumerateFiles(folder))
        {
            if (!string.Equals(Path.GetFileNameWithoutExtension(file), "theme", StringComparison.OrdinalIgnoreCase)
                || !AudioExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!IsOurs(file, ours))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a file is the theme song this plugin wrote there, unchanged since.</summary>
    public static bool IsOurs(string path, ThemeSongRecord? record) =>
        record is not null
        && string.Equals(Path.GetFullPath(path), Path.GetFullPath(record.Path), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
        && File.Exists(path)
        && new FileInfo(path).Length == record.Bytes
        && string.Equals(Hash(path), record.Sha256, StringComparison.OrdinalIgnoreCase);

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>The sound track to use: the default one, or the first.</summary>
    private static int? AudioIndex(BaseItem video)
    {
        var tracks = video.GetMediaStreams().Where(s => s.Type == MediaStreamType.Audio).ToList();
        return (tracks.FirstOrDefault(t => t.IsDefault) ?? tracks.FirstOrDefault())?.Index;
    }

    private static bool HasSound(BaseItem video) => video.GetMediaStreams().Any(s => s.Type == MediaStreamType.Audio);

    private async Task<(Stretch? Intro, Stretch? Outro)> SegmentsAsync(BaseItem video)
    {
        try
        {
            var found = await _segments.GetSegmentsAsync(video, new[] { MediaSegmentType.Intro, MediaSegmentType.Outro }, _libraryManager.GetLibraryOptions(video), true).ConfigureAwait(false);
            Stretch? Of(MediaSegmentType type) => found.Where(s => s.Type == type && s.EndTicks > s.StartTicks)
                .Select(s => new Stretch(s.StartTicks / (double)TimeSpan.TicksPerSecond, (s.EndTicks - s.StartTicks) / (double)TimeSpan.TicksPerSecond))
                .OrderBy(s => s.Start)
                .FirstOrDefault();
            return (Of(MediaSegmentType.Intro), Of(MediaSegmentType.Outro));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Animated Film Posters: couldn't read the intro and credits markers of {Name}", video.Name);
            return (null, null);
        }
    }

    private IReadOnlyList<ChapterMark> Chapters(BaseItem video)
    {
        try
        {
            return _chapters.GetChapters(video.Id).Select(c => new ChapterMark(c.Name, c.StartPositionTicks / (double)TimeSpan.TicksPerSecond)).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Animated Film Posters: couldn't read the chapters of {Name}", video.Name);
            return Array.Empty<ChapterMark>();
        }
    }

    /// <summary>
    /// Where a title's theme song comes from. A film: the start of its end credits. A series: the opening titles of
    /// the first episode with an intro marker or intro chapter (Intro Skipper adds them), and otherwise the end
    /// credits of its second episode (the first is often a pilot without the usual titles).
    /// </summary>
    public async Task<(ThemePlan? Plan, string? Error)> PlanAsync(BaseItem item, double seconds, CancellationToken ct)
    {
        if (item is Series series)
        {
            var episodes = _posters.EpisodesOf(series.Id).Where(e => PosterService.CantMake(e) is null && HasSound(e)).ToList();
            if (episodes.Count == 0)
            {
                return (null, "None of its episodes is a video file with sound on this server.");
            }

            // Season 0 is specials; the first real season's episodes come first.
            var ordered = episodes.Where(e => e.ParentIndexNumber is not 0).Concat(episodes.Where(e => e.ParentIndexNumber is 0)).ToList();
            foreach (var episode in ordered.Take(8))
            {
                ct.ThrowIfCancellationRequested();
                var (intro, _) = await SegmentsAsync(episode).ConfigureAwait(false);
                if (ThemeSongPlanner.Intro(intro, Chapters(episode), PosterService.Seconds(episode)) is { } stretch)
                {
                    return (new ThemePlan(episode, AudioIndex(episode), new[] { stretch }, "intro"), null);
                }
            }

            var pick = ordered.Count > 1 && ordered[0].ParentIndexNumber == ordered[1].ParentIndexNumber ? ordered[1] : ordered[0];
            var (_, outro) = await SegmentsAsync(pick).ConfigureAwait(false);
            var spots = ThemeSongPlanner.EpisodeEndSpots(PosterService.Seconds(pick), outro, Chapters(pick), seconds);
            return spots.Count == 0
                ? (null, "Its episodes are too short.")
                : (new ThemePlan(pick, AudioIndex(pick), spots, outro is null ? "end" : "credits"), null);
        }

        if (PosterService.CantMake(item) is { } why)
        {
            return (null, why);
        }

        if (!HasSound(item))
        {
            return (null, "It has no sound track.");
        }

        var (_, filmOutro) = await SegmentsAsync(item).ConfigureAwait(false);
        var chapters = Chapters(item);
        var filmSpots = ThemeSongPlanner.FilmSpots(PosterService.Seconds(item), filmOutro, chapters, seconds);
        bool marked = filmOutro is not null || chapters.Any(c => ThemeSongPlanner.IsCreditsChapter(c.Name));
        return filmSpots.Count == 0
            ? (null, "It's too short for a theme song.")
            : (new ThemePlan(item, AudioIndex(item), filmSpots, marked ? "credits" : "end"), null);
    }

    /// <summary>
    /// Cuts the theme song into <paramref name="output"/> from the first of the plan's spots that isn't silent.
    /// Returns the spot used, or why none worked.
    /// </summary>
    public async Task<(Stretch? At, string? Error)> CutAsync(ThemePlan plan, string output, CancellationToken ct)
    {
        string? ffmpeg = _mediaEncoder.EncoderPath;
        if (string.IsNullOrEmpty(ffmpeg) || !File.Exists(ffmpeg))
        {
            return (null, "Jellyfin's FFmpeg wasn't found. Check Dashboard → Playback → Transcoding → FFmpeg path.");
        }

        string work = Path.GetDirectoryName(output)!;
        Directory.CreateDirectory(work);
        string? error = null;
        foreach (var spot in plan.Spots.Take(4))
        {
            ct.ThrowIfCancellationRequested();
            // Only a picked moment is used as it is, silent or not; the plugin's own guesses must have music in them.
            if (plan.From != "picked")
            {
                var (exit, measured) = await PosterMaker.RunAsync(ffmpeg, work, ThemeSongPlanner.LoudnessArgs(plan.Source.Path, plan.AudioIndex, spot), ct).ConfigureAwait(false);
                double? volume = ThemeSongPlanner.MeanVolume(measured);
                if (exit != 0 || volume is null)
                {
                    error = exit == -1 ? "FFmpeg took too long and was stopped." : "FFmpeg couldn't read the sound: " + PosterMaker.LastLine(measured);
                    continue;
                }

                if (volume < ThemeSongPlanner.QuietestMeanVolume)
                {
                    error = "It's silent where the theme song would be.";
                    continue;
                }
            }

            var (made, log) = await PosterMaker.RunAsync(ffmpeg, work, ThemeSongPlanner.SongArgs(plan.Source.Path, plan.AudioIndex, spot, output), ct).ConfigureAwait(false);
            if (made == 0 && File.Exists(output) && new FileInfo(output).Length > 1000)
            {
                return (spot, null);
            }

            _logger.LogWarning("Animated Film Posters: FFmpeg couldn't make a theme song from {Path} (exit {Exit}): {Error}", plan.Source.Path, made, log);
            error = made == -1 ? "FFmpeg took too long and was stopped." : "FFmpeg couldn't make the theme song: " + PosterMaker.LastLine(log);
        }

        return (null, error ?? "There was nowhere to cut it from.");
    }

    /// <summary>Makes a title's theme song and puts it in its folder. Returns null when it worked, otherwise why not.</summary>
    public async Task<string?> MakeForAsync(BaseItem item, PluginConfiguration config, CancellationToken ct, ThemePlan? picked = null)
    {
        string? error = await MakeOneAsync(item, config, picked, ct).ConfigureAwait(false);
        _store.Update(s =>
        {
            if (error is null)
            {
                s.ThemeFailures.Remove(item.Id);
            }
            else
            {
                s.ThemeFailures[item.Id] = new PosterFailure { ItemId = item.Id, Title = item.Name, Reason = error, Utc = DateTime.UtcNow };
            }
        });
        return error;
    }

    private async Task<string?> MakeOneAsync(BaseItem item, PluginConfiguration config, ThemePlan? picked, CancellationToken ct)
    {
        var (folder, error) = FolderFor(item);
        if (folder is null)
        {
            return error;
        }

        var record = _store.Read(s => s.ThemeSongs.GetValueOrDefault(item.Id));
        if (HasOwnTheme(folder, record))
        {
            return "It has a theme song of its own already, which is kept.";
        }

        ThemePlan? plan = picked;
        if (plan is null)
        {
            // A theme song picked by hand before is made again from the same spot.
            if (record is { From: "picked" } && _libraryManager.GetItemById(record.SourceId) is BaseItem source && PosterService.CantMake(source) is null)
            {
                plan = new ThemePlan(source, AudioIndex(source), new[] { new Stretch(record.Start, record.Seconds) }, "picked");
            }
            else
            {
                (plan, error) = await PlanAsync(item, Math.Clamp(config.ThemeSeconds, 10, 90), ct).ConfigureAwait(false);
                if (plan is null)
                {
                    return error;
                }
            }
        }

        string temp = Path.Combine(_store.ThemeWorkFolder, item.Id.ToString("N") + ".mp3");
        try
        {
            var (at, cutError) = await CutAsync(plan, temp, ct).ConfigureAwait(false);
            if (at is null)
            {
                return cutError;
            }

            return await PutInAsync(item, folder, temp, plan.Source, at, plan.From).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { }
        }
    }

    // Copies a finished theme song into the title's folder and tells Jellyfin to look again, so it plays.
    private async Task<string?> PutInAsync(BaseItem item, string folder, string made, BaseItem source, Stretch at, string from)
    {
        string target = Path.Combine(folder, FileName);
        string partial = Path.Combine(folder, ".theme.mp3.partial");
        try
        {
            File.Copy(made, partial, overwrite: true);
            File.Move(partial, target, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(partial); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            _logger.LogWarning(ex, "Animated Film Posters: couldn't write {Path}", target);
            return "Jellyfin can't write to its folder (is the media folder read-only?).";
        }

        _store.Update(s => s.ThemeSongs[item.Id] = new ThemeSongRecord
        {
            ItemId = item.Id,
            Title = item.Name,
            Path = target,
            Sha256 = Hash(target),
            Bytes = new FileInfo(target).Length,
            MadeUtc = DateTime.UtcNow,
            SourceId = source.Id,
            SourceName = source is Episode e ? PosterService.EpisodeName(e) : source.Name,
            Start = at.Start,
            Seconds = at.Seconds,
            From = from
        });
        await LookAgainAsync(item).ConfigureAwait(false);
        return null;
    }

    // A quick refresh that only looks at the files, so Jellyfin finds (or forgets) the theme song.
    private Task LookAgainAsync(BaseItem item)
    {
        var options = new MetadataRefreshOptions(new DirectoryService(_fileSystem))
        {
            MetadataRefreshMode = MetadataRefreshMode.ValidationOnly,
            ImageRefreshMode = MetadataRefreshMode.ValidationOnly
        };
        _providerManager.QueueRefresh(item.Id, options, RefreshPriority.Low);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Makes theme songs for every title that needs one. One it made already is left as it is, unless
    /// <see cref="RedoAllNextRun"/> is set; one you added yourself is always left.
    /// </summary>
    public async Task RunAsync(IProgress<double>? progress, CancellationToken ct)
    {
        if (!await _running.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return;
        }

        bool redo = RedoAllNextRun;
        RedoAllNextRun = false;
        var summary = new RunSummary { StartedUtc = DateTime.UtcNow };
        try
        {
            var config = Plugin.Instance!.Configuration;
            if (!config.MakeThemeSongs)
            {
                return;
            }

            var titles = Titles(config);
            _logger.LogInformation("Animated Film Posters: checking theme songs for {Count} titles{Redo}", titles.Count, redo ? ", making every one again" : string.Empty);
            int worked = 0;
            double workedSeconds = 0;
            int toMake = redo ? titles.Count : titles.Count(t => !Made(t.Id));
            for (int i = 0; i < titles.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var item = titles[i];
                double? left = worked == 0 ? null : workedSeconds / worked * Math.Max(1, toMake - worked);
                _progress = new RunProgress { Kind = "themes", Total = titles.Count, Done = i, Current = item.Name, SecondsLeft = left };
                if (redo || !Made(item.Id))
                {
                    var began = DateTime.UtcNow;
                    string? error = await MakeForAsync(item, config, ct).ConfigureAwait(false);
                    worked++;
                    workedSeconds += (DateTime.UtcNow - began).TotalSeconds;
                    if (error is null)
                    {
                        summary.Made++;
                    }
                    else
                    {
                        summary.Failed++;
                    }
                }

                progress?.Report(100.0 * (i + 1) / titles.Count);
            }
        }
        catch (OperationCanceledException)
        {
            summary.Cancelled = true;
            throw;
        }
        finally
        {
            summary.FinishedUtc = DateTime.UtcNow;
            _store.Update(s => s.LastThemeRun = summary);
            _progress = null;
            _running.Release();
            _logger.LogInformation("Animated Film Posters: theme songs made {Made}, failed {Failed}", summary.Made, summary.Failed);
        }
    }

    // Whether it made this title's theme song and it's still there, unchanged. One that failed for a reason that
    // lasts (its own theme, a shared folder) counts too, so a nightly run doesn't try it again.
    private bool Made(Guid itemId)
    {
        var (record, failure) = _store.Read(s => (s.ThemeSongs.GetValueOrDefault(itemId), s.ThemeFailures.GetValueOrDefault(itemId)));
        if (record is not null)
        {
            return File.Exists(record.Path);
        }

        return failure is not null && (failure.Reason.StartsWith("It has a theme song", StringComparison.Ordinal) || failure.Reason.StartsWith("It shares its folder", StringComparison.Ordinal));
    }

    /// <summary>Makes theme songs for new titles, like the posters. Returns false when another run is going.</summary>
    public async Task<bool> MakeNewAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var config = Plugin.Instance!.Configuration;
        if (!config.MakeThemeSongs || ids.Count == 0)
        {
            return true;
        }

        if (!await _running.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return false;
        }

        try
        {
            var wanted = ids.ToHashSet();
            var titles = Titles(config).Where(t => wanted.Contains(t.Id) && !Made(t.Id)).ToList();
            if (titles.Count > PosterService.MostNewTitlesAtOnce)
            {
                return true;
            }

            for (int i = 0; i < titles.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                _progress = new RunProgress { Kind = "themes", Total = titles.Count, Done = i, Current = titles[i].Name };
                await MakeForAsync(titles[i], config, ct).ConfigureAwait(false);
            }

            return true;
        }
        finally
        {
            _progress = null;
            _running.Release();
        }
    }

    /// <summary>
    /// Makes a theme song into the preview file without changing anything: for a title, from a picked film or
    /// episode and time if given, otherwise where it would be made from.
    /// </summary>
    public async Task<(BaseItem? Item, ThemeSongRecord? Info, string? Error)> PreviewAsync(Guid itemId, Guid? sourceId, double? start, double? seconds, CancellationToken ct)
    {
        var config = Plugin.Instance!.Configuration;
        LastPreview = null;
        if (_libraryManager.GetItemById(itemId) is not BaseItem item || item is not (Movie or Series))
        {
            return (null, null, "Pick a film or series.");
        }

        if (FolderFor(item) is { Folder: null } folder)
        {
            return (item, null, folder.Error);
        }

        double length = Math.Clamp(seconds ?? config.ThemeSeconds, 10, 90);
        ThemePlan? plan;
        string? error = null;
        if (start is { } at && at >= 0)
        {
            BaseItem? source = sourceId is { } sid && sid != Guid.Empty ? _libraryManager.GetItemById(sid) : item;
            if (item is Series && (source is not Episode episode || episode.SeriesId != item.Id))
            {
                return (item, null, "Pick one of its episodes to cut it from.");
            }

            if (source is null || PosterService.CantMake(source) is not null)
            {
                return (item, null, "That isn't a video file on this server.");
            }

            var spot = ThemeSongPlanner.Fit(new Stretch(at, length), PosterService.Seconds(source));
            plan = spot is null ? null : new ThemePlan(source, AudioIndex(source), new[] { spot }, "picked");
            error = spot is null ? "It's too short for a theme song." : null;
        }
        else
        {
            (plan, error) = await PlanAsync(item, length, ct).ConfigureAwait(false);
        }

        if (plan is null)
        {
            return (item, null, error);
        }

        var (used, cutError) = await CutAsync(plan, _store.ThemePreviewPath, ct).ConfigureAwait(false);
        if (used is null)
        {
            return (item, null, cutError);
        }

        LastPreview = (item.Id, plan.Source.Id, used, plan.From);
        return (item, new ThemeSongRecord
        {
            ItemId = item.Id,
            Title = item.Name,
            SourceId = plan.Source.Id,
            SourceName = plan.Source is Episode e ? PosterService.EpisodeName(e) : plan.Source.Name,
            Start = used.Start,
            Seconds = used.Seconds,
            From = plan.From,
            Bytes = new FileInfo(_store.ThemePreviewPath).Length
        }, null);
    }

    /// <summary>Puts the last preview in as that title's theme song. A picked one is remembered, so making them all again keeps it.</summary>
    public async Task<(BaseItem? Item, string? Error)> UsePreviewAsync(CancellationToken ct)
    {
        if (LastPreview is not { } last || !File.Exists(_store.ThemePreviewPath))
        {
            return (null, "Make a preview first.");
        }

        if (_libraryManager.GetItemById(last.ItemId) is not BaseItem item || _libraryManager.GetItemById(last.SourceId) is not BaseItem source)
        {
            return (null, "That film or series isn't on the server any more.");
        }

        var (folder, error) = FolderFor(item);
        if (folder is null)
        {
            return (item, error);
        }

        if (HasOwnTheme(folder, _store.Read(s => s.ThemeSongs.GetValueOrDefault(item.Id))))
        {
            return (item, "It has a theme song of its own already, which is kept. Delete its theme.mp3 or theme-music folder first to use this one.");
        }

        string temp = Path.Combine(_store.ThemeWorkFolder, item.Id.ToString("N") + ".mp3");
        Directory.CreateDirectory(_store.ThemeWorkFolder);
        File.Copy(_store.ThemePreviewPath, temp, overwrite: true);
        try
        {
            error = await PutInAsync(item, folder, temp, source, last.At, last.From).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { }
        }

        if (error is null)
        {
            _store.Update(s => s.ThemeFailures.Remove(item.Id));
        }

        ct.ThrowIfCancellationRequested();
        return (item, error);
    }

    /// <summary>
    /// Takes away the theme song it made for a title. A theme.mp3 that was changed or replaced since is yours and stays.
    /// Returns false if it never made one for it.
    /// </summary>
    public async Task<bool> RemoveAsync(Guid itemId)
    {
        var record = _store.Read(s => s.ThemeSongs.GetValueOrDefault(itemId));
        if (record is null)
        {
            return false;
        }

        if (IsOurs(record.Path, record))
        {
            try
            {
                File.Delete(record.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Animated Film Posters: couldn't delete {Path}", record.Path);
                return true;
            }
        }

        _store.Update(s => s.ThemeSongs.Remove(itemId));
        if (_libraryManager.GetItemById(itemId) is BaseItem item)
        {
            await LookAgainAsync(item).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Takes away every theme song it made. Returns how many.</summary>
    public async Task<int> RemoveAllAsync()
    {
        await _running.WaitAsync().ConfigureAwait(false);
        try
        {
            var ids = _store.Read(s => s.ThemeSongs.Keys.ToList());
            int count = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                _progress = new RunProgress { Kind = "themes-remove", Total = ids.Count, Done = i, Current = _store.Read(s => s.ThemeSongs.GetValueOrDefault(ids[i]))?.Title };
                if (await RemoveAsync(ids[i]).ConfigureAwait(false))
                {
                    count++;
                }
            }

            _store.Update(s => s.ThemeFailures.Clear());
            return count;
        }
        finally
        {
            _progress = null;
            _running.Release();
        }
    }
}
