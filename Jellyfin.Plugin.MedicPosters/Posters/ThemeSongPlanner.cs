using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.MedicPosters.Posters;

/// <summary>A stretch of a video: where it starts and how long it is, in seconds.</summary>
public sealed record Stretch(double Start, double Seconds);

/// <summary>A chapter of a video, by name and where it starts.</summary>
public sealed record ChapterMark(string? Name, double Start);

/// <summary>
/// Where in a film or episode a theme song is cut from. Kept apart from FFmpeg and Jellyfin so it can be tested.
/// A series' theme is its opening titles music. A film's is the start of its end credits, which is usually the score.
/// </summary>
public static class ThemeSongPlanner
{
    /// <summary>Shortest and longest theme song.</summary>
    public const double ShortestSeconds = 15, LongestSeconds = 90;

    /// <summary>Quieter than this on average, in dB, and it's taken to be silence rather than music.</summary>
    public const double QuietestMeanVolume = -40;

    // "Opening Credits" is the intro, so the intro names are tried before the credits ones.
    private static readonly Regex IntroName = new(@"\b(intro|opening|theme|title sequence|main titles?|opening credits|titles)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex CreditsName = new(@"\b(end ?credits?|credits?|ending|outro|closing)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Anime chapters are often just "OP" and "ED"; in capitals only, so a chapter called "Ed's story" isn't the credits.
    private static readonly Regex IntroShort = new(@"\bOP\d?\b", RegexOptions.CultureInvariant);

    private static readonly Regex CreditsShort = new(@"\bED\d?\b", RegexOptions.CultureInvariant);

    /// <summary>Whether a chapter's name says it's the opening titles.</summary>
    public static bool IsIntroChapter(string? name) => !string.IsNullOrWhiteSpace(name) && (IntroName.IsMatch(name) || IntroShort.IsMatch(name));

    /// <summary>Whether a chapter's name says it's the end credits (and not the opening credits).</summary>
    public static bool IsCreditsChapter(string? name) => !string.IsNullOrWhiteSpace(name) && !IsIntroChapter(name) && (CreditsName.IsMatch(name) || CreditsShort.IsMatch(name));

    /// <summary>
    /// The opening titles of an episode: its intro marker (from Intro Skipper or another segment provider) if it
    /// has one, otherwise a chapter named like an intro. The whole intro is used, between 15 and 90 seconds.
    /// Null when it has neither.
    /// </summary>
    public static Stretch? Intro(Stretch? introSegment, IReadOnlyList<ChapterMark> chapters, double? runtime)
    {
        if (introSegment is { Seconds: >= 8 } segment)
        {
            return Fit(new Stretch(segment.Start, Math.Clamp(segment.Seconds, ShortestSeconds, LongestSeconds)), runtime);
        }

        var ordered = chapters.OrderBy(c => c.Start).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            if (!IsIntroChapter(ordered[i].Name))
            {
                continue;
            }

            double end = i + 1 < ordered.Count ? ordered[i + 1].Start : runtime ?? ordered[i].Start + LongestSeconds;
            double length = end - ordered[i].Start;
            if (length >= 8)
            {
                return Fit(new Stretch(ordered[i].Start, Math.Clamp(length, ShortestSeconds, LongestSeconds)), runtime);
            }
        }

        return null;
    }

    /// <summary>
    /// The spots to try for a film's theme, best first: where its end credits start (an outro marker, or a chapter
    /// named like the credits), and otherwise a few minutes before the end, where the credits usually are. The next
    /// spots are tried when the first one turns out to be silent.
    /// </summary>
    public static IReadOnlyList<Stretch> FilmSpots(double? runtime, Stretch? outroSegment, IReadOnlyList<ChapterMark> chapters, double seconds)
    {
        var spots = new List<Stretch>();
        if (outroSegment is { } outro)
        {
            spots.Add(new Stretch(outro.Start, seconds));
        }

        if (chapters.Where(c => IsCreditsChapter(c.Name)).OrderBy(c => c.Start).LastOrDefault() is { } credits)
        {
            spots.Add(new Stretch(credits.Start, seconds));
        }

        if (runtime is > 0 and var length)
        {
            // Credits run a few minutes in a film: about 4% of it, and at least two and a half minutes.
            double guess = length - Math.Max(150, length * 0.04);
            spots.Add(new Stretch(guess, seconds));
            spots.Add(new Stretch(guess - 90, seconds));
            spots.Add(new Stretch(guess + 60, seconds));
        }

        return Distinct(spots.Select(s => Fit(s, runtime)).OfType<Stretch>());
    }

