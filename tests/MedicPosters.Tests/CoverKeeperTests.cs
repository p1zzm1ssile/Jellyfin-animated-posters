using Jellyfin.Plugin.MedicPosters.Posters;

namespace MedicPosters.Tests;

public class CoverKeeperTests
{
    [Theory]
    [InlineData("/media/anime/poster.jpg")]
    [InlineData("/media/anime/extras/folder.png")]
    [InlineData("/media/anime-2/folder.jpg")]
    public void A_picture_in_the_librarys_own_folders_came_from_a_scan(string path) =>
        Assert.True(PosterService.InFolders(path, new[] { "/media/anime/", "/media/anime-2" }));

    [Theory]
    [InlineData("/config/root/default/Anime/folder.jpg")]
    [InlineData("/config/metadata/library/0c/0c41907140d802bb58430fed7e2cd79e/poster.png")]
    [InlineData("/media/anime-old/poster.jpg")]
    [InlineData("/media/poster.jpg")]
    [InlineData("")]
    [InlineData(null)]
    public void Any_other_picture_is_left_alone(string? path) =>
        Assert.False(PosterService.InFolders(path, new[] { "/media/anime", "", "/media/anime-2/" }));
}
