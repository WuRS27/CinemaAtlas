using System.Globalization;
using System.Text.Json;

namespace CinemaAtlas.Core;

public enum MediaKind { Movie, Series }
public enum CreditRole { Actor, Director, Writer, Producer, VoiceActor, Creator }
public enum LocalAvailability { None, Partial, Complete, Missing }
public enum WatchState { Unwatched, Watching, Watched, Wanted }

public enum MetricKind
{
    DoubanRating, DoubanVotes, ImdbRating, ImdbVotes, TmdbRating, TmdbVotes, TmdbPopularity,
    MaoyanBoxOffice, MaoyanWantToWatch, KobisAudience, KobisBoxOffice, BangumiRating, OtherPopularity,
    PersonalPlayCount, PersonalCompletedCount, PersonalCompletionRate, PersonalWatchMinutes,
    PersonalFavoriteCount, PersonalRecentHeat
}

public static class MetricKindExtensions
{
    public static bool IsPersonal(this MetricKind kind) => kind is
        MetricKind.PersonalPlayCount or MetricKind.PersonalCompletedCount or MetricKind.PersonalCompletionRate or
        MetricKind.PersonalWatchMinutes or MetricKind.PersonalFavoriteCount or MetricKind.PersonalRecentHeat;
}

public sealed record LocalizedText(string Chinese, string? Original = null, string? Source = null, bool IsMachineTranslated = false, bool IsUserOverride = false)
{
    public string Display => string.IsNullOrWhiteSpace(Chinese) ? Original ?? "\u672A\u547D\u540D" : Chinese;
}

public sealed class MediaWork
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public MediaKind Kind { get; set; }
    public string TitleZh { get; set; } = "\u672A\u547D\u540D\u4F5C\u54C1";
    public string? OriginalTitle { get; set; }
    public List<string> Aliases { get; set; } = [];
    public string? SynopsisZh { get; set; }
    public string? OriginalSynopsis { get; set; }
    public int? Year { get; set; }
    public List<string> Countries { get; set; } = [];
    public List<string> Genres { get; set; } = [];
    public List<string> Languages { get; set; } = [];
    public string? PosterUrl { get; set; }
    public string? BackdropUrl { get; set; }
    public string? TaglineZh { get; set; }
    public string? OriginalTagline { get; set; }
    public DateOnly? ReleaseDate { get; set; }
    public int? RuntimeMinutes { get; set; }
    public string? StatusZh { get; set; }
    public string? OriginalStatus { get; set; }
    public string? SourceUrl { get; set; }
    public string PrimarySource { get; set; } = "\u672C\u5730";
    public WatchState WatchState { get; set; } = WatchState.Unwatched;
    public bool IsFavorite { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Dictionary<string, string> ExternalIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<LocalizedFieldValue> LocalizedFields { get; set; } = [];
    public List<Season> Seasons { get; set; } = [];
    public List<MediaFile> Files { get; set; } = [];

    public LocalAvailability Availability
    {
        get
        {
            if (Files.Count == 0) return LocalAvailability.None;
            if (Files.All(x => !x.IsAvailable || !File.Exists(x.FilePath))) return LocalAvailability.Missing;
            return Files.All(x => x.IsAvailable && File.Exists(x.FilePath)) ? LocalAvailability.Complete : LocalAvailability.Partial;
        }
    }

    public string CountryText => string.Join("\u3001", Countries);
    public string GenreText => string.Join("\u3001", Genres);
    public string KindText => DisplayNames.MediaKind(Kind);
    public string AvailabilityText => DisplayNames.LocalAvailability(Availability);
    public int FileCount => Files.Count;
    public int SeasonCount => Seasons.Count;
    public int EpisodeCount => Seasons.Sum(x => x.Episodes.Count);
    public string ReleaseDateText => ReleaseDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? (Year?.ToString(CultureInfo.InvariantCulture) ?? "\u6682\u65E0\u6570\u636E");
    public string RuntimeText => RuntimeMinutes is > 0 ? $"{RuntimeMinutes} \u5206\u949F" : "\u6682\u65E0\u6570\u636E";
    public string SeasonEpisodeText => Kind == MediaKind.Series && (SeasonCount > 0 || EpisodeCount > 0) ? $"{SeasonCount} \u5B63 \u00B7 {EpisodeCount} \u96C6" : "\u6682\u65E0\u6570\u636E";
    public string LanguagesText => Languages.Count == 0 ? "\u6682\u65E0\u6570\u636E" : string.Join("\u3001", Languages);
    public string RatingsText => BuildRatingsText();
    public string StatusText => string.IsNullOrWhiteSpace(StatusZh) ? "\u6682\u65E0\u6570\u636E" : StatusZh;
    public string DirectorsText => LocalizedValue("directors");
    public string CastText => LocalizedValue("cast");
    public string ExternalIdsText => ExternalIds.Count == 0
        ? "\u6682\u65E0\u6570\u636E"
        : string.Join("  \u00B7  ", ExternalIds.OrderBy(x => x.Key).Select(x => $"{x.Key}: {x.Value}"));

    private string LocalizedValue(string fieldName) => LocalizedFields.FirstOrDefault(x => x.FieldName.Equals(fieldName, StringComparison.OrdinalIgnoreCase))?.ChineseValue ?? "\u6682\u65E0\u6570\u636E";
    private string BuildRatingsText()
    {
        var values = LocalizedFields
            .Where(x => x.FieldName is "tmdb_rating" or "imdb_rating" or "douban_rating" or "bangumi_rating")
            .Select(x => $"{RatingName(x.FieldName)} {x.ChineseValue}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return values.Count == 0 ? "\u6682\u65E0\u6570\u636E" : string.Join("  \u00B7  ", values);
    }
    private static string RatingName(string fieldName) => fieldName switch
    {
        "tmdb_rating" => "TMDb \u8BC4\u5206",
        "imdb_rating" => "IMDb \u8BC4\u5206",
        "douban_rating" => "\u8C46\u74E3\u8BC4\u5206",
        "bangumi_rating" => "Bangumi \u8BC4\u5206",
        _ => "\u8BC4\u5206"
    };
}

public sealed class Person
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string NameZh { get; set; } = "\u672A\u547D\u540D\u4EBA\u7269";
    public string? OriginalName { get; set; }
    public List<string> Aliases { get; set; } = [];
    public string? BiographyZh { get; set; }
    public string? OriginalBiography { get; set; }
    public string? AvatarUrl { get; set; }
    public string PrimarySource { get; set; } = "\u672C\u5730";
    public Dictionary<string, string> ExternalIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Credit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PersonId { get; set; }
    public Guid WorkId { get; set; }
    public CreditRole Role { get; set; }
    public string? CharacterZh { get; set; }
    public string? CharacterOriginal { get; set; }
    public int? BillingOrder { get; set; }
}

