namespace CinemaAtlas.Core;

public sealed class CatalogService
{
    private readonly CinemaDatabase _database;
    private readonly IReadOnlyList<IMetadataSource> _sources;

    public CatalogService(CinemaDatabase database, IEnumerable<IMetadataSource>? sources = null)
    {
        _database = database;
        _sources = sources?.ToList() ?? [];
    }

    public CinemaDatabase Database => _database;
    public IReadOnlyList<IMetadataSource> Sources => _sources;

    public Task InitializeAsync(CancellationToken ct = default) => _database.InitializeAsync(ct);

    public async Task SeedDemoAsync(CancellationToken ct = default)
    {
        var demo = DemoCatalog.Build();
        var people = new Dictionary<Guid, Person>();
        foreach (var demoPerson in demo.People)
        {
            var existing = demoPerson.ExternalIds.TryGetValue("Demo", out var sourceId)
                ? await _database.FindPersonByExternalIdAsync("Demo", sourceId, ct)
                : (await _database.SearchPeopleAsync(demoPerson.NameZh, ct)).FirstOrDefault()?.Person;
            if (existing is not null) demoPerson.Id = existing.Id;
            await _database.UpsertPersonAsync(demoPerson, ct);
            people[demoPerson.Id] = demoPerson;
        }

        var works = new Dictionary<Guid, MediaWork>();
        foreach (var demoWork in demo.Works)
        {
            MediaWork? existing = null;
            foreach (var id in demoWork.ExternalIds)
            {
                existing = await _database.FindWorkByExternalIdAsync(id.Key, id.Value, ct);
                if (existing is not null) break;
            }
            if (existing is not null) demoWork.Id = existing.Id;
            await _database.UpsertWorkAsync(demoWork, ct);
            works[demoWork.Id] = demoWork;
        }

        foreach (var credit in demo.Credits)
        {
            if (people.TryGetValue(credit.PersonId, out var person) && works.TryGetValue(credit.WorkId, out var work))
                await _database.AddCreditAsync(new Credit { PersonId = person.Id, WorkId = work.Id, Role = credit.Role, CharacterZh = credit.CharacterZh, CharacterOriginal = credit.CharacterOriginal, BillingOrder = credit.BillingOrder }, ct);
        }

        var existingMetrics = await _database.GetMetricsAsync(ct);
        foreach (var metric in demo.Metrics)
        {
            if (!works.TryGetValue(metric.WorkId, out var work)) continue;
            if (existingMetrics.Any(x => x.WorkId == work.Id && x.Kind == metric.Kind && x.Source.Equals(metric.Source, StringComparison.OrdinalIgnoreCase) && x.Market == metric.Market)) continue;
            await _database.AddMetricAsync(new MetricSnapshot { WorkId = work.Id, Kind = metric.Kind, Value = metric.Value, Unit = metric.Unit, Market = metric.Market, Source = metric.Source, CapturedAt = metric.CapturedAt, PeriodStart = metric.PeriodStart, PeriodEnd = metric.PeriodEnd }, ct);
        }

        foreach (var series in demo.Works.Where(x => x.Kind == MediaKind.Series))
        {
            var actual = works[series.Id];
            if (actual.OriginalTitle == "Breaking Bad") await EnsureSeriesHierarchyAsync(actual, [7, 13, 13, 13, 16], ct);
            if (actual.OriginalTitle == "\uC624\uC9D5\uC5B4 \uAC8C\uC784") await EnsureSeriesHierarchyAsync(actual, [9, 7], ct);
        }
    }

    public Task<IReadOnlyList<MediaWork>> GetWorksAsync(CancellationToken ct = default) => _database.GetWorksAsync(ct: ct);

