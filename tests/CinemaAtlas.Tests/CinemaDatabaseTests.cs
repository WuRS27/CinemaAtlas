using CinemaAtlas.Core;

namespace CinemaAtlas.Tests;

public sealed class CinemaDatabaseTests
{
    [Fact]
    public async Task Online_work_is_stored_without_local_file()
    {
        var root = CreateTempRoot();
        try
        {
            var database = new CinemaDatabase(root);
            await database.InitializeAsync();
            var work = new MediaWork
            {
                TitleZh = "没有本地文件的电影", OriginalTitle = "Online Only Movie", PrimarySource = "测试",
                ExternalIds = new() { ["IMDb"] = "tt1234567" }
            };
            await database.UpsertWorkAsync(work);

            var loaded = await database.GetWorkAsync(work.Id);

            Assert.NotNull(loaded);
            Assert.Equal("没有本地文件的电影", loaded!.TitleZh);
            Assert.Equal(LocalAvailability.None, loaded.Availability);
            Assert.Equal("tt1234567", loaded.ExternalIds["IMDb"]);
        }
        finally { DeleteTempRoot(root); }
    }

    [Fact]
    public async Task Series_hierarchy_and_episode_personal_stats_are_persisted()
    {
        var root = CreateTempRoot();
        try
        {
            var database = new CinemaDatabase(root);
            await database.InitializeAsync();
            var work = new MediaWork { Kind = MediaKind.Series, TitleZh = "测试电视剧", OriginalTitle = "Test Series" };
            await database.UpsertWorkAsync(work);
            var season = new Season { WorkId = work.Id, Number = 1, TitleZh = "第 1 季" };
            await database.UpsertSeasonAsync(season);
            var episode = new Episode { SeasonId = season.Id, Number = 2, TitleZh = "第二集" };
            await database.UpsertEpisodeAsync(episode);
            await database.RecordPlayAsync(work.Id, episode.Id, true, 1_800);

            var loaded = await database.GetWorkAsync(work.Id);
            var aggregate = await database.GetPersonalStatsAsync();
            var byEpisode = await database.GetPersonalStatsByEpisodeAsync();

            Assert.Equal(1, loaded!.SeasonCount);
            Assert.Equal(1, loaded.EpisodeCount);
            Assert.Equal(episode.Id, loaded.Seasons[0].Episodes[0].Id);
            Assert.Equal(1, aggregate.Single(x => x.WorkId == work.Id).CompletedCount);
            Assert.Equal(1, byEpisode.Single(x => x.WorkId == work.Id).PlayCount);
        }
        finally { DeleteTempRoot(root); }
    }

    [Fact]
    public async Task Rich_work_metadata_and_images_survive_roundtrip()
    {
        var root = CreateTempRoot();
        try
        {
            var database = new CinemaDatabase(root);
            await database.InitializeAsync();
            var work = new MediaWork
            {
                Kind = MediaKind.Movie,
                TitleZh = "\u8BE6\u7EC6\u7535\u5F71",
                OriginalTitle = "Detailed Movie",
                ReleaseDate = new DateOnly(2024, 5, 6),
                BackdropUrl = "https://image.tmdb.org/t/p/w1280/backdrop.jpg",
                PosterUrl = "https://image.tmdb.org/t/p/w500/poster.jpg",
                TaglineZh = "\u4E00\u53E5\u8BDD",
                RuntimeMinutes = 148,
                StatusZh = "\u5DF2\u4E0A\u6620",
                OriginalStatus = "Released"
            };
            await database.UpsertWorkAsync(work);

            var loaded = await database.GetWorkAsync(work.Id);

            Assert.NotNull(loaded);
            Assert.Equal(work.ReleaseDate, loaded!.ReleaseDate);
            Assert.Equal(work.BackdropUrl, loaded.BackdropUrl);
            Assert.Equal(work.PosterUrl, loaded.PosterUrl);
            Assert.Equal(work.TaglineZh, loaded.TaglineZh);
            Assert.Equal(work.RuntimeMinutes, loaded.RuntimeMinutes);
            Assert.Equal(work.StatusZh, loaded.StatusZh);
            Assert.Equal(work.OriginalStatus, loaded.OriginalStatus);
        }
        finally { DeleteTempRoot(root); }
    }

    private static string CreateTempRoot() => Path.Combine(Path.GetTempPath(), "CinemaAtlasTests", Guid.NewGuid().ToString("N"));
    private static void DeleteTempRoot(string root) { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
}
