namespace CinemaAtlas.Core;

public static class RankingEngine
{
    public static IReadOnlyList<RankingRow> Build(IReadOnlyList<MediaWork> works, IReadOnlyList<MetricSnapshot> metrics, RankingDefinition definition, RankingFilter? filter = null)
    {
        filter ??= new(Source: definition.Source, Market: definition.Market);
        var candidates = metrics
            .Where(x => x.Kind == definition.Metric)
            .Where(x => filter.Source is null || x.Source.Equals(filter.Source, StringComparison.OrdinalIgnoreCase))
            .Where(x => filter.Market is null || string.Equals(x.Market, filter.Market, StringComparison.OrdinalIgnoreCase))
            .Where(x => filter.CapturedAfter is null || x.CapturedAt >= filter.CapturedAfter)
            .GroupBy(x => new { x.WorkId, x.Source, Market = x.Market ?? "" })
            .Select(group => group.OrderByDescending(x => x.CapturedAt).First())
            .Join(works.Where(work => Matches(work, filter)), metric => metric.WorkId, work => work.Id, (metric, work) => new { metric, work });

        var ordered = definition.Descending
            ? candidates.OrderByDescending(x => x.metric.Value).ThenBy(x => x.work.TitleZh, StringComparer.OrdinalIgnoreCase)
            : candidates.OrderBy(x => x.metric.Value).ThenBy(x => x.work.TitleZh, StringComparer.OrdinalIgnoreCase);
        return ordered.Select((x, index) => new RankingRow(index + 1, x.work, x.metric.Value, x.metric.Unit, x.metric.Source, x.metric.Market ?? "\u672A\u6307\u5B9A\u5E02\u573A", x.metric.CapturedAt)).ToList();
    }

    private static bool Matches(MediaWork work, RankingFilter filter)
    {
        if (filter.Kind is not null && work.Kind != filter.Kind) return false;
        if (filter.Year is not null && work.Year != filter.Year) return false;
        if (filter.Availability is not null && work.Availability != filter.Availability) return false;
        if (!string.IsNullOrWhiteSpace(filter.Country) && !work.Countries.Any(x => x.Contains(filter.Country, StringComparison.OrdinalIgnoreCase))) return false;
        if (!string.IsNullOrWhiteSpace(filter.Genre) && !work.Genres.Any(x => x.Contains(filter.Genre, StringComparison.OrdinalIgnoreCase))) return false;
        return true;
    }
}