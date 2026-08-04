using CinemaAtlas.Core;

namespace CinemaAtlas.Tests;

public sealed class LocalScanTests
{
    [Fact]
    public async Task Scan_auto_binds_exact_match_and_queues_ambiguous_match_without_duplicates()
    {
        var root = Path.Combine(Path.GetTempPath(), "CinemaAtlasTests", Guid.NewGuid().ToString("N"));
        var mediaRoot = Path.Combine(root, "media");
        Directory.CreateDirectory(mediaRoot);
        try
        {
            var database = new CinemaDatabase(root);
            var service = new CatalogService(database);
            await service.InitializeAsync();

            var inception = new MediaWork
            {
                TitleZh = "Inception",
                OriginalTitle = "Inception",
                Year = 2010,
                ExternalIds = new(StringComparer.OrdinalIgnoreCase) { ["IMDb"] = "tt1375666" }
            };
            var twin2020 = new MediaWork { TitleZh = "Twin", OriginalTitle = "Twin", Year = 2020 };
            var twin2018 = new MediaWork { TitleZh = "Twin", OriginalTitle = "Twin", Year = 2018 };
            await database.UpsertWorkAsync(inception);
            await database.UpsertWorkAsync(twin2020);
            await database.UpsertWorkAsync(twin2018);

            var exactPath = Path.Combine(mediaRoot, "Inception.2010.tt1375666.1080p.mkv");
            var ambiguousPath = Path.Combine(mediaRoot, "Twin.2019.1080p.mkv");
            File.WriteAllText(exactPath, "test");
            File.WriteAllText(ambiguousPath, "test");

            var firstScan = await service.ScanFolderAsync(mediaRoot);

            Assert.Equal(2, firstScan.FilesFound);
            Assert.Equal(1, firstScan.BoundFiles);
            Assert.Equal(1, firstScan.ReviewItems);
            Assert.Empty((await database.GetWorkAsync(twin2020.Id))!.Files);
            Assert.Single(firstScan.PendingMatches!);
            Assert.Contains(firstScan.PendingMatches![0].Candidates, x => x.WorkId == twin2020.Id);

            var secondScan = await service.ScanFolderAsync(mediaRoot);
            Assert.Equal(0, secondScan.BoundFiles);
            Assert.Single((await database.GetWorkAsync(inception.Id))!.Files);

            Assert.Equal(1, await service.BindFilesAsync(twin2020.Id, [ambiguousPath]));
            Assert.Equal(0, await service.BindFilesAsync(twin2020.Id, [ambiguousPath]));
            Assert.Single((await database.GetWorkAsync(twin2020.Id))!.Files);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Scan_creates_series_for_episode_file_and_preserves_imdb_id()
    {
        var root = Path.Combine(Path.GetTempPath(), "CinemaAtlasTests", Guid.NewGuid().ToString("N"));
        var mediaRoot = Path.Combine(root, "media");
        Directory.CreateDirectory(mediaRoot);
        try
        {
            var database = new CinemaDatabase(root);
            var service = new CatalogService(database);
            await service.InitializeAsync();
            var path = Path.Combine(mediaRoot, "Demo.Show.S01E02.2024.tt7654321.mkv");
            File.WriteAllText(path, "test");

            var result = await service.ScanFolderAsync(mediaRoot);
            var work = (await service.GetWorksAsync()).Single();

            Assert.Equal(1, result.NewWorks);
            Assert.Equal(1, result.BoundFiles);
            Assert.Equal(MediaKind.Series, work.Kind);
            Assert.Equal("tt7654321", work.ExternalIds["IMDb"]);
            Assert.Equal(1, work.SeasonCount);
            Assert.Equal(1, work.EpisodeCount);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
