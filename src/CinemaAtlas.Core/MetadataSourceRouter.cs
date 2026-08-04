namespace CinemaAtlas.Core;

/// <summary>
/// 按作品类型和地区选择优先资料源。所有源仍然可以作为补充源，但不会把不同市场指标混成一个值。
/// </summary>
public static class MetadataSourceRouter
{
    public static IReadOnlyList<IMetadataSource> ForWork(MediaWork work, IEnumerable<IMetadataSource> sources)
    {
        var all = sources.Where(x => x.IsConfigured).ToList();
        var selected = new List<IMetadataSource>();
        AddByName(selected, all, "TMDb");
        if (work.Kind == MediaKind.Series) AddByName(selected, all, "TVmaze");
        if (work.Kind == MediaKind.Movie && work.Genres.Any(x => x.Contains("动画", StringComparison.OrdinalIgnoreCase))) AddByName(selected, all, "Bangumi");
        if (work.ExternalIds.ContainsKey("IMDb")) AddByName(selected, all, "OMDb");
        return selected.Count == 0 ? all : selected.DistinctBy(x => x.Name).ToList();
    }

    public static IReadOnlyList<IMetadataSource> ForPerson(Person person, IEnumerable<IMetadataSource> sources) =>
        sources.Where(x => x.IsConfigured && person.ExternalIds.ContainsKey(x.Name)).ToList();

    private static void AddByName(ICollection<IMetadataSource> selected, IReadOnlyCollection<IMetadataSource> sources, string name)
    {
        var source = sources.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (source is not null) selected.Add(source);
    }
}
