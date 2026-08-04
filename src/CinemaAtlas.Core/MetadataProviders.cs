using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace CinemaAtlas.Core;

public interface ISeriesMetadataSource
{
    Task<IReadOnlyList<Season>> GetSeasonsAsync(MediaWork work, CancellationToken ct = default);
}

public sealed class TmdbMetadataSource : IMetadataSource, ISeriesMetadataSource, IPersonMetadataSource
{
    private readonly string _apiKey;
    private readonly HttpClient _http;

    public TmdbMetadataSource(string? apiKey, HttpClient? httpClient = null)
    {
        _apiKey = apiKey?.Trim() ?? "";
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("CinemaAtlas/0.1");
    }

    public string Name => "TMDb";
    public bool IsConfigured => _apiKey.Length > 0;

    public async Task<IReadOnlyList<PersonSearchResult>> SearchPeopleAsync(string query, CancellationToken ct = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(query)) return [];
        using var document = await GetAsync("search/person", new Dictionary<string, string>
        {
            ["query"] = query,
            ["language"] = "zh-CN",
            ["include_adult"] = "false",
            ["page"] = "1"
        }, ct);
        if (document is null || !document.RootElement.TryGetProperty("results", out var results)) return [];

        var people = new List<PersonSearchResult>();
        foreach (var item in results.EnumerateArray())
        {
            var id = item.GetInt32OrDefault("id");
            if (id <= 0) continue;
            var nameZh = item.GetStringOrDefault("name") ?? item.GetStringOrDefault("original_name") ?? "\u672A\u547D\u540D\u4EBA\u7269";
            var original = item.GetStringOrDefault("original_name");
            var knownFor = item.TryGetProperty("known_for", out var known)
                ? string.Join("\u3001", known.EnumerateArray().Select(x => x.GetStringOrDefault("title") ?? x.GetStringOrDefault("name")).Where(x => !string.IsNullOrWhiteSpace(x)))
                : "";
            var person = new Person
            {
                NameZh = nameZh,
                OriginalName = original,
                PrimarySource = Name,
                AvatarUrl = item.GetStringOrDefault("profile_path") is { } path ? "https://image.tmdb.org/t/p/w342" + path : null,
                ExternalIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Name] = id.ToString(CultureInfo.InvariantCulture) }
            };
            people.Add(new(person, 0, knownFor, Name));
        }
        return people;
    }

    public async Task<Person?> GetPersonAsync(Person person, CancellationToken ct = default)
    {
        if (!IsConfigured || !person.ExternalIds.TryGetValue(Name, out var personId)) return null;
        using var document = await GetAsync($"person/{Uri.EscapeDataString(personId)}", new Dictionary<string, string>
        {
            ["language"] = "zh-CN",
            ["append_to_response"] = "external_ids"
        }, ct);
        if (document is null) return null;

        var root = document.RootElement;
        var externalIds = new Dictionary<string, string>(person.ExternalIds, StringComparer.OrdinalIgnoreCase)
        {
            [Name] = personId
        };
        var external = root.GetPropertyOrDefault("external_ids");
        var imdbId = external.ValueKind == JsonValueKind.Object ? external.GetStringOrDefault("imdb_id") : null;
        if (!string.IsNullOrWhiteSpace(imdbId)) externalIds["IMDb"] = imdbId;

        var aliases = root.GetPropertyOrDefault("also_known_as");
        var aliasValues = aliases.ValueKind == JsonValueKind.Array
            ? aliases.EnumerateArray().Select(x => x.ToString()).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : person.Aliases;
        return new Person
        {
            Id = person.Id,
            NameZh = root.GetStringOrDefault("name") ?? person.NameZh,
            OriginalName = root.GetStringOrDefault("original_name") ?? person.OriginalName,
            Aliases = aliasValues,
            BiographyZh = root.GetStringOrDefault("biography") ?? person.BiographyZh,
            OriginalBiography = person.OriginalBiography,
            AvatarUrl = root.GetStringOrDefault("profile_path") is { } path ? "https://image.tmdb.org/t/p/w342" + path : person.AvatarUrl,
            PrimarySource = Name,
            ExternalIds = externalIds,
            UpdatedAt = DateTime.UtcNow
        };
    }

    public async Task<IReadOnlyList<PersonCredit>> GetFilmographyAsync(Person person, CreditRole role, CancellationToken ct = default)
    {
        if (!IsConfigured || !person.ExternalIds.TryGetValue(Name, out var personId)) return [];
        using var document = await GetAsync($"person/{Uri.EscapeDataString(personId)}/combined_credits", new Dictionary<string, string>
        {
            ["language"] = "zh-CN",
            ["include_adult"] = "false"
        }, ct);
        if (document is null) return [];

        var result = new List<PersonCredit>();
        if (role is CreditRole.Actor or CreditRole.VoiceActor)
            AddCredits(document.RootElement, "cast", person, role, result);
        if (role is not (CreditRole.Actor or CreditRole.VoiceActor))
            AddCredits(document.RootElement, "crew", person, role, result);

        return result
            .GroupBy(x => $"{x.Work.Kind}:{x.Work.ExternalIds.GetValueOrDefault(Name, "")}", StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First())
            .OrderByDescending(x => x.Work.Year ?? 0)
            .ToList();
    }

    public async Task<MediaWork?> GetWorkAsync(string sourceId, MediaKind kind, CancellationToken ct = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(sourceId)) return null;
        var path = kind == MediaKind.Movie ? $"movie/{Uri.EscapeDataString(sourceId)}" : $"tv/{Uri.EscapeDataString(sourceId)}";
        using var document = await GetAsync(path, new Dictionary<string, string>
        {
            ["language"] = "zh-CN",
            ["append_to_response"] = "external_ids,credits"
        }, ct);
        if (document is null) return null;
        return ParseWork(document.RootElement, kind, sourceId);
    }

    public async Task<MediaWork?> GetWorkByExternalIdAsync(string externalId, MediaKind kind, CancellationToken ct = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(externalId)) return null;
        using var document = await GetAsync($"find/{Uri.EscapeDataString(externalId)}", new Dictionary<string, string>
        {
            ["language"] = "zh-CN",
            ["external_source"] = "imdb_id"
        }, ct);
        if (document is null) return null;

        var resultName = kind == MediaKind.Movie ? "movie_results" : "tv_results";
        if (!document.RootElement.TryGetProperty(resultName, out var results) || results.ValueKind != JsonValueKind.Array) return null;
        var sourceId = results.EnumerateArray().Select(x => x.GetInt32OrDefault("id")).FirstOrDefault(x => x > 0);
        return sourceId > 0 ? await GetWorkAsync(sourceId.ToString(CultureInfo.InvariantCulture), kind, ct) : null;
    }

    public async Task<IReadOnlyList<Season>> GetSeasonsAsync(MediaWork work, CancellationToken ct = default)
    {
        if (!IsConfigured || work.Kind != MediaKind.Series || !work.ExternalIds.TryGetValue(Name, out var sourceId)) return [];
        using var document = await GetAsync($"tv/{Uri.EscapeDataString(sourceId)}", new Dictionary<string, string> { ["language"] = "zh-CN" }, ct);
        if (document is null || !document.RootElement.TryGetProperty("seasons", out var seasons)) return [];
        var result = new List<Season>();
        foreach (var item in seasons.EnumerateArray())
        {
            var number = item.GetInt32OrDefault("season_number");
            if (number <= 0) continue;
            var season = new Season
            {
                WorkId = work.Id,
                Number = number,
                TitleZh = item.GetStringOrDefault("name") ?? $"\u7B2C {number} \u5B63",
                OriginalTitle = item.GetStringOrDefault("name"),
                Year = DateTime.TryParse(item.GetStringOrDefault("air_date"), out var date) ? date.Year : null
            };
            using var seasonDocument = await GetAsync($"tv/{Uri.EscapeDataString(sourceId)}/season/{number}", new Dictionary<string, string> { ["language"] = "zh-CN" }, ct);
            if (seasonDocument is not null && seasonDocument.RootElement.TryGetProperty("episodes", out var episodes))
            {
                foreach (var episodeItem in episodes.EnumerateArray())
                {
                    var episodeNumber = episodeItem.GetInt32OrDefault("episode_number");
                    if (episodeNumber <= 0) continue;
                    season.Episodes.Add(new Episode
                    {
                        SeasonId = season.Id,
                        Number = episodeNumber,
                        TitleZh = episodeItem.GetStringOrDefault("name") ?? $"\u7B2C {episodeNumber} \u96C6",
                        OriginalTitle = episodeItem.GetStringOrDefault("original_name") ?? episodeItem.GetStringOrDefault("name"),
                        AirDate = DateOnly.TryParse(episodeItem.GetStringOrDefault("air_date"), out var airDate) ? airDate : null,
                        SynopsisZh = episodeItem.GetStringOrDefault("overview")
                    });
                }
            }
            result.Add(season);
        }
        return result;
    }

    private void AddCredits(JsonElement root, string property, Person person, CreditRole role, ICollection<PersonCredit> output)
    {
        if (!root.TryGetProperty(property, out var credits)) return;
        foreach (var item in credits.EnumerateArray())
        {
            var id = item.GetInt32OrDefault("id");
            var mediaType = item.GetStringOrDefault("media_type");
            if (id <= 0 || mediaType is not ("movie" or "tv")) continue;
            if (property == "crew" && !MatchesRole(item, role)) continue;
            var kind = mediaType == "movie" ? MediaKind.Movie : MediaKind.Series;
            var titleZh = item.GetStringOrDefault(kind == MediaKind.Movie ? "title" : "name") ?? "\u672A\u547D\u540D\u4F5C\u54C1";
            var originalTitle = item.GetStringOrDefault(kind == MediaKind.Movie ? "original_title" : "original_name");
            var work = new MediaWork
            {
                Kind = kind,
                TitleZh = titleZh,
                OriginalTitle = originalTitle,
                SynopsisZh = item.GetStringOrDefault("overview"),
                Year = ExtractYear(item.GetStringOrDefault(kind == MediaKind.Movie ? "release_date" : "first_air_date")),
                ReleaseDate = ExtractDate(item.GetStringOrDefault(kind == MediaKind.Movie ? "release_date" : "first_air_date")),
                PosterUrl = ImageUrl(item.GetStringOrDefault("poster_path"), "w500"),
                BackdropUrl = ImageUrl(item.GetStringOrDefault("backdrop_path"), "w1280"),
                PrimarySource = Name,
                SourceUrl = $"https://www.themoviedb.org/{mediaType}/{id}",
                ExternalIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Name] = id.ToString(CultureInfo.InvariantCulture) }
            };
            if (item.TryGetProperty("genre_ids", out var genres))
                work.LocalizedFields.Add(new() { FieldName = "genre_ids", ChineseValue = string.Join(",", genres.EnumerateArray().Select(x => x.GetInt32())), Source = Name });
            output.Add(new(person, work, new Credit
            {
                PersonId = person.Id,
                WorkId = work.Id,
                Role = role,
                CharacterOriginal = item.GetStringOrDefault("character"),
                CharacterZh = item.GetStringOrDefault("character"),
                BillingOrder = item.GetInt32OrNull("order")
            }));
        }
    }

    private static bool MatchesRole(JsonElement item, CreditRole role)
    {
        var department = item.GetStringOrDefault("department") ?? "";
        var job = item.GetStringOrDefault("job") ?? "";
        return role switch
        {
            CreditRole.Director => job.Contains("Director", StringComparison.OrdinalIgnoreCase) || department.Contains("Directing", StringComparison.OrdinalIgnoreCase),
            CreditRole.Writer => department.Contains("Writing", StringComparison.OrdinalIgnoreCase) || job.Contains("Writer", StringComparison.OrdinalIgnoreCase) || job.Contains("Screenplay", StringComparison.OrdinalIgnoreCase),
            CreditRole.Producer => department.Contains("Production", StringComparison.OrdinalIgnoreCase) || job.Contains("Producer", StringComparison.OrdinalIgnoreCase),
            CreditRole.Creator => job.Contains("Creator", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private MediaWork ParseWork(JsonElement item, MediaKind kind, string sourceId)
    {
        var titleZh = item.GetStringOrDefault(kind == MediaKind.Movie ? "title" : "name") ?? "\u672A\u547D\u540D\u4F5C\u54C1";
        var originalTitle = item.GetStringOrDefault(kind == MediaKind.Movie ? "original_title" : "original_name");
        var externalIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Name] = sourceId };
        var external = item.GetPropertyOrDefault("external_ids");
        var imdbId = external.ValueKind == JsonValueKind.Object ? external.GetStringOrDefault("imdb_id") : null;
        if (!string.IsNullOrWhiteSpace(imdbId)) externalIds["IMDb"] = imdbId;

        var work = new MediaWork
        {
            Kind = kind,
            TitleZh = titleZh,
            OriginalTitle = originalTitle,
            SynopsisZh = item.GetStringOrDefault("overview"),
            Year = ExtractYear(item.GetStringOrDefault(kind == MediaKind.Movie ? "release_date" : "first_air_date")),
            ReleaseDate = ExtractDate(item.GetStringOrDefault(kind == MediaKind.Movie ? "release_date" : "first_air_date")),
            PosterUrl = ImageUrl(item.GetStringOrDefault("poster_path"), "w500"),
            BackdropUrl = ImageUrl(item.GetStringOrDefault("backdrop_path"), "w1280"),
            TaglineZh = item.GetStringOrDefault("tagline"),
            RuntimeMinutes = kind == MediaKind.Movie
                ? item.GetInt32OrNull("runtime")
                : FirstInt(item.GetPropertyOrDefault("episode_run_time")),
            StatusZh = TranslateStatus(item.GetStringOrDefault("status")),
            OriginalStatus = item.GetStringOrDefault("status"),
            PrimarySource = Name,
            SourceUrl = $"https://www.themoviedb.org/{(kind == MediaKind.Movie ? "movie" : "tv")}/{sourceId}",
            ExternalIds = externalIds
        };
        if (item.TryGetProperty("genres", out var genres)) work.Genres = genres.EnumerateArray().Select(x => x.GetStringOrDefault("name")).Where(x => !string.IsNullOrWhiteSpace(x)).Cast<string>().ToList();
        if (item.TryGetProperty("production_countries", out var countries)) work.Countries = countries.EnumerateArray().Select(x => x.GetStringOrDefault("name")).Where(x => !string.IsNullOrWhiteSpace(x)).Cast<string>().ToList();
        if (item.TryGetProperty("spoken_languages", out var languages)) work.Languages = languages.EnumerateArray().Select(x => x.GetStringOrDefault("name")).Where(x => !string.IsNullOrWhiteSpace(x)).Cast<string>().ToList();
        var credits = item.GetPropertyOrDefault("credits");
        if (credits.ValueKind == JsonValueKind.Object)
        {
            var crew = credits.GetPropertyOrDefault("crew");
            if (crew.ValueKind == JsonValueKind.Array)
            {
                var directors = crew.EnumerateArray()
                    .Where(x => (x.GetStringOrDefault("job") ?? "").Equals("Director", StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.GetStringOrDefault("name"))
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (directors.Count > 0) work.LocalizedFields.Add(new() { FieldName = "directors", ChineseValue = string.Join("\u3001", directors), Source = Name });
            }

            var cast = credits.GetPropertyOrDefault("cast");
            if (cast.ValueKind == JsonValueKind.Array)
            {
                var castNames = cast.EnumerateArray()
                    .Take(12)
                    .Select(x => x.GetStringOrDefault("name"))
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (castNames.Count > 0) work.LocalizedFields.Add(new() { FieldName = "cast", ChineseValue = string.Join("\u3001", castNames), Source = Name });
            }
        }
        if (item.GetDoubleOrNull("vote_average") is { } rating) work.LocalizedFields.Add(new() { FieldName = "tmdb_rating", ChineseValue = rating.ToString("0.0", CultureInfo.InvariantCulture), OriginalValue = rating.ToString(CultureInfo.InvariantCulture), Source = Name });
        if (item.GetInt32OrNull("vote_count") is { } votes) work.LocalizedFields.Add(new() { FieldName = "tmdb_votes", ChineseValue = votes.ToString(CultureInfo.InvariantCulture), Source = Name });
        if (item.GetDoubleOrNull("popularity") is { } popularity) work.LocalizedFields.Add(new() { FieldName = "tmdb_popularity", ChineseValue = popularity.ToString("0.0", CultureInfo.InvariantCulture), Source = Name });
        return work;
    }

    private async Task<JsonDocument?> GetAsync(string path, IReadOnlyDictionary<string, string> query, CancellationToken ct)
    {
        var parameters = new List<string> { $"api_key={Uri.EscapeDataString(_apiKey)}" };
        parameters.AddRange(query.Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}"));
        using var response = await _http.GetAsync($"https://api.themoviedb.org/3/{path}?{string.Join("&", parameters)}", ct);
        if (!response.IsSuccessStatusCode) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private static string? ImageUrl(string? path, string size) => string.IsNullOrWhiteSpace(path) ? null : $"https://image.tmdb.org/t/p/{size}{path}";
    private static DateOnly? ExtractDate(string? value) => DateOnly.TryParse(value, out var date) ? date : null;
    private static int? ExtractYear(string? value) => DateTime.TryParse(value, out var date) ? date.Year : null;
    private static int? FirstInt(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var number) && number > 0) return number;
            if (int.TryParse(item.ToString(), out number) && number > 0) return number;
        }
        return null;
    }
    private static string? TranslateStatus(string? value) => value switch
    {
        "Released" => "\u5DF2\u4E0A\u6620",
        "Returning Series" => "\u64AD\u51FA\u4E2D",
        "Ended" => "\u5DF2\u5B8C\u7ED3",
        "Canceled" => "\u5DF2\u53D6\u6D88",
        "In Production" => "\u5236\u4F5C\u4E2D",
        "Planned" => "\u8BA1\u5212\u4E2D",
        "Post Production" => "\u540E\u671F\u5236\u4F5C",
        _ => value
    };
}

