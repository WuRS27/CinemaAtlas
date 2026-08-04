using CinemaAtlas.Core;

namespace CinemaAtlas.Tests;

public sealed class RankingEngineTests
{
    [Fact]
    public void Ranking_uses_latest_snapshot_and_keeps_source_scope()
    {
        var first = new MediaWork { TitleZh = "甲片", ExternalIds = new() { ["IMDb"] = "tt0000001" } };
        var second = new MediaWork { TitleZh = "乙片", ExternalIds = new() { ["IMDb"] = "tt0000002" } };
        var now = DateTime.UtcNow;
        var metrics = new List<MetricSnapshot>
        {
            new() { WorkId = first.Id, Kind = MetricKind.ImdbVotes, Value = 10, Unit = "人", Source = "IMDb", CapturedAt = now.AddDays(-1) },
            new() { WorkId = first.Id, Kind = MetricKind.ImdbVotes, Value = 100, Unit = "人", Source = "IMDb", CapturedAt = now },
            new() { WorkId = second.Id, Kind = MetricKind.ImdbVotes, Value = 50, Unit = "人", Source = "IMDb", CapturedAt = now },
            new() { WorkId = first.Id, Kind = MetricKind.ImdbVotes, Value = 999, Unit = "人", Source = "其他来源", CapturedAt = now }
        };

        var rows = RankingEngine.Build([first, second], metrics, new(MetricKind.ImdbVotes, "IMDb 投票人数", Source: "IMDb"));

        Assert.Equal(2, rows.Count);
        Assert.Equal(first.Id, rows[0].Work.Id);
        Assert.Equal(100, rows[0].Value);
        Assert.DoesNotContain(rows, x => x.Source == "其他来源");
    }

    [Fact]
    public void Ranking_keeps_markets_separate()
    {
        var work = new MediaWork { TitleZh = "测试电影" };
        var rows = RankingEngine.Build([work],
        [
            new() { WorkId = work.Id, Kind = MetricKind.MaoyanBoxOffice, Value = 100, Unit = "元", Source = "猫眼", Market = "中国大陆" },
            new() { WorkId = work.Id, Kind = MetricKind.MaoyanBoxOffice, Value = 900, Unit = "元", Source = "猫眼", Market = "全球" }
        ], new(MetricKind.MaoyanBoxOffice, "猫眼中国大陆票房", Market: "中国大陆"));

        Assert.Single(rows);
        Assert.Equal(100, rows[0].Value);
        Assert.Equal("中国大陆", rows[0].Market);

        var allMarkets = RankingEngine.Build([work],
            [
                new() { WorkId = work.Id, Kind = MetricKind.MaoyanBoxOffice, Value = 100, Unit = "元", Source = "猫眼", Market = "中国大陆" },
                new() { WorkId = work.Id, Kind = MetricKind.MaoyanBoxOffice, Value = 900, Unit = "元", Source = "猫眼", Market = "全球" }
            ], new(MetricKind.MaoyanBoxOffice, "猫眼票房"));
        Assert.Equal(2, allMarkets.Count);
    }

    [Fact]
    public void Ranking_filters_media_kind_country_and_local_state()
    {
        var movie = new MediaWork { Kind = MediaKind.Movie, TitleZh = "电影", Countries = ["日本"], Files = [new MediaFile { FilePath = "missing.mkv", IsAvailable = false }] };
        var series = new MediaWork { Kind = MediaKind.Series, TitleZh = "电视剧", Countries = ["日本"] };
        var rows = RankingEngine.Build([movie, series],
            [new() { WorkId = movie.Id, Kind = MetricKind.TmdbRating, Value = 9, Unit = "评分", Source = "TMDb" }, new() { WorkId = series.Id, Kind = MetricKind.TmdbRating, Value = 8, Unit = "评分", Source = "TMDb" }],
            new(MetricKind.TmdbRating, "TMDb 评分"), new(Kind: MediaKind.Movie, Country: "日本", Availability: LocalAvailability.Missing));

        Assert.Single(rows);
        Assert.Equal(movie.Id, rows[0].Work.Id);
    }
}