    public async Task<Person?> GetPersonDetailsAsync(Person person, CancellationToken ct = default)
    {
        foreach (var source in MetadataSourceRouter.ForPerson(person, _sources).OfType<IPersonMetadataSource>())
        {
            try
            {
                var details = await source.GetPersonAsync(person, ct);
                if (details is not null) return details;
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
            catch (System.Text.Json.JsonException) { }
        }
        return null;
    }

    public async Task<IReadOnlyList<PersonSearchResult>> SearchPeopleAsync(string query, CancellationToken ct = default)
    {
        var result = (await _database.SearchPeopleAsync(query, ct)).ToList();
        if (string.IsNullOrWhiteSpace(query)) return result;

        foreach (var source in _sources.Where(x => x.IsConfigured))
        {
            try
            {
                foreach (var item in await source.SearchPeopleAsync(query, ct))
                {
                    var same = result.FirstOrDefault(x => NamesMatch(x.Person, item.Person) || HasSameExternalId(x.Person, item.Person));
                    if (same is null) result.Add(item);
                }
            }
            catch (HttpRequestException)
            {
                // One unavailable provider must not disable the local catalog.
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                // Provider timeout: keep local results and show its state in Settings.
            }
        }
        return result.OrderByDescending(x => x.CreditCount).ThenBy(x => x.Person.NameZh).ToList();
    }

    public async Task<IReadOnlyList<PersonCredit>> GetPersonCreditsAsync(Guid personId, CreditRole? role = null, CancellationToken ct = default)
    {
        var local = (await _database.GetPersonCreditsAsync(personId, role, ct)).ToList();
        var person = local.FirstOrDefault()?.Person ?? (await _database.SearchPeopleAsync("", ct)).Select(x => x.Person).FirstOrDefault(x => x.Id == personId);
        return person is null ? local : await AddExternalCreditsAsync(person, local, role, ct);
    }

    public async Task<IReadOnlyList<PersonCredit>> GetPersonCreditsAsync(Person person, CreditRole? role = null, CancellationToken ct = default)
    {
        var local = (await _database.GetPersonCreditsAsync(person.Id, role, ct)).ToList();
        var storedPerson = local.FirstOrDefault()?.Person;
        return await AddExternalCreditsAsync(storedPerson ?? person, local, role, ct);
    }

    private async Task<IReadOnlyList<PersonCredit>> AddExternalCreditsAsync(Person person, List<PersonCredit> local, CreditRole? role, CancellationToken ct)
    {

        var roles = role is null ? Enum.GetValues<CreditRole>() : [role.Value];
        foreach (var source in MetadataSourceRouter.ForPerson(person, _sources))
        {
            if (!person.ExternalIds.ContainsKey(source.Name)) continue;
            foreach (var creditRole in roles)
            {
                try
                {
                    var remote = await source.GetFilmographyAsync(person, creditRole, ct);
                    local.AddRange(remote.Where(x => !local.Any(y => SameCredit(y, x))));
                }
                catch (HttpRequestException) { }
                catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
            }
        }
        return local.OrderByDescending(x => x.Work.Year ?? 0).ThenBy(x => x.Work.TitleZh).ToList();
    }

    public async Task<ImportResult> ImportPersonWorksAsync(IEnumerable<PersonCredit> credits, CancellationToken ct = default)
    {
        var selected = credits.ToList();
        if (selected.Count == 0) return new(0, 0, 0, "\u672C\u5730");
        var works = new Dictionary<string, MediaWork>(StringComparer.OrdinalIgnoreCase);
        var people = new Dictionary<string, Person>(StringComparer.OrdinalIgnoreCase);
        var importedCredits = new HashSet<(Guid PersonId, Guid WorkId, CreditRole Role)>();
        var metricsCount = 0;
        foreach (var item in selected)
        {
            var personKey = EntityKey(item.Person.ExternalIds, item.Person.NameZh, item.Person.OriginalName);
            if (!people.TryGetValue(personKey, out var person))
            {
                var personDetails = await GetPersonDetailsAsync(item.Person, ct);
                person = await ResolveExistingPersonAsync(personDetails ?? item.Person, ct);
                await _database.UpsertPersonAsync(person, ct);
                people[personKey] = person;
            }

            var workKey = EntityKey(item.Work.ExternalIds, item.Work.Kind.ToString(), item.Work.OriginalTitle, item.Work.TitleZh, item.Work.Year?.ToString());
            if (!works.TryGetValue(workKey, out var work))
            {
                work = await ResolveExistingWorkAsync(await EnrichWorkAsync(item.Work, ct), ct);
                await _database.UpsertWorkAsync(work, ct);
                if (work.Seasons.Count > 0) await PersistSeriesHierarchyAsync(work, ct);
                metricsCount += await AddProviderMetricsAsync(work, ct);
                works[workKey] = work;
            }

            var credit = new Credit
            {
                PersonId = person.Id,
                WorkId = work.Id,
                Role = item.Credit.Role,
                CharacterZh = item.Credit.CharacterZh,
                CharacterOriginal = item.Credit.CharacterOriginal,
                BillingOrder = item.Credit.BillingOrder
            };
            await _database.AddCreditAsync(credit, ct);
            importedCredits.Add((person.Id, work.Id, credit.Role));
        }
        return new(works.Count, importedCredits.Count, metricsCount, selected.FirstOrDefault()?.Work.PrimarySource ?? "\u5728\u7EBF\u8D44\u6599");
    }

    public async Task<MediaWork?> RefreshWorkAsync(Guid workId, CancellationToken ct = default)
    {
        var current = await _database.GetWorkAsync(workId, ct);
        if (current is null) return null;
        var refreshedAny = false;
        var sources = MetadataSourceRouter.ForWork(current, _sources)
            .Concat(_sources.Where(x => x.IsConfigured))
            .DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
        {
            var sourceId = current.ExternalIds.GetValueOrDefault(source.Name);
            if (source is OmdbMetadataSource) sourceId ??= current.ExternalIds.GetValueOrDefault("IMDb");
            MediaWork? refreshed;
            try
            {
                refreshed = source is TmdbMetadataSource tmdb && string.IsNullOrWhiteSpace(sourceId) &&
                    current.ExternalIds.TryGetValue("IMDb", out var imdbId)
                    ? await tmdb.GetWorkByExternalIdAsync(imdbId, current.Kind, ct)
                    : string.IsNullOrWhiteSpace(sourceId) ? null : await source.GetWorkAsync(sourceId, current.Kind, ct);
            }
            catch (HttpRequestException) { continue; }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { continue; }
            catch (System.Text.Json.JsonException) { continue; }
            if (refreshed is null) continue;
            if (!string.IsNullOrWhiteSpace(sourceId)) refreshed.ExternalIds[source.Name] = sourceId;
            var merged = MergeWorkDetails(current, refreshed);
            if (merged.Kind == MediaKind.Series && source is ISeriesMetadataSource seriesSource)
            {
                try
                {
                    var seasons = await seriesSource.GetSeasonsAsync(merged, ct);
                    if (seasons.Count > 0) merged.Seasons = MergeSeasons(current.Seasons, seasons).ToList();
                }
                catch (HttpRequestException) { }
                catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
            }
            await _database.UpsertWorkAsync(merged, ct);
            if (merged.Seasons.Count > 0) await PersistSeriesHierarchyAsync(merged, ct);
            await AddProviderMetricsAsync(merged, ct);
            current = merged;
            refreshedAny = true;
        }
        return refreshedAny ? await _database.GetWorkAsync(workId, ct) : null;
    }

    public async Task<int> RefreshAllWorksAsync(CancellationToken ct = default)
    {
        var works = await _database.GetWorksAsync(ct: ct);
        var refreshed = 0;
        foreach (var work in works)
        {
            if (await RefreshWorkAsync(work.Id, ct) is not null) refreshed++;
        }
        return refreshed;
    }

    private static MediaWork MergeWorkDetails(MediaWork current, MediaWork incoming)
    {
        incoming.Id = current.Id;
        incoming.CreatedAt = current.CreatedAt;
        incoming.Files = current.Files;
        incoming.WatchState = current.WatchState;
        incoming.IsFavorite = current.IsFavorite;
        incoming.TitleZh = Prefer(incoming.TitleZh, current.TitleZh) ?? current.TitleZh;
        incoming.OriginalTitle = Prefer(incoming.OriginalTitle, current.OriginalTitle);
        incoming.SynopsisZh = Prefer(incoming.SynopsisZh, current.SynopsisZh);
        incoming.OriginalSynopsis = Prefer(incoming.OriginalSynopsis, current.OriginalSynopsis);
        incoming.PosterUrl = Prefer(incoming.PosterUrl, current.PosterUrl);
        incoming.BackdropUrl = Prefer(incoming.BackdropUrl, current.BackdropUrl);
        incoming.TaglineZh = Prefer(incoming.TaglineZh, current.TaglineZh);
        incoming.OriginalTagline = Prefer(incoming.OriginalTagline, current.OriginalTagline);
        incoming.RuntimeMinutes ??= current.RuntimeMinutes;
        incoming.ReleaseDate ??= current.ReleaseDate;
        incoming.StatusZh = Prefer(incoming.StatusZh, current.StatusZh);
        incoming.OriginalStatus = Prefer(incoming.OriginalStatus, current.OriginalStatus);
        incoming.SourceUrl = Prefer(incoming.SourceUrl, current.SourceUrl);
        incoming.Aliases = MergeStrings(current.Aliases, incoming.Aliases);
        incoming.Countries = MergeStrings(current.Countries, incoming.Countries);
        incoming.Genres = MergeStrings(current.Genres, incoming.Genres);
        incoming.Languages = MergeStrings(current.Languages, incoming.Languages);
        incoming.ExternalIds = current.ExternalIds
            .Concat(incoming.ExternalIds)
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.Last().Value, StringComparer.OrdinalIgnoreCase);
        incoming.LocalizedFields = current.LocalizedFields
            .Concat(incoming.LocalizedFields)
            .GroupBy(x => x.FieldName, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Last())
            .ToList();
        incoming.Seasons = incoming.Seasons.Count == 0 ? current.Seasons : MergeSeasons(current.Seasons, incoming.Seasons).ToList();
        incoming.UpdatedAt = DateTime.UtcNow;
        return incoming;
    }