public sealed class Season
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkId { get; set; }
    public int Number { get; set; }
    public string TitleZh { get; set; } = "";
    public string? OriginalTitle { get; set; }
    public int? Year { get; set; }
    public List<Episode> Episodes { get; set; } = [];
    public string DisplayName => string.IsNullOrWhiteSpace(TitleZh) ? $"\u7B2C {Number} \u5B63" : TitleZh;
}

public sealed class Episode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SeasonId { get; set; }
    public int Number { get; set; }
    public string TitleZh { get; set; } = "";
    public string? OriginalTitle { get; set; }
    public DateOnly? AirDate { get; set; }
    public string? SynopsisZh { get; set; }
    public int FileCount { get; set; }
}

public sealed class MediaFile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkId { get; set; }
    public Guid? EpisodeId { get; set; }
    public string FilePath { get; set; } = "";
    public string OriginalFileName { get; set; } = "";
    public long FileSize { get; set; }
    public DateTime FileModifiedAt { get; set; }
    public long? DurationSeconds { get; set; }
    public string? Resolution { get; set; }
    public string? Codec { get; set; }
    public string? Audio { get; set; }
    public string? Subtitles { get; set; }
    public bool IsPreferred { get; set; }
    public bool IsAvailable { get; set; } = true;
    public string EpisodeText => EpisodeId is null ? "\u6574\u90E8\u4F5C\u54C1" : "\u5DF2\u7ED1\u5B9A\u5206\u96C6";
}

public sealed record ExternalId(string EntityType, Guid EntityId, string Source, string Value);