public sealed class TvMazeMetadataSource : IMetadataSource, ISeriesMetadataSource
{
    private readonly HttpClient _http;

    public TvMazeMetadataSource(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("CinemaAtlas/0.1");
    }

    public string Name => "TVmaze";
    public bool IsConfigured => true;

    public async Task<IReadOnlyList<PersonSearchResult>> SearchPeopleAsync(string query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        using var response = await _http.GetAsync($"https://api.tvmaze.com/search/people?q={Uri.EscapeDataString(query)}", ct);
        if (!response.IsSuccessStatusCode) return [];
        var items = await response.Content.ReadFromJsonAsync<JsonElement[]>(cancellationToken: ct) ?? [];
        return items.Select(x =>
        {
            var personElement = x.GetPropertyOrDefault("person");
            var name = personElement.GetStringOrDefault("name") ?? "\u672A\u547D\u540D\u4EBA\u7269";
            var person = new Person
            {
                NameZh = name,
                OriginalName = name,
                PrimarySource = Name,
                ExternalIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Name] = personElement.GetInt32OrDefault("id").ToString(CultureInfo.InvariantCulture) }
            };
            return new PersonSearchResult(person, 0, "\u7535\u89C6\u5267\u4EBA\u7269", Name);
        }).Where(x => x.Person.ExternalIds[Name] != "0").ToList();
    }

    public async Task<IReadOnlyList<PersonCredit>> GetFilmographyAsync(Person person, CreditRole role, CancellationToken ct = default)
    {
        if (!person.ExternalIds.TryGetValue(Name, out var personId)) return [];
        var endpoint = role == CreditRole.Actor ? $"people/{Uri.EscapeDataString(personId)}/castcredits?embed=show" : $"people/{Uri.EscapeDataString(personId)}/crewcredits?embed=show";
        using var response = await _http.GetAsync("https://api.tvmaze.com/" + endpoint, ct);
        if (!response.IsSuccessStatusCode) return [];
        var items = await response.Content.ReadFromJsonAsync<JsonElement[]>(cancellationToken: ct) ?? [];
        return items.Select(x =>
        {
            var show = x.GetPropertyOrDefault("_embedded").GetPropertyOrDefault("show");
            var id = show.GetInt32OrDefault("id");
            var work = ParseShow(show, id.ToString(CultureInfo.InvariantCulture));
            return new PersonCredit(person, work, new Credit { PersonId = person.Id, WorkId = work.Id, Role = role, CharacterOriginal = x.GetPropertyOrDefault("_links").GetPropertyOrDefault("character").GetStringOrDefault("name") });
        }).Where(x => x.Work.ExternalIds.ContainsKey(Name)).GroupBy(x => x.Work.ExternalIds[Name]).Select(x => x.First()).ToList();
    }

    public async Task<MediaWork?> GetWorkAsync(string sourceId, MediaKind kind, CancellationToken ct = default)
    {
        if (kind != MediaKind.Series) return null;
        using var response = await _http.GetAsync($"https://api.tvmaze.com/shows/{Uri.EscapeDataString(sourceId)}?embed[]=seasons&embed[]=episodes", ct);
        if (!response.IsSuccessStatusCode) return null;
        var show = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        return ParseShow(show, sourceId);
    }

    public Task<IReadOnlyList<Season>> GetSeasonsAsync(MediaWork work, CancellationToken ct = default)
    {
        // TVmaze embeds seasons and episodes in GetWorkAsync. CatalogService can use
        // the returned hierarchy directly; this method exists for a common adapter contract.
        return Task.FromResult<IReadOnlyList<Season>>(work.Seasons);
    }

    private MediaWork ParseShow(JsonElement show, string sourceId)
    {
        var name = show.GetStringOrDefault("name") ?? "\u672A\u547D\u540D\u7535\u89C6\u5267";
        var work = new MediaWork
        {
            Kind = MediaKind.Series,
            TitleZh = name,
            OriginalTitle = name,
            SynopsisZh = StripHtml(show.GetPropertyOrDefault("summary").GetStringOrDefault("")),
            Year = DateTime.TryParse(show.GetStringOrDefault("premiered"), out var date) ? date.Year : null,
            ReleaseDate = DateOnly.TryParse(show.GetStringOrDefault("premiered"), out var premiereDate) ? premiereDate : null,
            RuntimeMinutes = show.GetInt32OrNull("averageRuntime") ?? show.GetInt32OrNull("runtime"),
            PosterUrl = show.GetPropertyOrDefault("image").GetStringOrDefault("original"),
            OriginalStatus = show.GetStringOrDefault("status"),
            StatusZh = show.GetStringOrDefault("status") switch
            {
                "Ended" => "\u5DF2\u5B8C\u7ED3",
                "Running" => "\u64AD\u51FA\u4E2D",
                "To Be Determined" => "\u5F85\u5B9A",
                _ => show.GetStringOrDefault("status")
            },
            PrimarySource = Name,
            SourceUrl = $"https://www.tvmaze.com/shows/{sourceId}",
            ExternalIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Name] = sourceId }
        };
        if (show.TryGetProperty("genres", out var genres)) work.Genres = genres.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)).Cast<string>().ToList();
        var embedded = show.GetPropertyOrDefault("_embedded");
        if (embedded.TryGetProperty("seasons", out var seasons))
        {
            foreach (var seasonItem in seasons.EnumerateArray())
            {
                var season = new Season
                {
                    WorkId = work.Id,
                    Number = seasonItem.GetInt32OrDefault("number"),
                    TitleZh = $"\u7B2C {seasonItem.GetInt32OrDefault("number")} \u5B63",
                    OriginalTitle = $"Season {seasonItem.GetInt32OrDefault("number")}",
                    Year = DateTime.TryParse(seasonItem.GetStringOrDefault("premiereDate"), out var seasonDate) ? seasonDate.Year : null
                };
                work.Seasons.Add(season);
            }
        }
        if (embedded.TryGetProperty("episodes", out var episodes))
        {
            foreach (var episodeItem in episodes.EnumerateArray())
            {
                var season = work.Seasons.FirstOrDefault(x => x.Number == episodeItem.GetInt32OrDefault("season"));
                if (season is null) continue;
                season.Episodes.Add(new Episode
                {
                    SeasonId = season.Id,
                    Number = episodeItem.GetInt32OrDefault("number"),
                    TitleZh = episodeItem.GetStringOrDefault("name") ?? $"\u7B2C {episodeItem.GetInt32OrDefault("number")} \u96C6",
                    OriginalTitle = episodeItem.GetStringOrDefault("name"),
                    AirDate = DateOnly.TryParse(episodeItem.GetStringOrDefault("airdate"), out var airDate) ? airDate : null,
                    SynopsisZh = StripHtml(episodeItem.GetPropertyOrDefault("summary").GetStringOrDefault(""))
                });
            }
        }
        return work;
    }

    private static string StripHtml(string? value) => System.Text.RegularExpressions.Regex.Replace(value ?? "", "<.*?>", "").Trim();
}