    private static IReadOnlyList<Season> MergeSeasons(IReadOnlyList<Season> current, IReadOnlyList<Season> incoming)
    {
        var result = new List<Season>();
        foreach (var season in incoming.OrderBy(x => x.Number))
        {
            var existing = current.FirstOrDefault(x => x.Number == season.Number);
            if (existing is null)
            {
                result.Add(season);
                continue;
            }

            season.Id = existing.Id;
            season.WorkId = existing.WorkId;
            season.TitleZh = Prefer(season.TitleZh, existing.TitleZh) ?? season.TitleZh;
            season.OriginalTitle = Prefer(season.OriginalTitle, existing.OriginalTitle);
            season.Year ??= existing.Year;
            season.Episodes = existing.Episodes
                .Concat(season.Episodes)
                .GroupBy(x => x.Number)
                .Select(x => x.Last())
                .OrderBy(x => x.Number)
                .ToList();
            foreach (var episode in season.Episodes) episode.SeasonId = season.Id;
            result.Add(season);
        }

        result.AddRange(current.Where(x => result.All(y => y.Number != x.Number)).OrderBy(x => x.Number));
        return result.OrderBy(x => x.Number).ToList();
    }

    private static List<string> MergeStrings(IEnumerable<string> current, IEnumerable<string> incoming) =>
        current.Concat(incoming).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string? Prefer(string? incoming, string? current) => string.IsNullOrWhiteSpace(incoming) ? current : incoming;

