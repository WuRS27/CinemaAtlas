using System.Net;
using System.Text;
using CinemaAtlas.Core;

namespace CinemaAtlas.Tests;

public sealed class MetadataProviderTests
{
    [Fact]
    public async Task Douban_source_parses_work_page_and_normalizes_subject_link()
    {
        const string html = """
            <html>
              <head>
                <meta property="og:title" content="盗梦空间 Inception (豆瓣)" />
                <meta property="og:image" content="//img.example/poster.jpg" />
                <meta property="og:description" content="简短介绍" />
                <meta property="og:url" content="https://movie.douban.com/subject/3541415/" />
              </head>
              <body>
                <span property="v:itemreviewed">盗梦空间 Inception</span>
                <span property="v:summary">完整&amp;中文简介</span>
                <span property="v:initialReleaseDate" content="2010-07-16">2010-07-16(美国)</span>
                <span property="v:runtime" content="148">148分钟</span>
                <span property="v:genre">剧情</span>
                <span property="v:genre">科幻</span>
                <span property="v:country">美国</span>
                <strong property="v:average">8.8</strong>
                <span property="v:votes">12345人评价</span>
                <script type="application/ld+json">{"@context":"https://schema.org","name":"盗梦空间","image":"https://img.example/json.jpg","datePublished":"2010-07-16","aggregateRating":{"ratingValue":"8.8","ratingCount":"12345"}}</script>
              </body>
            </html>
            """;
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html, Encoding.UTF8, "text/html")
        }));
        var source = new DoubanMetadataSource(client);

        var work = await source.GetWorkAsync("https://movie.douban.com/subject/3541415/?from=search", MediaKind.Movie);

        Assert.NotNull(work);
        Assert.Equal("盗梦空间", work!.TitleZh);
        Assert.Equal("Inception", work.OriginalTitle);
        Assert.Equal("https://img.example/poster.jpg", work.PosterUrl);
        Assert.Equal("完整&中文简介", work.SynopsisZh);
        Assert.Equal(new DateOnly(2010, 7, 16), work.ReleaseDate);
        Assert.Equal(148, work.RuntimeMinutes);
        Assert.Equal(["剧情", "科幻"], work.Genres);
        Assert.Equal("8.8", work.LocalizedFields.Single(x => x.FieldName == "douban_rating").ChineseValue);
        Assert.Equal("12345", work.LocalizedFields.Single(x => x.FieldName == "douban_votes").ChineseValue);
        Assert.Equal("3541415", work.ExternalIds["豆瓣"]);
        Assert.Equal("3541415", DoubanMetadataSource.NormalizeSubjectId("3541415"));
    }

    [Fact]
    public async Task Douban_source_returns_null_for_blocked_page()
    {
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("captcha")
        }));
        var source = new DoubanMetadataSource(client);

        var work = await source.GetWorkAsync("1234567", MediaKind.Movie);

        Assert.Null(work);
    }

    [Fact]
    public async Task Remote_person_can_be_previewed_then_imported_without_local_file()
    {
        var root = Path.Combine(Path.GetTempPath(), "CinemaAtlasTests", Guid.NewGuid().ToString("N"));
        try
        {
            var source = new FakeMetadataSource();
            var service = new CatalogService(new CinemaDatabase(root), [source]);
            await service.InitializeAsync();

            var people = await service.SearchPeopleAsync("测试导演");
            var credits = await service.GetPersonCreditsAsync(people.Single().Person, CreditRole.Director);
            var import = await service.ImportPersonWorksAsync(credits);
            var works = await service.GetWorksAsync();

            Assert.Single(people);
            Assert.Single(credits);
            Assert.Equal(1, import.WorksImported);
            Assert.Equal(LocalAvailability.None, works.Single().Availability);
            Assert.Equal("在线测试电影", works.Single().TitleZh);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Import_hydrates_person_work_metrics_and_series_hierarchy()
    {
        var root = Path.Combine(Path.GetTempPath(), "CinemaAtlasTests", Guid.NewGuid().ToString("N"));
        try
        {
            var source = new HydratingFakeSource();
            var service = new CatalogService(new CinemaDatabase(root), [source]);
            await service.InitializeAsync();

            var person = (await service.SearchPeopleAsync("hydrated")).Single().Person;
            var details = await service.GetPersonDetailsAsync(person);
            var credits = await service.GetPersonCreditsAsync(details ?? person, CreditRole.Director);
            var import = await service.ImportPersonWorksAsync(credits);
            var work = (await service.GetWorksAsync()).Single();

            Assert.Equal("Hydrated biography", details?.BiographyZh);
            Assert.Equal(1, import.WorksImported);
            Assert.Equal(1, import.MetricsImported);
            Assert.Equal("Hydrated summary", work.SynopsisZh);
            Assert.Contains("Drama", work.Genres);
            Assert.Equal(1, work.SeasonCount);
            Assert.Equal(1, work.EpisodeCount);
            Assert.Single(await service.Database.GetMetricsAsync());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Refresh_enriches_an_imdb_placeholder_without_losing_local_file()
    {
        var root = Path.Combine(Path.GetTempPath(), "CinemaAtlasTests", Guid.NewGuid().ToString("N"));
        var filePath = Path.Combine(root, "placeholder.mkv");
        try
        {
            Directory.CreateDirectory(root);
            await File.WriteAllTextAsync(filePath, "test");
            var source = new RefreshableFakeSource();
            var service = new CatalogService(new CinemaDatabase(root), [source]);
            await service.InitializeAsync();
            var work = new MediaWork
            {
                Kind = MediaKind.Movie,
                TitleZh = "\u6A21\u62DF\u5360\u4F4D\u4F5C\u54C1",
                OriginalTitle = "Placeholder",
                PrimarySource = "\u672C\u5730\u626B\u63CF",
                ExternalIds = new(StringComparer.OrdinalIgnoreCase) { [source.Name] = "work-1" }
            };
            await service.Database.UpsertWorkAsync(work);
            Assert.Equal(1, await service.BindFilesAsync(work.Id, [filePath]));

            var refreshed = await service.RefreshWorkAsync(work.Id);

            Assert.NotNull(refreshed);
            Assert.Equal("丰富资料电影", refreshed!.TitleZh);
            Assert.Equal("https://image.example/poster.jpg", refreshed.PosterUrl);
            Assert.Equal("https://image.example/backdrop.jpg", refreshed.BackdropUrl);
            Assert.Equal(1, refreshed.FileCount);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    private sealed class HydratingFakeSource : IMetadataSource, IPersonMetadataSource, ISeriesMetadataSource
    {
        public string Name => "Hydrated";
        public bool IsConfigured => true;

        public Task<IReadOnlyList<PersonSearchResult>> SearchPeopleAsync(string query, CancellationToken ct = default)
        {
            var person = new Person
            {
                NameZh = "Hydrated Director",
                OriginalName = "Hydrated Director",
                PrimarySource = Name,
                ExternalIds = new(StringComparer.OrdinalIgnoreCase) { [Name] = "person-1" }
            };
            return Task.FromResult<IReadOnlyList<PersonSearchResult>>([new(person, 1, "Hydrated Series", Name)]);
        }

        public Task<Person?> GetPersonAsync(Person person, CancellationToken ct = default) =>
            Task.FromResult<Person?>(new Person
            {
                Id = person.Id,
                NameZh = person.NameZh,
                OriginalName = person.OriginalName,
                BiographyZh = "Hydrated biography",
                PrimarySource = Name,
                ExternalIds = new(person.ExternalIds, StringComparer.OrdinalIgnoreCase)
            });

        public Task<IReadOnlyList<PersonCredit>> GetFilmographyAsync(Person person, CreditRole role, CancellationToken ct = default)
        {
            var work = new MediaWork
            {
                Kind = MediaKind.Series,
                TitleZh = "Hydrated Series",
                OriginalTitle = "Hydrated Series",
                PrimarySource = Name,
                ExternalIds = new(StringComparer.OrdinalIgnoreCase) { [Name] = "work-1" }
            };
            return Task.FromResult<IReadOnlyList<PersonCredit>>([new(person, work, new Credit { PersonId = person.Id, WorkId = work.Id, Role = role })]);
        }

        public Task<MediaWork?> GetWorkAsync(string sourceId, MediaKind kind, CancellationToken ct = default)
        {
            var work = new MediaWork
            {
                Kind = kind,
                TitleZh = "Hydrated Series",
                OriginalTitle = "Hydrated Series",
                SynopsisZh = "Hydrated summary",
                Year = 2024,
                Countries = ["United States"],
                Genres = ["Drama"],
                PrimarySource = Name,
                ExternalIds = new(StringComparer.OrdinalIgnoreCase) { [Name] = sourceId },
                LocalizedFields = [new LocalizedFieldValue { FieldName = "tmdb_rating", ChineseValue = "8.4", Source = "TMDb" }]
            };
            return Task.FromResult<MediaWork?>(work);
        }

        public Task<IReadOnlyList<Season>> GetSeasonsAsync(MediaWork work, CancellationToken ct = default)
        {
            var season = new Season { WorkId = work.Id, Number = 1, TitleZh = "Season 1", OriginalTitle = "Season 1" };
            season.Episodes.Add(new Episode { SeasonId = season.Id, Number = 1, TitleZh = "Episode 1", OriginalTitle = "Episode 1" });
            return Task.FromResult<IReadOnlyList<Season>>([season]);
        }
    }

    private sealed class FakeMetadataSource : IMetadataSource
    {
        private readonly Person _person = new()
        {
            NameZh = "测试导演", OriginalName = "Test Director", PrimarySource = "Fake",
            ExternalIds = new(StringComparer.OrdinalIgnoreCase) { ["Fake"] = "person-1" }
        };

        public string Name => "Fake";
        public bool IsConfigured => true;

        public Task<IReadOnlyList<PersonSearchResult>> SearchPeopleAsync(string query, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PersonSearchResult>>([new(_person, 1, "在线测试电影", Name)]);

        public Task<IReadOnlyList<PersonCredit>> GetFilmographyAsync(Person person, CreditRole role, CancellationToken ct = default)
        {
            var work = new MediaWork
            {
                Kind = MediaKind.Movie, TitleZh = "在线测试电影", OriginalTitle = "Online Test Movie", Year = 2024,
                PrimarySource = Name, ExternalIds = new(StringComparer.OrdinalIgnoreCase) { [Name] = "work-1" }
            };
            return Task.FromResult<IReadOnlyList<PersonCredit>>([new(person, work, new Credit { PersonId = person.Id, WorkId = work.Id, Role = role })]);
        }

        public Task<MediaWork?> GetWorkAsync(string sourceId, MediaKind kind, CancellationToken ct = default) => Task.FromResult<MediaWork?>(null);
    }

    private sealed class RefreshableFakeSource : IMetadataSource
    {
        public string Name => "Refreshable";
        public bool IsConfigured => true;
        public Task<IReadOnlyList<PersonSearchResult>> SearchPeopleAsync(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PersonSearchResult>>([]);
        public Task<IReadOnlyList<PersonCredit>> GetFilmographyAsync(Person person, CreditRole role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PersonCredit>>([]);

        public Task<MediaWork?> GetWorkAsync(string sourceId, MediaKind kind, CancellationToken ct = default) =>
            Task.FromResult<MediaWork?>(new MediaWork
            {
                Kind = kind,
                TitleZh = "\u4E30\u5BCC\u8D44\u6599\u7535\u5F71",
                OriginalTitle = "Rich Metadata Movie",
                PosterUrl = "https://image.example/poster.jpg",
                BackdropUrl = "https://image.example/backdrop.jpg",
                SynopsisZh = "\u4E30\u5BCC\u7B80\u4ECB",
                PrimarySource = Name,
                ExternalIds = new(StringComparer.OrdinalIgnoreCase) { [Name] = sourceId }
            });
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _factory;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> factory) => _factory = factory;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_factory(request));
    }
}
