using Jellyfin.Plugin.MedicPosters.Configuration;
using Jellyfin.Plugin.MedicPosters.Posters;

namespace MedicPosters.Tests;

/// <summary>Darkening, still pictures and per-moment zoom, which the Library Cover Maker page has too.</summary>
public class WebAppMatchTests
{
    private static string Graph(PosterSpec spec, params Clip[] clips)
    {
        var args = PosterMaker.BuildArgs(clips, spec, "out.gif");
        return args[args.ToList().IndexOf("-filter_complex") + 1];
    }

    [Fact]
    public void The_picture_is_only_darkened_when_asked_for()
    {
        var clip = new Clip("a.mkv", 10, false);
        Assert.DoesNotContain("drawbox", Graph(PosterSpec.From(new PluginConfiguration()), clip));
        var dark = Graph(PosterSpec.From(new PluginConfiguration { Dim = 25 }), clip);
        Assert.Contains("drawbox=x=0:y=0:w=iw:h=ih:color=black@0.25:t=fill,ass=", dark);
        Assert.Equal(0.7, PosterSpec.CoverFrom(new PluginConfiguration { CoverDim = 300 }).Dim);
        Assert.Equal(0, PosterSpec.CoverFrom(new PluginConfiguration { Dim = 30 }).Dim);
    }

    [Fact]
    public void A_still_is_one_frame_of_the_first_moment_with_no_fades()
    {
        var spec = PosterSpec.From(new PluginConfiguration { Still = true, Moments = 4, FadeBetween = true, FadeEnd = true });
        Assert.Equal((1, 1, false, false), (spec.Moments, spec.Frames, spec.FadeBetween, spec.FadeEnd));
        var args = PosterMaker.BuildArgs(new[] { new Clip("a.mkv", 10, false), new Clip("b.mkv", 20, false) }, spec, "out.gif").ToList();
        Assert.Single(args, a => a == "-i");
        Assert.Equal("1", args[args.IndexOf("-frames:v") + 1]);
        Assert.DoesNotContain("fade=", args[args.IndexOf("-filter_complex") + 1]);
        Assert.False(PosterSpec.CoverFrom(new PluginConfiguration { Still = true }).Still);
        Assert.True(PosterSpec.CoverFrom(new PluginConfiguration { CoverStill = true }).Still);
    }

    [Fact]
    public void A_picked_moment_can_be_zoomed_and_moved()
    {
        var spec = PosterSpec.From(new PluginConfiguration());
        Assert.Contains("scale=240:360:force_original_aspect_ratio=increase,crop=240:360,setsar", Graph(spec, new Clip("a.mkv", 1, false)));
        var moved = PosterService.Framed(new Clip("a.mkv", 1, false), new PosterCustomMoment { Zoom = 150, X = 0, Y = 100 });
        Assert.Contains("scale=360:540:force_original_aspect_ratio=increase,crop=240:360:(iw-ow)*0:(ih-oh)*1,setsar", Graph(spec, moved));
        var wild = PosterService.Framed(new Clip("a.mkv", 1, false), new PosterCustomMoment { Zoom = 900, X = -5, Y = 30 });
        Assert.Equal((3.0, 0.0, 0.3), (wild.Zoom, wild.X, wild.Y));
    }

    [Fact]
    public void Zoom_and_position_are_tidied_when_saved()
    {
        var film = Guid.NewGuid();
        var sent = new[] { new PosterCustom { ItemId = film.ToString(), Moments = new[] { new PosterCustomMoment { ItemId = film.ToString(), Start = 5, Zoom = 50, X = 140, Y = -3 } } } };
        var m = Jellyfin.Plugin.MedicPosters.Api.PostersController.Custom(sent, new HashSet<Guid>()).Single().Moments.Single();
        Assert.Equal((100, 100, 0), (m.Zoom, m.X, m.Y));
    }
}