    public async Task<int> BindFilesAsync(Guid workId, IEnumerable<string> paths, CancellationToken ct = default)
    {
        var work = await _database.GetWorkAsync(workId, ct);
        if (work is null) return 0;
        var existing = work.Files.Select(x => x.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        foreach (var path in paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var info = new FileInfo(path);
            if (!existing.Add(info.FullName)) continue;
            var isPreferred = existing.Count == 1;
            var episode = await ResolveEpisodeAsync(work, info.Name, ct);
            await _database.UpsertFileAsync(new MediaFile
            {
                WorkId = work.Id, EpisodeId = episode?.Id, FilePath = info.FullName, OriginalFileName = info.Name, FileSize = info.Length,
                FileModifiedAt = info.LastWriteTimeUtc, IsAvailable = true, IsPreferred = isPreferred
            }, ct);
            count++;
        }
        return count;
    }

    public async Task<bool> UnbindFirstFileAsync(Guid workId, CancellationToken ct = default)
    {
        var work = await _database.GetWorkAsync(workId, ct);
        var file = work?.Files.FirstOrDefault();
        if (file is null) return false;
        await _database.DeleteFileAsync(file.Id, ct);
        return true;
    }

    public async Task<ScanResult> ScanFolderAsync(string rootPath, CancellationToken ct = default)
    {
        if (!Directory.Exists(rootPath)) return new(0, 0, 0, 0, ["\u76EE\u5F55\u4E0D\u5B58\u5728\u3002"]);
        var paths = Directory.EnumerateFiles(rootPath, "*.*", SearchOption.AllDirectories).Where(TitleMatcher.IsVideoFile).ToList();
        var works = (await _database.GetWorksAsync(ct: ct)).ToList();
        var messages = new List<string>();
        var pendingMatches = new List<MatchReviewItem>();
        var knownPaths = works.SelectMany(x => x.Files).Select(x => x.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bound = 0; var newWorks = 0; var review = 0;
        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            var info = new FileInfo(path);
            if (!knownPaths.Add(info.FullName))
            {
                messages.Add($"\u5DF2\u8DF3\u8FC7\u5DF2\u7ED1\u5B9A\u6587\u4EF6\uFF1A{info.Name}");
                continue;
            }

            var imdb = TitleMatcher.ExtractImdbId(info.Name);
            var work = imdb is not null ? works.FirstOrDefault(x => x.ExternalIds.TryGetValue("IMDb", out var id) && id.Equals(imdb, StringComparison.OrdinalIgnoreCase)) : null;
            var bestScore = work is null ? 0 : 100;
            if (work is null)
            {
                var candidates = works.Select(x => (Work: x, Score: TitleMatcher.Score(x, info.Name))).OrderByDescending(x => x.Score).ToList();
                var best = candidates.FirstOrDefault();
                if (best.Work is not null && best.Score >= 80) { work = best.Work; bestScore = best.Score; }
                else if (best.Work is not null && best.Score >= 50)
                {
                    review++;
                    var candidateRows = candidates
                        .Where(x => x.Work is not null && x.Score >= 40)
                        .Take(5)
                        .Select(x => new MatchCandidate(x.Work.Id, x.Work.TitleZh, x.Work.OriginalTitle, x.Work.Kind, x.Work.Year, x.Work.PrimarySource, x.Work.Availability, x.Score))
                        .ToList();
                    pendingMatches.Add(new MatchReviewItem(info.FullName, info.Name, imdb, TitleMatcher.ExtractYear(info.Name), TitleMatcher.ExtractSeasonEpisode(info.Name)?.Season, TitleMatcher.ExtractSeasonEpisode(info.Name)?.Episode, candidateRows));
                    messages.Add($"\u5F85\u590D\u6838\u5339\u914D\uFF1A{info.Name} \u2192 {best.Work.TitleZh}\uFF08{best.Score} \u5206\uFF09");
                    continue;
                }
            }
            if (work is null)
            {
                var episodeMarker = TitleMatcher.ExtractSeasonEpisode(info.Name);
                work = new MediaWork
                {
                    Kind = episodeMarker is null ? MediaKind.Movie : MediaKind.Series,
                    TitleZh = TitleMatcher.CleanFileTitle(info.Name),
                    OriginalTitle = TitleMatcher.CleanFileTitle(info.Name),
                    PrimarySource = "\u672C\u5730\u626B\u63CF",
                    Year = TitleMatcher.ExtractYear(info.Name),
                    ExternalIds = imdb is null ? new(StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase) { ["IMDb"] = imdb }
                };
                await _database.UpsertWorkAsync(work, ct);
                works.Add(work); newWorks++;
            }
            var episode = await ResolveEpisodeAsync(work, info.Name, ct);
            var file = new MediaFile { WorkId = work.Id, EpisodeId = episode?.Id, FilePath = info.FullName, OriginalFileName = info.Name, FileSize = info.Length, FileModifiedAt = info.LastWriteTimeUtc, IsAvailable = true, IsPreferred = !work.Files.Any() };
            await _database.UpsertFileAsync(file, ct);
            work.Files.Add(file);
            bound++;
            messages.Add(bestScore >= 80 ? $"\u5DF2\u81EA\u52A8\u5339\u914D\uFF1A{info.Name} \u2192 {work.TitleZh}" : $"\u5DF2\u5EFA\u7ACB\u672C\u5730\u8D44\u6599\u5E76\u7ED1\u5B9A\uFF1A{info.Name}");
        }
        return new(paths.Count, bound, newWorks, review, messages, pendingMatches);
    }

    public Task SetWatchlistAsync(Guid workId, WatchState state, string note = "", CancellationToken ct = default) => _database.SetWatchlistAsync(workId, state, note, ct);
    public Task SetFavoriteAsync(Guid workId, bool favorite, CancellationToken ct = default) => _database.SetFavoriteAsync(workId, favorite, ct);
    public Task RecordPlayAsync(Guid workId, bool completed, long watchSeconds, CancellationToken ct = default) => _database.RecordPlayAsync(workId, completed, watchSeconds, ct);
    public Task RecordPlayAsync(Guid workId, Guid? episodeId, bool completed, long watchSeconds, CancellationToken ct = default) => _database.RecordPlayAsync(workId, episodeId, completed, watchSeconds, ct);

    public async Task<IReadOnlyList<RankingRow>> GetRankingAsync(MetricKind metric, RankingFilter? filter = null, CancellationToken ct = default)
    {
        filter ??= new();
        var metrics = (await _database.GetMetricsAsync(ct)).ToList();
        if (metric.IsPersonal())
        {
            var stats = await _database.GetPersonalStatsAsync(ct);
            metrics.AddRange(stats.Select(x => new MetricSnapshot { WorkId = x.WorkId, Kind = metric, Source = "\u672C\u673A", Unit = UiTextUnit(metric), Value = metric switch { MetricKind.PersonalPlayCount => x.PlayCount, MetricKind.PersonalCompletedCount => x.CompletedCount, MetricKind.PersonalCompletionRate => x.PlayCount == 0 ? 0 : x.CompletedCount * 100d / x.PlayCount, MetricKind.PersonalWatchMinutes => x.TotalWatchSeconds / 60d, MetricKind.PersonalFavoriteCount => x.IsFavorite ? 1 : 0, MetricKind.PersonalRecentHeat => x.LastPlayedAt is null ? 0 : Math.Max(0, 100 - (DateTime.UtcNow - x.LastPlayedAt.Value).TotalDays), _ => 0 }, CapturedAt = x.LastPlayedAt ?? DateTime.UtcNow }));
        }
        return RankingEngine.Build(await _database.GetWorksAsync(ct: ct), metrics, new(metric, DisplayNames.Metric(metric), true, filter.Source, filter.Market), filter);
    }

    public IReadOnlyList<SourceDescriptor> DescribeSources(MetadataSettings settings) => SourceCatalog.Describe(settings.TmdbApiKey, settings.OmdbApiKey, settings.KobisApiKey, _sources.Any(x => x.Name == "TVmaze" && x.IsConfigured));

    private async Task<MediaWork> EnrichWorkAsync(MediaWork incoming, CancellationToken ct)
    {
        var source = MetadataSourceRouter.ForWork(incoming, _sources)
            .FirstOrDefault(x => !string.IsNullOrWhiteSpace(SourceIdFor(incoming, x)));
        if (source is null) return incoming;

        var sourceId = SourceIdFor(incoming, source);
        if (string.IsNullOrWhiteSpace(sourceId)) return incoming;
        try
        {
            var details = await source.GetWorkAsync(sourceId, incoming.Kind, ct);
            if (details is null) return incoming;

            details.Id = incoming.Id;
            details.CreatedAt = incoming.CreatedAt;
            details.Files = incoming.Files;
            details.WatchState = incoming.WatchState;
            details.IsFavorite = incoming.IsFavorite;
            details.Aliases = incoming.Aliases.Concat(details.Aliases).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            details.ExternalIds = incoming.ExternalIds
                .Concat(details.ExternalIds)
                .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.Last().Value, StringComparer.OrdinalIgnoreCase);
            details.LocalizedFields = incoming.LocalizedFields
                .Concat(details.LocalizedFields)
                .GroupBy(x => x.FieldName, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.Last())
                .ToList();

            if (details.Kind == MediaKind.Series && source is ISeriesMetadataSource seriesSource)
            {
                var seasons = await seriesSource.GetSeasonsAsync(details, ct);
                if (seasons.Count > 0) details.Seasons = seasons.ToList();
            }
            return details;
        }
        catch (HttpRequestException) { return incoming; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return incoming; }
        catch (System.Text.Json.JsonException) { return incoming; }
    }