public sealed class OmdbMetadataSource : IMetadataSource
{
    private readonly string _apiKey;
    private readonly HttpClient _http;

    public OmdbMetadataSource(string? apiKey, HttpClient? httpClient = null)
    {
        _apiKey = apiKey?.Trim() ?? "";
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("CinemaAtlas/0.1");
    }

    public string Name => "OMDb";
    public bool IsConfigured => _apiKey.Length > 0;
    public Task<IReadOnlyList<PersonSearchResult>> SearchPeopleAsync(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PersonSearchResult>>([]);
    public Task<IReadOnlyList<PersonCredit>> GetFilmographyAsync(Person person, CreditRole role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PersonCredit>>([]);

    public async Task<MediaWork?> GetWorkAsync(string sourceId, MediaKind kind, CancellationToken ct = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(sourceId)) return null;
        using var response = await _http.GetAsync($"https://www.omdbapi.com/?apikey={Uri.EscapeDataString(_apiKey)}&i={Uri.EscapeDataString(sourceId)}&plot=full", ct);
        if (!response.IsSuccessStatusCode) return null;
        var item = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        if (item.GetStringOrDefault("Response")?.Equals("False", StringComparison.OrdinalIgnoreCase) == true) return null;
        var work = new MediaWork
        {
            Kind = kind,
            TitleZh = item.GetStringOrDefault("Title") ?? "\u672A\u547D\u540D\u4F5C\u54C1",
            OriginalTitle = item.GetStringOrDefault("Title"),
            SynopsisZh = item.GetStringOrDefault("Plot"),
            OriginalSynopsis = item.GetStringOrDefault("Plot"),
            Year = int.TryParse(item.GetStringOrDefault("Year") is { } yearText && yearText.Length >= 4 ? yearText[..4] : null, out var year) ? year : null,
            ReleaseDate = DateOnly.TryParse(item.GetStringOrDefault("Released"), out var releaseDate) ? releaseDate : null,
            RuntimeMinutes = ParseMinutes(item.GetStringOrDefault("Runtime")),
            PosterUrl = ValidImageUrl(item.GetStringOrDefault("Poster")),
            PrimarySource = Name,
            SourceUrl = $"https://www.imdb.com/title/{sourceId}/",
            ExternalIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["IMDb"] = sourceId, [Name] = sourceId }
        };
        work.Genres = SplitComma(item.GetStringOrDefault("Genre"));
        work.Countries = SplitComma(item.GetStringOrDefault("Country"));
        work.Languages = SplitComma(item.GetStringOrDefault("Language"));
        var rating = double.TryParse(item.GetStringOrDefault("imdbRating"), NumberStyles.Any, CultureInfo.InvariantCulture, out var ratingValue) ? ratingValue : (double?)null;
        var votes = double.TryParse(item.GetStringOrDefault("imdbVotes")?.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out var voteValue) ? voteValue : (double?)null;
        if (rating is not null) work.LocalizedFields.Add(new() { FieldName = "imdb_rating", ChineseValue = rating.Value.ToString("0.0", CultureInfo.InvariantCulture), Source = Name });
        if (votes is not null) work.LocalizedFields.Add(new() { FieldName = "imdb_votes", ChineseValue = voteValue.ToString(CultureInfo.InvariantCulture), Source = Name });
        return work;
    }