    /// <summary>
    /// The spots to try for a series whose episodes have no intro marker or intro chapter: the episode's end credits,
    /// which often play the theme, or failing that the last seconds before the end.
    /// </summary>
    public static IReadOnlyList<Stretch> EpisodeEndSpots(double? runtime, Stretch? outroSegment, IReadOnlyList<ChapterMark> chapters, double seconds)
    {
        var spots = new List<Stretch>();
        if (outroSegment is { } outro)
        {
            spots.Add(new Stretch(outro.Start, seconds));
        }

        if (chapters.Where(c => IsCreditsChapter(c.Name)).OrderBy(c => c.Start).LastOrDefault() is { } credits)
        {
            spots.Add(new Stretch(credits.Start, seconds));
        }

        if (runtime is > 0 and var length)
        {
            spots.Add(new Stretch(length - seconds - 15, seconds));
            spots.Add(new Stretch(length - seconds - 75, seconds));
        }

        return Distinct(spots.Select(s => Fit(s, runtime)).OfType<Stretch>());
    }

    /// <summary>A stretch kept inside the video, or null when the video is too short for it.</summary>
    public static Stretch? Fit(Stretch spot, double? runtime)
    {
        double start = Math.Max(0, spot.Start);
        double length = spot.Seconds;
        if (runtime is > 0 and var total)
        {
            if (total < ShortestSeconds + 1)
            {
                return null;
            }

            length = Math.Min(length, total - 1);
            start = Math.Min(start, total - length - 0.5);
            start = Math.Max(0, start);
        }

        return new Stretch(Math.Round(start, 2), Math.Round(length, 2));
    }

    private static IReadOnlyList<Stretch> Distinct(IEnumerable<Stretch> spots)
    {
        var kept = new List<Stretch>();
        foreach (var s in spots)
        {
            if (kept.All(k => Math.Abs(k.Start - s.Start) > 5))
            {
                kept.Add(s);
            }
        }

        return kept;
    }

    /// <summary>The average loudness in FFmpeg's volumedetect output, in dB; null when there's none.</summary>
    public static double? MeanVolume(string ffmpegOutput)
    {
        var match = Regex.Match(ffmpegOutput ?? string.Empty, @"mean_volume:\s*(-?[0-9.]+|-inf)\s*dB");
        if (!match.Success)
        {
            return null;
        }

        return match.Groups[1].Value == "-inf" ? double.NegativeInfinity : double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    /// <summary>FFmpeg's arguments for measuring how loud a stretch of one sound track is, without decoding the picture.</summary>
    public static IReadOnlyList<string> LoudnessArgs(string path, int? audioIndex, Stretch at) => new List<string>
    {
        "-hide_banner", "-nostdin", "-nostats",
        "-ss", Seconds(at.Start), "-t", Seconds(at.Seconds),
        "-i", path,
        "-map", audioIndex is { } i ? "0:" + i.ToString(CultureInfo.InvariantCulture) : "0:a:0",
        "-vn", "-sn", "-dn",
        "-af", "volumedetect",
        "-f", "null", "-"
    };

    /// <summary>
    /// FFmpeg's arguments for a theme song: one fast seek, the sound alone, faded in and out, evened out to a
    /// steady loudness so every title's theme plays at about the same volume, as a stereo MP3.
    /// </summary>
    public static IReadOnlyList<string> SongArgs(string path, int? audioIndex, Stretch at, string output)
    {
        double fadeOut = Math.Min(3, at.Seconds / 4);
        string filter = string.Create(CultureInfo.InvariantCulture,
            $"afade=t=in:st=0:d=1.5,afade=t=out:st={at.Seconds - fadeOut:0.##}:d={fadeOut:0.##},loudnorm=I=-20:TP=-2:LRA=11,aresample=44100");
        return new List<string>
        {
            "-hide_banner", "-nostdin", "-nostats", "-y",
            "-ss", Seconds(at.Start), "-t", Seconds(at.Seconds),
            "-i", path,
            "-map", audioIndex is { } i ? "0:" + i.ToString(CultureInfo.InvariantCulture) : "0:a:0",
            "-vn", "-sn", "-dn", "-map_metadata", "-1",
            "-af", filter,
            "-ac", "2", "-c:a", "libmp3lame", "-b:a", "160k",
            "-id3v2_version", "3", "-metadata", "comment=" + Mark,
            output
        };
    }

    /// <summary>Written into every theme song it makes, so they can be told apart from ones you added yourself.</summary>
    public const string Mark = "Made by Animated Film Posters";

    private static string Seconds(double s) => s.ToString("0.###", CultureInfo.InvariantCulture);
}