    private static string? SourceIdFor(MediaWork work, IMetadataSource source) =>
        source is OmdbMetadataSource
            ? work.ExternalIds.GetValueOrDefault("IMDb") ?? work.ExternalIds.GetValueOrDefault(source.Name)
            : work.ExternalIds.GetValueOrDefault(source.Name);

    private static string EntityKey(IReadOnlyDictionary<string, string> externalIds, params string?[] fallback)
    {
        var external = externalIds.Where(x => !string.IsNullOrWhiteSpace(x.Value)).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        return string.IsNullOrWhiteSpace(external.Key)
            ? string.Join("|", fallback.Select(x => x?.Trim() ?? "").Where(x => x.Length > 0))
            : $"{external.Key}:{external.Value}";
    }

    private async Task<Person> ResolveExistingPersonAsync(Person incoming, CancellationToken ct)
    {
        foreach (var id in incoming.ExternalIds)
        {
            var existing = await _database.FindPersonByExternalIdAsync(id.Key, id.Value, ct);
            if (existing is not null) { incoming.Id = existing.Id; return incoming; }
        }
        return incoming;
    }

    private async Task<MediaWork> ResolveExistingWorkAsync(MediaWork incoming, CancellationToken ct)
    {
        foreach (var id in incoming.ExternalIds)
        {
            var existing = await _database.FindWorkByExternalIdAsync(id.Key, id.Value, ct);
            if (existing is not null)
            {
                incoming.Id = existing.Id;
                incoming.Files = existing.Files;
                incoming.WatchState = existing.WatchState;
                incoming.IsFavorite = existing.IsFavorite;
                incoming.CreatedAt = existing.CreatedAt;
                return incoming;
            }
        }
        return incoming;
    }

