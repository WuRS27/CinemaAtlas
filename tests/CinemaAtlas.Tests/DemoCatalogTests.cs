using CinemaAtlas.Core;

namespace CinemaAtlas.Tests;

public sealed class DemoCatalogTests
{
    [Fact]
    public void Demo_catalog_contains_multi_role_person_without_duplicate_work()
    {
        var demo = DemoCatalog.Build();
        var chow = demo.People.Single(x => x.NameZh == "周星驰");
        var chowCredits = demo.Credits.Where(x => x.PersonId == chow.Id).ToList();
        var shaolin = demo.Works.Single(x => x.TitleZh == "少林足球");
        var shaolinRoles = chowCredits.Where(x => x.WorkId == shaolin.Id).Select(x => x.Role).ToHashSet();

        Assert.Contains(CreditRole.Actor, shaolinRoles);
        Assert.Contains(CreditRole.Director, shaolinRoles);
        Assert.Equal(1, demo.Works.Count(x => x.TitleZh == "少林足球"));
    }

    [Fact]
    public async Task Seeding_demo_twice_does_not_duplicate_external_works()
    {
        var root = Path.Combine(Path.GetTempPath(), "CinemaAtlasTests", Guid.NewGuid().ToString("N"));
        try
        {
            var service = new CatalogService(new CinemaDatabase(root));
            await service.InitializeAsync();
            await service.SeedDemoAsync();
            var firstCount = (await service.GetWorksAsync()).Count;
            await service.SeedDemoAsync();
            var second = await service.GetWorksAsync();

            Assert.Equal(firstCount, second.Count);
            Assert.Equal(1, second.Count(x => x.ExternalIds.GetValueOrDefault("IMDb") == "tt0373074"));
            Assert.Contains(second, x => x.OriginalTitle == "Breaking Bad" && x.SeasonCount == 5);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
