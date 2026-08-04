using System.Text.RegularExpressions;

namespace CinemaAtlas.Core;

public static partial class TitleMatcher
{
    private static readonly string[] Extensions = [".mp4", ".mkv", ".avi", ".mov", ".m4v", ".wmv", ".ts", ".m2ts", ".webm"];

    [GeneratedRegex(@"(?<![A-Za-z])tt\d{7,10}(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex ImdbRegex();

    [GeneratedRegex(@"(?<season>S\d{1,2})[ ._-]?(?<episode>E\d{1,3})", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonEpisodeRegex();

    [GeneratedRegex(@"(?<year>19\d{2}|20\d{2})")]
    private static partial Regex YearRegex();

    public static bool IsVideoFile(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static string CleanFileTitle(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        name = SeasonEpisodeRegex().Replace(name, " ");
        name = YearRegex().Replace(name, " ");
        name = Regex.Replace(name, @"[\[\(].*?[\]\)]", " ");
        name = Regex.Replace(name, @"[._-]+", " ");
        name = Regex.Replace(name, @"\s+", " ").Trim();
        return name;
    }

    public static string? ExtractImdbId(string fileName) => ImdbRegex().Match(fileName).Value.NullIfEmpty();

    public static (int Season, int Episode)? ExtractSeasonEpisode(string fileName)
    {
        var match = SeasonEpisodeRegex().Match(fileName);
        return !match.Success || !int.TryParse(match.Groups["season"].Value[1..], out var season) || !int.TryParse(match.Groups["episode"].Value[1..], out var episode)
            ? null
            : (season, episode);
    }

    public static int? ExtractYear(string fileName) => int.TryParse(YearRegex().Match(fileName).Value, out var year) ? year : null;

    public static int Score(MediaWork work, string fileName)
    {
        var clean = Normalize(CleanFileTitle(fileName));
        var candidates = new[] { work.TitleZh, work.OriginalTitle }.Concat(work.Aliases).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Normalize(x!)).ToList();
        var score = candidates.Any(x => x == clean) ? 100 : candidates.Any(x => x.Length >= 3 && (x.Contains(clean) || clean.Contains(x))) ? 80 : 0;
        if (score == 0)
        {
            var tokens = clean.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            score = candidates.Select(candidate =>
            {
                var candidateTokens = candidate.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                return candidateTokens.Count == 0 ? 0 : (int)(100d * tokens.Intersect(candidateTokens).Count() / Math.Max(tokens.Count, candidateTokens.Count));
            }).DefaultIfEmpty(0).Max();
        }

        var fileYear = ExtractYear(fileName);
        if (fileYear is not null && work.Year is not null)
            score = fileYear == work.Year ? Math.Min(100, score + 5) : Math.Max(0, score - 25);
        return score;
    }

    private static string Normalize(string value) => Regex.Replace(value.Trim().ToLowerInvariant(), @"\s+", " ");
}

internal static class StringExtensions
{
    public static string? NullIfEmpty(this string value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