    private static int? ParseMinutes(string? value)
    {
        var number = value?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return int.TryParse(number, out var minutes) ? minutes : null;
    }

    private static string? ValidImageUrl(string? value) => string.IsNullOrWhiteSpace(value) || value.Equals("N/A", StringComparison.OrdinalIgnoreCase) ? null : value;
    private static List<string> SplitComma(string? value) => value?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(x => !x.Equals("N/A", StringComparison.OrdinalIgnoreCase)).ToList() ?? [];
}

/// <summary>
/// 豆瓣作品页补充源。豆瓣没有在这里做无边界全站搜索，只接受用户已经提供的 subject ID 或作品链接。
/// </summary>
public sealed class DoubanMetadataSource : IMetadataSource
{
    private readonly HttpClient _http;

    public DoubanMetadataSource(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 CinemaAtlas/0.1");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.7");
    }

    public string Name => "豆瓣";
    public bool IsConfigured => true;
    public Task<IReadOnlyList<PersonSearchResult>> SearchPeopleAsync(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PersonSearchResult>>([]);
    public Task<IReadOnlyList<PersonCredit>> GetFilmographyAsync(Person person, CreditRole role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PersonCredit>>([]);

    public async Task<MediaWork?> GetWorkAsync(string sourceId, MediaKind kind, CancellationToken ct = default)
    {
        var subjectId = NormalizeSubjectId(sourceId);
        if (subjectId is null) return null;

        using var response = await _http.GetAsync($"https://movie.douban.com/subject/{subjectId}/", ct);
        if (!response.IsSuccessStatusCode) return null;

        var html = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(html)) return null;

        var reviewedTitle = ElementValue(html, "v:itemreviewed");
        var titleRaw = reviewedTitle ?? MetaValue(html, "og:title") ?? JsonLdValue(html, "name");
        var synopsis = ElementValue(html, "v:summary") ?? MetaValue(html, "og:description") ?? JsonLdValue(html, "description");
        var poster = ToAbsoluteUrl(MetaValue(html, "og:image") ?? JsonLdValue(html, "image"));
        var releaseText = ElementValue(html, "v:initialReleaseDate") ?? JsonLdValue(html, "datePublished");
        var releaseDate = ParseDate(releaseText);
        var runtime = ParseMinutes(ElementValue(html, "v:runtime") ?? JsonLdValue(html, "duration"));
        var (titleZh, originalTitle) = ParseTitles(titleRaw);

        // 验证页通常只有脚本和表单，没有任何作品标题或元数据；不要把它写入本地资料库。
        if (titleRaw is null && synopsis is null && poster is null) return null;

        var work = new MediaWork
        {
            Kind = kind,
            TitleZh = titleZh ?? "未命名作品",
            OriginalTitle = originalTitle,
            SynopsisZh = synopsis,
            OriginalSynopsis = synopsis,
            Year = releaseDate?.Year ?? ParseYear(JsonLdValue(html, "datePublished")),
            ReleaseDate = releaseDate,
            RuntimeMinutes = runtime,
            PosterUrl = poster,
            PrimarySource = Name,
            SourceUrl = MetaValue(html, "og:url") ?? $"https://movie.douban.com/subject/{subjectId}/",
            ExternalIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Name] = subjectId }
        };

        work.Genres = ElementValues(html, "v:genre").ToList();
        work.Countries = ElementValues(html, "v:country").ToList();
        work.Languages = ElementValues(html, "v:language").ToList();

        var ratingText = ElementValue(html, "v:average") ?? JsonLdNestedValue(html, "aggregateRating", "ratingValue");
        if (ParseDouble(ratingText) is { } rating)
        {
            work.LocalizedFields.Add(new() { FieldName = "douban_rating", ChineseValue = rating.ToString("0.0", CultureInfo.InvariantCulture), OriginalValue = ratingText, Source = Name });
        }

        var votesText = ElementValue(html, "v:votes") ?? JsonLdNestedValue(html, "aggregateRating", "ratingCount");
        if (ParseCount(votesText) is { } votes)
        {
            work.LocalizedFields.Add(new() { FieldName = "douban_votes", ChineseValue = votes.ToString(CultureInfo.InvariantCulture), OriginalValue = votesText, Source = Name });
        }

        return work;
    }

    public static string? NormalizeSubjectId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        if (Regex.IsMatch(text, @"^\d+$", RegexOptions.CultureInvariant)) return text;
        var match = Regex.Match(text, @"(?:movie\.)?douban\.com/subject/(?<id>\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match.Groups["id"].Value : null;
    }

    private static string? MetaValue(string html, string name)
    {
        foreach (Match tag in Regex.Matches(html, @"<meta\b(?<attributes>[^>]*)>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant))
        {
            var attributes = ParseAttributes(tag.Groups["attributes"].Value);
            var key = attributes.GetValueOrDefault("property") ?? attributes.GetValueOrDefault("name");
            if (key?.Equals(name, StringComparison.OrdinalIgnoreCase) == true) return CleanText(attributes.GetValueOrDefault("content"));
        }
        return null;
    }

    private static string? ElementValue(string html, string property)
    {
        var values = ElementValuesWithContent(html, property).ToList();
        return values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
    }

    private static IEnumerable<string> ElementValues(string html, string property) =>
        ElementValuesWithContent(html, property).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> ElementValuesWithContent(string html, string property)
    {
        var pattern = $@"<(?<tag>[A-Za-z][A-Za-z0-9:-]*)\b(?<attributes>[^>]*?\bproperty\s*=\s*[""']{Regex.Escape(property)}[""'][^>]*)>(?<value>.*?)</\k<tag>\s*>";
        foreach (Match match in Regex.Matches(html, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant))
        {
            var attributes = ParseAttributes(match.Groups["attributes"].Value);
            var content = CleanText(attributes.GetValueOrDefault("content"));
            yield return content ?? CleanText(match.Groups["value"].Value) ?? "";
        }
    }

    private static Dictionary<string, string> ParseAttributes(string value)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Regex.Matches(value, @"(?<name>[A-Za-z_:][A-Za-z0-9_.:-]*)\s*=\s*(?<quote>[""'])(?<value>.*?)\k<quote>", RegexOptions.Singleline | RegexOptions.CultureInvariant))
            result[match.Groups["name"].Value] = WebUtility.HtmlDecode(match.Groups["value"].Value);
        return result;
    }

    private static string? CleanText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = Regex.Replace(value, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        text = Regex.Replace(text, @"<[^>]+>", " ", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        text = WebUtility.HtmlDecode(text).Replace('\u00A0', ' ');
        return Regex.Replace(text, @"[ \t]+", " ", RegexOptions.CultureInvariant).Trim();
    }

    private static IEnumerable<JsonElement> JsonLdObjects(string html)
    {
        foreach (Match match in Regex.Matches(html, @"<script\b[^>]*type\s*=\s*[""']application/ld\+json[""'][^>]*>(?<json>.*?)</script>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant))
        {
            JsonDocument? document;
            try { document = JsonDocument.Parse(WebUtility.HtmlDecode(match.Groups["json"].Value.Trim())); }
            catch (JsonException)
            {
                document = null;
            }

            if (document is not null)
            {
                using (document)
                foreach (var item in EnumerateJsonObjects(document.RootElement)) yield return item.Clone();
            }
        }
    }

    private static IEnumerable<JsonElement> EnumerateJsonObjects(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                foreach (var nested in EnumerateJsonObjects(item)) yield return nested;
            yield break;
        }

        if (element.ValueKind != JsonValueKind.Object) yield break;
        yield return element;
        if (element.TryGetProperty("@graph", out var graph))
            foreach (var item in EnumerateJsonObjects(graph)) yield return item;
    }

    private static string? JsonLdValue(string html, string property)
    {
        foreach (var item in JsonLdObjects(html))
        {
            if (!item.TryGetProperty(property, out var value)) continue;
            if (value.ValueKind == JsonValueKind.Array) return value.EnumerateArray().Select(x => x.ToString()).FirstOrDefault();
            return value.ToString();
        }
        return null;
    }

    private static string? JsonLdNestedValue(string html, string parent, string property)
    {
        foreach (var item in JsonLdObjects(html))
        {
            if (!item.TryGetProperty(parent, out var nested) || nested.ValueKind != JsonValueKind.Object) continue;
            if (nested.TryGetProperty(property, out var value)) return value.ToString();
        }
        return null;
    }

    private static (string? TitleZh, string? OriginalTitle) ParseTitles(string? value)
    {
        var title = CleanText(value);
        if (title is null) return (null, null);
        title = Regex.Replace(title, @"\s*[\(\[]\u8C46\u74E3[\)\]]\s*$", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();
        var segments = title.Split([" / ", " | ", "\uFF5C"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var display = segments.FirstOrDefault(ContainsChinese) ?? segments.FirstOrDefault() ?? title;
        string? original = segments.FirstOrDefault(x => !ContainsChinese(x) && !x.Equals(display, StringComparison.OrdinalIgnoreCase));
        if (original is null && ContainsChinese(display))
        {
            var latin = Regex.Match(display, @"(?<original>[A-Za-z][A-Za-z0-9 .:'&!?()\-\u2013]{2,})", RegexOptions.CultureInvariant);
            if (latin.Success && latin.Index > 0)
            {
                original = latin.Groups["original"].Value.Trim();
                display = display[..latin.Index].Trim(' ', '-', '/', '\u00B7');
            }
        }
        return (display, string.IsNullOrWhiteSpace(original) ? null : original);
    }

    private static bool ContainsChinese(string value) => value.Any(ch => ch >= '\u3400' && ch <= '\u9FFF');

    private static DateOnly? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var match = Regex.Match(value, @"\d{4}[-/]\d{1,2}[-/]\d{1,2}", RegexOptions.CultureInvariant);
        return DateOnly.TryParse(match.Success ? match.Value.Replace('/', '-') : value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }

    private static int? ParseYear(string? value) => int.TryParse(value is { Length: >= 4 } ? value[..4] : null, NumberStyles.Integer, CultureInfo.InvariantCulture, out var year) ? year : null;

    private static int? ParseMinutes(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var iso = Regex.Match(value, @"PT(?:(?<hours>\d+)H)?(?:(?<minutes>\d+)M)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (iso.Success)
        {
            var hours = int.TryParse(iso.Groups["hours"].Value, out var h) ? h : 0;
            var minutes = int.TryParse(iso.Groups["minutes"].Value, out var m) ? m : 0;
            return hours * 60 + minutes;
        }
        var match = Regex.Match(value, @"\d+", RegexOptions.CultureInvariant);
        return int.TryParse(match.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : null;
    }

    private static double? ParseDouble(string? value) => double.TryParse(value?.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out var result) ? result : null;

    private static long? ParseCount(string? value)
    {
        var match = Regex.Match(value ?? "", @"[\d,]+", RegexOptions.CultureInvariant);
        return long.TryParse(match.Value.Replace(",", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : null;
    }

    private static string? ToAbsoluteUrl(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.StartsWith("//", StringComparison.Ordinal) ? $"https:{value}" : value;
}

public sealed class BangumiMetadataSource : IMetadataSource
{
    private readonly HttpClient _http;

    public BangumiMetadataSource(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("CinemaAtlas/0.1 (personal catalog)");
    }

    public string Name => "Bangumi";
    public bool IsConfigured => true;
    public Task<IReadOnlyList<PersonSearchResult>> SearchPeopleAsync(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PersonSearchResult>>([]);
    public Task<IReadOnlyList<PersonCredit>> GetFilmographyAsync(Person person, CreditRole role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PersonCredit>>([]);

    public async Task<MediaWork?> GetWorkAsync(string sourceId, MediaKind kind, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sourceId)) return null;
        using var response = await _http.GetAsync($"https://api.bgm.tv/v0/subjects/{Uri.EscapeDataString(sourceId)}", ct);
        if (!response.IsSuccessStatusCode) return null;
        var item = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        var titleZh = item.GetStringOrDefault("name_cn") ?? item.GetStringOrDefault("name") ?? "\u672A\u547D\u540D\u52A8\u753B";
        var original = item.GetStringOrDefault("name");
        var work = new MediaWork
        {
            Kind = kind,
            TitleZh = titleZh,
            OriginalTitle = original,
            SynopsisZh = item.GetStringOrDefault("summary"),
            OriginalSynopsis = item.GetStringOrDefault("summary"),
            Year = DateTime.TryParse(item.GetStringOrDefault("date"), out var date) ? date.Year : null,
            PrimarySource = Name,
            SourceUrl = $"https://bgm.tv/subject/{sourceId}",
            ExternalIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Name] = sourceId }
        };
        if (item.GetPropertyOrDefault("images").GetStringOrDefault("large") is { } poster) work.PosterUrl = poster;
        var score = item.GetPropertyOrDefault("rating").GetDoubleOrNull("score");
        if (score is not null) work.LocalizedFields.Add(new() { FieldName = "bangumi_rating", ChineseValue = score.Value.ToString("0.0", CultureInfo.InvariantCulture), Source = Name });
        var votes = item.GetPropertyOrDefault("rating").GetInt32OrNull("total");
        if (votes is not null) work.LocalizedFields.Add(new() { FieldName = "bangumi_votes", ChineseValue = votes.Value.ToString(CultureInfo.InvariantCulture), Source = Name });
        return work;
    }
}

/// <summary>Unconfigured sources keep an explicit status and never fabricate ranking data.</summary>
public sealed class UnconfiguredMetadataSource : IMetadataSource
{
    public UnconfiguredMetadataSource(string name) => Name = name;
    public string Name { get; }
    public bool IsConfigured => false;
    public Task<IReadOnlyList<PersonSearchResult>> SearchPeopleAsync(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PersonSearchResult>>([]);
    public Task<IReadOnlyList<PersonCredit>> GetFilmographyAsync(Person person, CreditRole role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PersonCredit>>([]);
    public Task<MediaWork?> GetWorkAsync(string sourceId, MediaKind kind, CancellationToken ct = default) => Task.FromResult<MediaWork?>(null);
}

internal static class JsonElementExtensions
{
    public static string? GetStringOrDefault(this JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }

    public static int GetInt32OrDefault(this JsonElement element, string property) => element.GetInt32OrNull(property) ?? 0;

    public static int? GetInt32OrNull(this JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var result) ? result : int.TryParse(value.ToString(), out result) ? result : null;
    }

    public static double? GetDoubleOrNull(this JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var result) ? result : double.TryParse(value.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out result) ? result : null;
    }

    public static JsonElement GetPropertyOrDefault(this JsonElement element, string property) => element.TryGetProperty(property, out var value) ? value : default;
}
