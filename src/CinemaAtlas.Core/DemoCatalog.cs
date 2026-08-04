namespace CinemaAtlas.Core;

/// <summary>Offline fixtures validate both catalog entry paths, multi-role people and ranking isolation.</summary>
public static class DemoCatalog
{
    private static readonly IReadOnlyDictionary<string, string> DemoDoubanIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["tt0154506"] = "1294639",
        ["tt0209144"] = "1304447",
        ["tt0482571"] = "1780330",
        ["tt0468569"] = "1851857",
        ["tt1375666"] = "3541415",
        ["tt0816692"] = "1889243",
        ["tt5013056"] = "26942674",
        ["tt15398776"] = "35593344",
        ["tt6751668"] = "27010768",
        ["tt0245429"] = "1291560",
        ["tt5311514"] = "26683290",
        ["tt0903747"] = "10491666",
        ["tt10919420"] = "34812928",
        ["tt0103045"] = "1303037",
        ["tt0286112"] = "1297747",
        ["tt0373074"] = "1291543",
        ["tt0940709"] = "1961963"
    };

    public static (IReadOnlyList<Person> People, IReadOnlyList<MediaWork> Works, IReadOnlyList<Credit> Credits, IReadOnlyList<MetricSnapshot> Metrics) Build()
    {
        var nolan = Person("\u514B\u91CC\u65AF\u6258\u5F17\u00B7\u8BFA\u5170", "Christopher Nolan", "\u5BFC\u6F14\u3001\u7F16\u5267\u548C\u5236\u7247\u4EBA\u3002", "demo-nolan");
        var chow = Person("\u5468\u661F\u9A70", "Stephen Chow", "\u6F14\u5458\u3001\u5BFC\u6F14\u3001\u7F16\u5267\u548C\u5236\u7247\u4EBA\u3002", "demo-stephen-chow");
        var bong = Person("\u5949\u4FCA\u660A", "Bong Joon-ho", "\u97E9\u56FD\u5BFC\u6F14\u548C\u7F16\u5267\u3002", "demo-bong");
        var miyazaki = Person("\u5BAB\u5D0E\u9A8F", "Hayao Miyazaki", "\u65E5\u672C\u52A8\u753B\u5BFC\u6F14\u3001\u7F16\u5267\u548C\u6F2B\u753B\u5BB6\u3002", "demo-miyazaki");
        var shinkai = Person("\u65B0\u6D77\u8BDA", "Makoto Shinkai", "\u65E5\u672C\u52A8\u753B\u5BFC\u6F14\u548C\u7F16\u5267\u3002", "demo-shinkai");
        var gilligan = Person("\u6587\u65AF\u00B7\u5409\u91CC\u6839", "Vince Gilligan", "\u7535\u89C6\u5267\u7F16\u5267\u3001\u5BFC\u6F14\u548C\u5236\u7247\u4EBA\u3002", "demo-gilligan");
        var hwang = Person("\u9EC4\u4E1C\u8D6B", "Hwang Dong-hyuk", "\u97E9\u56FD\u5BFC\u6F14\u3001\u7F16\u5267\u548C\u5236\u7247\u4EBA\u3002", "demo-hwang");
        var people = new[] { nolan, chow, bong, miyazaki, shinkai, gilligan, hwang };
        var works = new List<MediaWork>();
        var credits = new List<Credit>();
        var metrics = new List<MetricSnapshot>();

        AddNolan(works, credits, metrics, nolan);
        AddChow(works, credits, metrics, chow);
        AddWork(works, credits, metrics, bong, new(MediaKind.Movie, "\u5BC4\u751F\u866B", "\uAE30\uC0DD\uCDA9", 2019, ["\u97E9\u56FD"], ["\u5267\u60C5", "\u559C\u5267"], "tt6751668"), CreditRole.Director);
        AddWork(works, credits, metrics, miyazaki, new(MediaKind.Movie, "\u5343\u4E0E\u5343\u5BFB", "\u5343\u3068\u5343\u5C0B\u306E\u795E\u96A0\u3057", 2001, ["\u65E5\u672C"], ["\u52A8\u753B", "\u5947\u5E7B"], "tt0245429"), CreditRole.Director);
        AddWork(works, credits, metrics, shinkai, new(MediaKind.Movie, "\u4F60\u7684\u540D\u5B57\u3002", "\u541B\u306E\u540D\u306F\u3002", 2016, ["\u65E5\u672C"], ["\u52A8\u753B", "\u7231\u60C5", "\u5947\u5E7B"], "tt5311514"), CreditRole.Director);
        AddWork(works, credits, metrics, gilligan, new(MediaKind.Series, "\u7EDD\u547D\u6BD2\u5E08", "Breaking Bad", 2008, ["\u7F8E\u56FD"], ["\u5267\u60C5", "\u72AF\u7F6A"], "tt0903747"), CreditRole.Creator);
        AddWork(works, credits, metrics, hwang, new(MediaKind.Series, "\u9C7F\u9C7C\u6E38\u620F", "\uC624\uC9D5\uC5B4 \uAC8C\uC784", 2021, ["\u97E9\u56FD"], ["\u5267\u60C5", "\u60CA\u609A"], "tt10919420"), CreditRole.Creator);
        return (people, works, credits, metrics);
    }

    private static void AddNolan(List<MediaWork> works, List<Credit> credits, List<MetricSnapshot> metrics, Person person)
    {
        foreach (var spec in new[]
        {
            new WorkSpec(MediaKind.Movie, "\u8FFD\u968F", "Following", 1998, ["\u82F1\u56FD"], ["\u72AF\u7F6A", "\u5267\u60C5"], "tt0154506"),
            new WorkSpec(MediaKind.Movie, "\u8BB0\u5FC6\u788E\u7247", "Memento", 2000, ["\u7F8E\u56FD"], ["\u60AC\u7591", "\u5267\u60C5"], "tt0209144"),
            new WorkSpec(MediaKind.Movie, "\u81F4\u547D\u9B54\u672F", "The Prestige", 2006, ["\u7F8E\u56FD", "\u82F1\u56FD"], ["\u5267\u60C5", "\u60AC\u7591"], "tt0482571"),
            new WorkSpec(MediaKind.Movie, "\u8759\u8760\u4FA0\uFF1A\u9ED1\u6697\u9A91\u58EB", "The Dark Knight", 2008, ["\u7F8E\u56FD", "\u82F1\u56FD"], ["\u52A8\u4F5C", "\u72AF\u7F6A"], "tt0468569"),
            new WorkSpec(MediaKind.Movie, "\u76D7\u68A6\u7A7A\u95F4", "Inception", 2010, ["\u7F8E\u56FD", "\u82F1\u56FD"], ["\u79D1\u5E7B", "\u52A8\u4F5C"], "tt1375666"),
            new WorkSpec(MediaKind.Movie, "\u661F\u9645\u7A7F\u8D8A", "Interstellar", 2014, ["\u7F8E\u56FD", "\u82F1\u56FD"], ["\u79D1\u5E7B", "\u5267\u60C5"], "tt0816692"),
            new WorkSpec(MediaKind.Movie, "\u6566\u523B\u5C14\u514B", "Dunkirk", 2017, ["\u82F1\u56FD", "\u7F8E\u56FD", "\u6CD5\u56FD"], ["\u5267\u60C5", "\u5386\u53F2"], "tt5013056"),
            new WorkSpec(MediaKind.Movie, "\u5965\u672C\u6D77\u9ED8", "Oppenheimer", 2023, ["\u7F8E\u56FD", "\u82F1\u56FD"], ["\u5267\u60C5", "\u4F20\u8BB0"], "tt15398776")
        }) AddWork(works, credits, metrics, person, spec, CreditRole.Director);
    }

    private static void AddChow(List<MediaWork> works, List<Credit> credits, List<MetricSnapshot> metrics, Person person)
    {
        foreach (var item in new[]
        {
            (new WorkSpec(MediaKind.Movie, "\u9003\u5B66\u5A01\u9F99", "Fight Back to School", 1991, ["\u4E2D\u56FD\u9999\u6E2F"], ["\u559C\u5267", "\u52A8\u4F5C"], "tt0103045"), CreditRole.Actor),
            (new WorkSpec(MediaKind.Movie, "\u5C11\u6797\u8DB3\u7403", "Shaolin Soccer", 2001, ["\u4E2D\u56FD\u9999\u6E2F"], ["\u559C\u5267", "\u8FD0\u52A8"], "tt0286112"), CreditRole.Actor),
            (new WorkSpec(MediaKind.Movie, "\u5C11\u6797\u8DB3\u7403", "Shaolin Soccer", 2001, ["\u4E2D\u56FD\u9999\u6E2F"], ["\u559C\u5267", "\u8FD0\u52A8"], "tt0286112"), CreditRole.Director),
            (new WorkSpec(MediaKind.Movie, "\u529F\u592B", "Kung Fu Hustle", 2004, ["\u4E2D\u56FD\u5927\u9646", "\u4E2D\u56FD\u9999\u6E2F"], ["\u559C\u5267", "\u52A8\u4F5C"], "tt0373074"), CreditRole.Actor),
            (new WorkSpec(MediaKind.Movie, "\u529F\u592B", "Kung Fu Hustle", 2004, ["\u4E2D\u56FD\u5927\u9646", "\u4E2D\u56FD\u9999\u6E2F"], ["\u559C\u5267", "\u52A8\u4F5C"], "tt0373074"), CreditRole.Director),
            (new WorkSpec(MediaKind.Movie, "\u957F\u6C5F\u4E03\u53F7", "CJ7", 2008, ["\u4E2D\u56FD\u5927\u9646", "\u4E2D\u56FD\u9999\u6E2F"], ["\u559C\u5267", "\u79D1\u5E7B"], "tt0940709"), CreditRole.Director)
        }) AddWork(works, credits, metrics, person, item.Item1, item.Item2);
    }

    private static MediaWork AddWork(List<MediaWork> works, List<Credit> credits, List<MetricSnapshot> metrics, Person person, WorkSpec spec, CreditRole role)
    {
        var existing = works.FirstOrDefault(x => x.ExternalIds.TryGetValue("IMDb", out var id) && id.Equals(spec.ImdbId, StringComparison.OrdinalIgnoreCase));
        var work = existing ?? new MediaWork
        {
            Kind = spec.Kind, TitleZh = spec.TitleZh, OriginalTitle = spec.OriginalTitle, Year = spec.Year,
            Countries = [.. spec.Countries], Genres = [.. spec.Genres], PrimarySource = "\u6A21\u62DF\u8D44\u6599",
            SourceUrl = $"https://www.imdb.com/title/{spec.ImdbId}/",
            SynopsisZh = $"\u300A{spec.TitleZh}\u300B\u7684\u4E2D\u6587\u6D4B\u8BD5\u7B80\u4ECB\u3002",
            OriginalSynopsis = $"Demo synopsis for {spec.OriginalTitle}.",
            ExternalIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["IMDb"] = spec.ImdbId }
        };
        if (DemoDoubanIds.TryGetValue(spec.ImdbId, out var doubanId)) work.ExternalIds["\u8C46\u74E3"] = doubanId;
        if (existing is null) works.Add(work);
        if (!credits.Any(x => x.PersonId == person.Id && x.WorkId == work.Id && x.Role == role)) credits.Add(new Credit { PersonId = person.Id, WorkId = work.Id, Role = role, BillingOrder = credits.Count(x => x.WorkId == work.Id) + 1 });
        AddMetrics(metrics, work, spec);
        return work;
    }

    private static void AddMetrics(List<MetricSnapshot> metrics, MediaWork work, WorkSpec spec)
    {
        if (metrics.Any(x => x.WorkId == work.Id)) return;
        var age = Math.Max(1, spec.Year - 1990);
        var now = DateTime.UtcNow;
        metrics.AddRange([
            new() { WorkId = work.Id, Kind = MetricKind.ImdbRating, Value = Math.Min(9.9, 7.1 + (age % 20) / 10d), Unit = "\u8BC4\u5206", Source = "IMDb", CapturedAt = now },
            new() { WorkId = work.Id, Kind = MetricKind.ImdbVotes, Value = 10_000 + age * 3_751, Unit = "\u4EBA", Source = "IMDb", CapturedAt = now },
            new() { WorkId = work.Id, Kind = MetricKind.TmdbRating, Value = Math.Min(9.9, 6.8 + (age % 24) / 10d), Unit = "\u8BC4\u5206", Source = "TMDb", CapturedAt = now },
            new() { WorkId = work.Id, Kind = MetricKind.TmdbVotes, Value = 2_000 + age * 1_200, Unit = "\u4EBA", Source = "TMDb", CapturedAt = now },
            new() { WorkId = work.Id, Kind = MetricKind.TmdbPopularity, Value = 20 + age * 2.3, Unit = "\u70ED\u5EA6", Source = "TMDb", CapturedAt = now }
        ]);
        if (spec.Countries.Any(x => x.Contains("\u4E2D\u56FD", StringComparison.Ordinal)))
        {
            metrics.Add(new() { WorkId = work.Id, Kind = MetricKind.DoubanRating, Value = 7.2 + age % 18 / 10d, Unit = "\u8BC4\u5206", Source = "\u8C46\u74E3", CapturedAt = now });
            metrics.Add(new() { WorkId = work.Id, Kind = MetricKind.DoubanVotes, Value = 30_000 + age * 500, Unit = "\u4EBA", Source = "\u8C46\u74E3", CapturedAt = now });
            metrics.Add(new() { WorkId = work.Id, Kind = MetricKind.MaoyanBoxOffice, Value = 80_000_000 + age * 1_500_000, Unit = "\u5143", Source = "\u732B\u773C", Market = "\u4E2D\u56FD\u5927\u9646", CapturedAt = now });
            metrics.Add(new() { WorkId = work.Id, Kind = MetricKind.MaoyanWantToWatch, Value = 20_000 + age * 1_000, Unit = "\u4EBA", Source = "\u732B\u773C", Market = "\u4E2D\u56FD\u5927\u9646", CapturedAt = now });
        }
        if (spec.Countries.Any(x => x == "\u97E9\u56FD"))
        {
            metrics.Add(new() { WorkId = work.Id, Kind = MetricKind.KobisAudience, Value = 100_000 + age * 10_000, Unit = "\u4EBA", Source = "KOBIS", Market = "\u97E9\u56FD", CapturedAt = now });
            metrics.Add(new() { WorkId = work.Id, Kind = MetricKind.KobisBoxOffice, Value = 900_000_000 + age * 5_000_000, Unit = "\u5143", Source = "KOBIS", Market = "\u97E9\u56FD", CapturedAt = now });
        }
    }

    private static Person Person(string nameZh, string originalName, string? bio, string sourceId) => new()
    {
        NameZh = nameZh, OriginalName = originalName, BiographyZh = bio, PrimarySource = "\u6A21\u62DF\u8D44\u6599",
        ExternalIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Demo"] = sourceId }
    };

    private sealed record WorkSpec(MediaKind Kind, string TitleZh, string OriginalTitle, int Year, IReadOnlyList<string> Countries, IReadOnlyList<string> Genres, string ImdbId);
}