    private async Task<int> AddProviderMetricsAsync(MediaWork work, CancellationToken ct)
    {
        var count = 0;
        foreach (var field in work.LocalizedFields.Where(x => x.Source is "TMDb" or "OMDb" or "Bangumi" or "\u8C46\u74E3"))
        {
            if (!double.TryParse(field.ChineseValue, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var value)) continue;
            var kind = field.FieldName switch
            {
                "tmdb_rating" => MetricKind.TmdbRating,
                "tmdb_votes" => MetricKind.TmdbVotes,
                "tmdb_popularity" => MetricKind.TmdbPopularity,
                "imdb_rating" => MetricKind.ImdbRating,
                "imdb_votes" => MetricKind.ImdbVotes,
                "bangumi_rating" => MetricKind.BangumiRating,
                "douban_rating" => MetricKind.DoubanRating,
                "douban_votes" => MetricKind.DoubanVotes,
                _ => (MetricKind?)null
            };
            if (kind is null) continue;
            await _database.AddMetricAsync(new MetricSnapshot { WorkId = work.Id, Kind = kind.Value, Value = value, Unit = DisplayNames.Unit(kind.Value), Source = field.Source, CapturedAt = DateTime.UtcNow }, ct);
            count++;
        }
        return count;
    }

    private async Task<Episode?> ResolveEpisodeAsync(MediaWork work, string fileName, CancellationToken ct)
    {
        var marker = TitleMatcher.ExtractSeasonEpisode(fileName);
        if (marker is null || work.Kind != MediaKind.Series) return null;
        var (seasonNumber, episodeNumber) = marker.Value;
        var season = work.Seasons.FirstOrDefault(x => x.Number == seasonNumber);
        if (season is null)
        {
            season = new Season { WorkId = work.Id, Number = seasonNumber, TitleZh = $"\u7B2C {seasonNumber} \u5B63", OriginalTitle = $"Season {seasonNumber}" };
            await _database.UpsertSeasonAsync(season, ct);
            work.Seasons.Add(season);
        }
        var episode = season.Episodes.FirstOrDefault(x => x.Number == episodeNumber);
        if (episode is null)
        {
            episode = new Episode { SeasonId = season.Id, Number = episodeNumber, TitleZh = $"\u7B2C {episodeNumber} \u96C6", OriginalTitle = $"S{seasonNumber:00}E{episodeNumber:00}" };
            await _database.UpsertEpisodeAsync(episode, ct);
            season.Episodes.Add(episode);
        }
        return episode;
    }