public sealed class LocalizedFieldValue
{
    public string FieldName { get; set; } = "";
    public string ChineseValue { get; set; } = "";
    public string? OriginalValue { get; set; }
    public string Source { get; set; } = "";
    public bool IsMachineTranslated { get; set; }
    public bool IsUserOverride { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class MetricSnapshot
{
    public long Id { get; set; }
    public Guid WorkId { get; set; }
    public MetricKind Kind { get; set; }
    public double Value { get; set; }
    public string Unit { get; set; } = "";
    public string? Market { get; set; }
    public string Source { get; set; } = "";
    public DateTime CapturedAt { get; set; } = DateTime.UtcNow;
    public DateOnly? PeriodStart { get; set; }
    public DateOnly? PeriodEnd { get; set; }
}

public sealed class PersonalViewingStat
{
    public Guid WorkId { get; set; }
    public Guid? EpisodeId { get; set; }
    public int PlayCount { get; set; }
    public int CompletedCount { get; set; }
    public long TotalWatchSeconds { get; set; }
    public DateTime? LastPlayedAt { get; set; }
    public bool IsFavorite { get; set; }
}

public sealed class WatchlistItem
{
    public Guid WorkId { get; set; }
    public WatchState State { get; set; } = WatchState.Wanted;
    public string Note { get; set; } = "";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed record RankingDefinition(MetricKind Metric, string DisplayName, bool Descending = true, string? Source = null, string? Market = null);
public sealed record RankingFilter(MediaKind? Kind = null, string? Country = null, string? Genre = null, int? Year = null, LocalAvailability? Availability = null, DateTime? CapturedAfter = null, string? Source = null, string? Market = null);

public sealed record RankingRow(int Rank, MediaWork Work, double Value, string Unit, string Source, string Market, DateTime CapturedAt)
{
    public string ValueText => Unit switch
    {
        "\u8BC4\u5206" => Value.ToString("0.0", CultureInfo.InvariantCulture),
        "%" => $"{Value:0.0}%",
        "\u5206\u949F" => $"{Value:0} \u5206\u949F",
        "\u6B21" => $"{Value:0} \u6B21",
        "\u4EBA" => $"{Value:0} \u4EBA",
        "\u7968" => $"{Value:0} \u7968",
        "\u5143" => $"¥{Value:N0}",
        _ => Value.ToString("N0", CultureInfo.InvariantCulture)
    };
}

public sealed record PersonSearchResult(Person Person, int CreditCount, string KnownFor, string Source = "\u672C\u5730");
public sealed record PersonCredit(Person Person, MediaWork Work, Credit Credit);
public sealed record MatchCandidate(Guid WorkId, string TitleZh, string? OriginalTitle, MediaKind Kind, int? Year, string Source, LocalAvailability Availability, int Score)
{
    public string KindText => DisplayNames.MediaKind(Kind);
    public string AvailabilityText => DisplayNames.LocalAvailability(Availability);
}

public sealed record MatchReviewItem(string FilePath, string FileName, string? ImdbId, int? Year, int? SeasonNumber, int? EpisodeNumber, IReadOnlyList<MatchCandidate> Candidates)
{
    public string EpisodeText => SeasonNumber is int season && EpisodeNumber is int episode ? $"S{season:00}E{episode:00}" : "";
}

public sealed record ScanResult(int FilesFound, int BoundFiles, int NewWorks, int ReviewItems, IReadOnlyList<string> Messages, IReadOnlyList<MatchReviewItem>? PendingMatches = null);
public sealed record SourceDescriptor(string Name, string Scope, bool RequiresKey, bool Configured, string Status);
public sealed record ImportResult(int WorksImported, int CreditsImported, int MetricsImported, string Source);

public static class JsonValue
{
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value);
    public static List<string> Strings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<string>>(json) ?? []; } catch (JsonException) { return []; }
    }
    public static Dictionary<string, string> Dictionary(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new(StringComparer.OrdinalIgnoreCase);
        try { var value = JsonSerializer.Deserialize<Dictionary<string, string>>(json); return value is null ? new(StringComparer.OrdinalIgnoreCase) : new(value, StringComparer.OrdinalIgnoreCase); }
        catch (JsonException) { return new(StringComparer.OrdinalIgnoreCase); }
    }
}
