using System.Security.Cryptography;
using Jellyfin.Plugin.MedicPosters.Posters;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;

namespace MedicPosters.Tests;

/// <summary>Where theme songs are cut from, where they go, and that only its own are ever touched.</summary>
public sealed class ThemeSongTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("medic-themes-tests-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static readonly IReadOnlyList<ChapterMark> NoChapters = Array.Empty<ChapterMark>();

    [Theory]
    [InlineData("Intro", true)]
    [InlineData("Opening", true)]
    [InlineData("Opening Credits", true)]
    [InlineData("OP", true)]
    [InlineData("Main Titles", true)]
    [InlineData("Chapter 2", false)]
    [InlineData("The Operation", false)]
    public void Intro_chapters_are_known_by_name(string name, bool intro) =>
        Assert.Equal(intro, ThemeSongPlanner.IsIntroChapter(name));

    [Theory]
    [InlineData("End Credits", true)]
    [InlineData("Credits", true)]
    [InlineData("Ending", true)]
    [InlineData("ED", true)]
    [InlineData("Opening Credits", false)]
    [InlineData("Ed's story", false)]
    [InlineData("Chapter 12", false)]
    public void Credits_chapters_are_known_by_name(string name, bool credits) =>
        Assert.Equal(credits, ThemeSongPlanner.IsCreditsChapter(name));

    [Fact]
    public void A_series_intro_marker_is_used_whole()
    {
        var intro = ThemeSongPlanner.Intro(new Stretch(62, 48), NoChapters, 1800);
        Assert.Equal(new Stretch(62, 48), intro);
    }

    [Fact]
    public void A_very_long_or_short_intro_is_kept_between_15_and_90_seconds()
    {
        Assert.Equal(90, ThemeSongPlanner.Intro(new Stretch(0, 300), NoChapters, 1800)!.Seconds);
        Assert.Equal(15, ThemeSongPlanner.Intro(new Stretch(30, 10), NoChapters, 1800)!.Seconds);
        // Too short to be an intro at all.
        Assert.Null(ThemeSongPlanner.Intro(new Stretch(30, 3), NoChapters, 1800));
    }

    [Fact]
    public void Without_a_marker_an_intro_chapter_runs_to_the_next_chapter()
    {
        var chapters = new[] { new ChapterMark("Cold open", 0), new ChapterMark("Opening", 95), new ChapterMark("Part 1", 160) };
        Assert.Equal(new Stretch(95, 65), ThemeSongPlanner.Intro(null, chapters, 2600));
    }

    [Fact]
    public void An_episode_with_no_intro_marker_or_chapter_has_no_intro()
    {
        Assert.Null(ThemeSongPlanner.Intro(null, new[] { new ChapterMark("Chapter 1", 0), new ChapterMark("Chapter 2", 600) }, 2600));
    }

    [Fact]
    public void A_films_credits_marker_comes_first_then_a_credits_chapter_then_a_guess()
    {
        var spots = ThemeSongPlanner.FilmSpots(7200, new Stretch(6700, 400), new[] { new ChapterMark("End Credits", 6800) }, 30);
        Assert.Equal(6700, spots[0].Start);
        Assert.Equal(6800, spots[1].Start);
        Assert.All(spots, s => Assert.Equal(30, s.Seconds));
        Assert.True(spots.Count >= 3);
    }

    [Fact]
    public void Without_markers_a_film_is_cut_a_few_minutes_before_its_end()
    {
        // A two hour film: credits taken to start 4% (288 seconds) before the end.
        var spots = ThemeSongPlanner.FilmSpots(7200, null, NoChapters, 30);
        Assert.Equal(7200 - 288, spots[0].Start);
        // A short one: at least two and a half minutes before the end.
        Assert.Equal(1800 - 150, ThemeSongPlanner.FilmSpots(1800, null, NoChapters, 30)[0].Start);
        Assert.All(spots, s => Assert.True(s.Start + s.Seconds < 7200));
    }

    [Fact]
    public void A_film_with_no_known_length_and_no_markers_has_nowhere_to_cut_from()
    {
        Assert.Empty(ThemeSongPlanner.FilmSpots(null, null, NoChapters, 30));
    }

    [Fact]
    public void Spots_stay_inside_the_video()
    {
        Assert.Equal(new Stretch(69.5, 30), ThemeSongPlanner.Fit(new Stretch(95, 30), 100));
        Assert.Equal(new Stretch(0, 30), ThemeSongPlanner.Fit(new Stretch(-20, 30), 100));
        Assert.Null(ThemeSongPlanner.Fit(new Stretch(0, 30), 10));
    }

    [Fact]
    public void An_episode_without_an_intro_is_cut_from_its_end()
    {
        var spots = ThemeSongPlanner.EpisodeEndSpots(1500, null, NoChapters, 30);
        Assert.Equal(1500 - 45, spots[0].Start);
    }

    [Theory]
    [InlineData("[Parsed_volumedetect_0 @ 0x1] mean_volume: -23.4 dB\n[Parsed_volumedetect_0 @ 0x1] max_volume: -4.0 dB", -23.4)]
    [InlineData("mean_volume: -91.0 dB", -91.0)]
    public void The_loudness_is_read_from_ffmpeg(string output, double mean) =>
        Assert.Equal(mean, ThemeSongPlanner.MeanVolume(output));

    [Fact]
    public void No_loudness_when_ffmpeg_printed_none() => Assert.Null(ThemeSongPlanner.MeanVolume("Output file is empty"));

    [Fact]
    public void A_theme_song_is_cut_from_one_sound_track_without_the_picture_and_marked_as_its_own()
    {
        var args = ThemeSongPlanner.SongArgs("/films/Alien/Alien.mkv", 2, new Stretch(6912.5, 30), "out.mp3");
        Assert.Equal("6912.5", args[args.ToList().IndexOf("-ss") + 1]);
        Assert.Equal("30", args[args.ToList().IndexOf("-t") + 1]);
        Assert.Equal("0:2", args[args.ToList().IndexOf("-map") + 1]);
        Assert.Contains("-vn", args);
        Assert.Contains("libmp3lame", args);
        Assert.Contains("comment=" + ThemeSongPlanner.Mark, args);
        Assert.Contains(args, a => a.StartsWith("afade=t=in", StringComparison.Ordinal) && a.Contains("afade=t=out:st=27:d=3", StringComparison.Ordinal));
        Assert.Equal("out.mp3", args[^1]);
    }

    [Fact]
    public void Without_a_known_sound_track_the_first_is_used()
    {
        var args = ThemeSongPlanner.LoudnessArgs("/films/a.mkv", null, new Stretch(10, 30));
        Assert.Equal("0:a:0", args[args.ToList().IndexOf("-map") + 1]);
    }

    [Fact]
    public void A_film_in_its_own_folder_gets_its_theme_there()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "Alien (1979)")).FullName;
        var film = new Movie { Path = Path.Combine(folder, "Alien.mkv") };
        Assert.Equal((folder, null), ThemeSongService.FolderFor(film));
    }

    [Fact]
    public void A_film_sharing_its_folder_or_a_stream_gets_none()
    {
        var shared = new Movie { Path = Path.Combine(_root, "Alien.mkv"), IsInMixedFolder = true };
        Assert.Null(ThemeSongService.FolderFor(shared).Folder);
        Assert.Contains("shares its folder", ThemeSongService.FolderFor(shared).Error, StringComparison.Ordinal);
        Assert.Null(ThemeSongService.FolderFor(new Movie { Path = "http://iptv.example/film.ts" }).Folder);
        Assert.Null(ThemeSongService.FolderFor(new Movie()).Folder);
    }

    [Fact]
    public void A_series_gets_its_theme_in_its_own_folder()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "Firefly")).FullName;
        Assert.Equal(folder, ThemeSongService.FolderFor(new Series { Path = folder }).Folder);
        Assert.Null(ThemeSongService.FolderFor(new Series { Path = Path.Combine(_root, "Gone") }).Folder);
        Assert.Null(ThemeSongService.FolderFor(new Video { Path = Path.Combine(folder, "home.mkv") }).Folder);
    }

    [Fact]
    public void A_theme_song_you_put_there_is_yours_and_is_kept()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "Mine")).FullName;
        Assert.False(ThemeSongService.HasOwnTheme(folder, null));

        File.WriteAllBytes(Path.Combine(folder, "Theme.flac"), new byte[] { 1, 2, 3 });
        Assert.True(ThemeSongService.HasOwnTheme(folder, null));

        string other = Directory.CreateDirectory(Path.Combine(_root, "Other")).FullName;
        Directory.CreateDirectory(Path.Combine(other, "theme-music"));
        Assert.False(ThemeSongService.HasOwnTheme(other, null));
        File.WriteAllBytes(Path.Combine(other, "theme-music", "song.mp3"), new byte[] { 1 });
        Assert.True(ThemeSongService.HasOwnTheme(other, null));
    }

    [Fact]
    public void Only_its_own_unchanged_theme_song_counts_as_ours()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "Ours")).FullName;
        string path = Path.Combine(folder, ThemeSongService.FileName);
        byte[] song = new byte[2048];
        Random.Shared.NextBytes(song);
        File.WriteAllBytes(path, song);
        var record = new ThemeSongRecord { Path = path, Bytes = song.Length, Sha256 = Convert.ToHexString(SHA256.HashData(song)) };

        Assert.True(ThemeSongService.IsOurs(path, record));
        Assert.False(ThemeSongService.HasOwnTheme(folder, record));

        // Replaced by hand with another file of the same size: it's yours now.
        song[0] ^= 0xff;
        File.WriteAllBytes(path, song);
        Assert.False(ThemeSongService.IsOurs(path, record));
        Assert.True(ThemeSongService.HasOwnTheme(folder, record));
        Assert.False(ThemeSongService.IsOurs(path, null));
    }
}