    private async Task EnsureSeriesHierarchyAsync(MediaWork work, IReadOnlyList<int> episodeCounts, CancellationToken ct)
    {
        if (work.Seasons.Count > 0) return;
        for (var s = 0; s < episodeCounts.Count; s++)
        {
            var season = new Season { WorkId = work.Id, Number = s + 1, TitleZh = $"\u7B2C {s + 1} \u5B63", OriginalTitle = $"Season {s + 1}", Year = (work.Year ?? DateTime.UtcNow.Year) + s };
            await _database.UpsertSeasonAsync(season, ct);
            for (var e = 0; e < episodeCounts[s]; e++) await _database.UpsertEpisodeAsync(new Episode { SeasonId = season.Id, Number = e + 1, TitleZh = $"\u7B2C {e + 1} \u96C6", OriginalTitle = $"S{s + 1:00}E{e + 1:00}" }, ct);
        }
    }

    private async Task PersistSeriesHierarchyAsync(MediaWork work, CancellationToken ct)
    {
        foreach (var season in work.Seasons)
        {
            season.WorkId = work.Id;
            await _database.UpsertSeasonAsync(season, ct);
            foreach (var episode in season.Episodes) { episode.SeasonId = season.Id; await _database.UpsertEpisodeAsync(episode, ct); }
        }
    }

    private static bool NamesMatch(Person a, Person b) =>
        new[] { a.NameZh, a.OriginalName }.Where(x => !string.IsNullOrWhiteSpace(x)).Any(x => new[] { b.NameZh, b.OriginalName }.Any(y => string.Equals(x, y, StringComparison.OrdinalIgnoreCase)));

    private static bool HasSameExternalId(Person a, Person b) => a.ExternalIds.Any(x => b.ExternalIds.TryGetValue(x.Key, out var value) && value.Equals(x.Value, StringComparison.OrdinalIgnoreCase));
    private static bool SameCredit(PersonCredit a, PersonCredit b) => a.Credit.Role == b.Credit.Role && HasSameExternalId(a.Work, b.Work) || a.Work.OriginalTitle == b.Work.OriginalTitle && a.Work.Year == b.Work.Year;
    private static bool HasSameExternalId(MediaWork a, MediaWork b) => a.ExternalIds.Any(x => b.ExternalIds.TryGetValue(x.Key, out var value) && value.Equals(x.Value, StringComparison.OrdinalIgnoreCase));
    private static string UiTextUnit(MetricKind metric) => DisplayNames.Unit(metric);
}
