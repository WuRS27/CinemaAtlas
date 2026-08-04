using Microsoft.Data.Sqlite;

namespace CinemaAtlas.Core;

/// <summary>所有业务数据只写入独立 Data 目录；升级时只执行增量建表/迁移。</summary>
public sealed class CinemaDatabase
{
    private readonly string _databasePath;
    private readonly string _connectionString;

    public CinemaDatabase(string dataRoot)
    {
        Directory.CreateDirectory(dataRoot);
        _databasePath = Path.Combine(dataRoot, "cinemaatlas.db");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true,
            Pooling = false
        }.ToString();
    }

    public string DatabasePath => _databasePath;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        var statements = new[]
        {
            "PRAGMA journal_mode=WAL;",
            "CREATE TABLE IF NOT EXISTS MediaWorks (Id TEXT PRIMARY KEY, Kind TEXT NOT NULL, TitleZh TEXT NOT NULL, OriginalTitle TEXT NULL, Aliases TEXT NOT NULL DEFAULT '[]', SynopsisZh TEXT NULL, OriginalSynopsis TEXT NULL, Year INTEGER NULL, Countries TEXT NOT NULL DEFAULT '[]', Genres TEXT NOT NULL DEFAULT '[]', Languages TEXT NOT NULL DEFAULT '[]', PosterUrl TEXT NULL, SourceUrl TEXT NULL, PrimarySource TEXT NOT NULL, WatchState TEXT NOT NULL, IsFavorite INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL, ReleaseDate TEXT NULL, BackdropUrl TEXT NULL, TaglineZh TEXT NULL, OriginalTagline TEXT NULL, RuntimeMinutes INTEGER NULL, StatusZh TEXT NULL, OriginalStatus TEXT NULL);",
            "CREATE TABLE IF NOT EXISTS Persons (Id TEXT PRIMARY KEY, NameZh TEXT NOT NULL, OriginalName TEXT NULL, Aliases TEXT NOT NULL DEFAULT '[]', BiographyZh TEXT NULL, OriginalBiography TEXT NULL, AvatarUrl TEXT NULL, PrimarySource TEXT NOT NULL, UpdatedAt TEXT NOT NULL);",
            "CREATE TABLE IF NOT EXISTS Credits (Id TEXT PRIMARY KEY, PersonId TEXT NOT NULL, WorkId TEXT NOT NULL, Role TEXT NOT NULL, CharacterZh TEXT NULL, CharacterOriginal TEXT NULL, BillingOrder INTEGER NULL, UNIQUE(PersonId, WorkId, Role));",
            "CREATE TABLE IF NOT EXISTS Seasons (Id TEXT PRIMARY KEY, WorkId TEXT NOT NULL, Number INTEGER NOT NULL, TitleZh TEXT NOT NULL, OriginalTitle TEXT NULL, Year INTEGER NULL, UNIQUE(WorkId, Number));",
            "CREATE TABLE IF NOT EXISTS Episodes (Id TEXT PRIMARY KEY, SeasonId TEXT NOT NULL, Number INTEGER NOT NULL, TitleZh TEXT NOT NULL, OriginalTitle TEXT NULL, AirDate TEXT NULL, SynopsisZh TEXT NULL, UNIQUE(SeasonId, Number));",
            "CREATE TABLE IF NOT EXISTS MediaFiles (Id TEXT PRIMARY KEY, WorkId TEXT NOT NULL, EpisodeId TEXT NULL, FilePath TEXT NOT NULL UNIQUE COLLATE NOCASE, OriginalFileName TEXT NOT NULL, FileSize INTEGER NOT NULL, FileModifiedAt TEXT NOT NULL, DurationSeconds INTEGER NULL, Resolution TEXT NULL, Codec TEXT NULL, Audio TEXT NULL, Subtitles TEXT NULL, IsPreferred INTEGER NOT NULL DEFAULT 0, IsAvailable INTEGER NOT NULL DEFAULT 1);",
            "CREATE TABLE IF NOT EXISTS ExternalIds (Id INTEGER PRIMARY KEY AUTOINCREMENT, EntityType TEXT NOT NULL, EntityId TEXT NOT NULL, Source TEXT NOT NULL, Value TEXT NOT NULL, UNIQUE(EntityType, EntityId, Source), UNIQUE(EntityType, Source, Value));",
            "CREATE TABLE IF NOT EXISTS LocalizedFields (Id INTEGER PRIMARY KEY AUTOINCREMENT, EntityType TEXT NOT NULL, EntityId TEXT NOT NULL, FieldName TEXT NOT NULL, ChineseValue TEXT NOT NULL, OriginalValue TEXT NULL, Source TEXT NOT NULL, IsMachineTranslated INTEGER NOT NULL DEFAULT 0, IsUserOverride INTEGER NOT NULL DEFAULT 0, UpdatedAt TEXT NOT NULL, UNIQUE(EntityType, EntityId, FieldName));",
            "CREATE TABLE IF NOT EXISTS MetricSnapshots (Id INTEGER PRIMARY KEY AUTOINCREMENT, WorkId TEXT NOT NULL, Kind TEXT NOT NULL, Value REAL NOT NULL, Unit TEXT NOT NULL, Market TEXT NULL, Source TEXT NOT NULL, CapturedAt TEXT NOT NULL, PeriodStart TEXT NULL, PeriodEnd TEXT NULL);",
            "CREATE INDEX IF NOT EXISTS IX_MetricSnapshots_Work_Kind ON MetricSnapshots(WorkId, Kind, CapturedAt DESC);",
            "CREATE TABLE IF NOT EXISTS PersonalViewingStats (StatKey TEXT PRIMARY KEY, WorkId TEXT NOT NULL, EpisodeId TEXT NULL, PlayCount INTEGER NOT NULL DEFAULT 0, CompletedCount INTEGER NOT NULL DEFAULT 0, TotalWatchSeconds INTEGER NOT NULL DEFAULT 0, LastPlayedAt TEXT NULL, IsFavorite INTEGER NOT NULL DEFAULT 0);",
            "CREATE INDEX IF NOT EXISTS IX_PersonalViewingStats_Work ON PersonalViewingStats(WorkId);",
            "CREATE TABLE IF NOT EXISTS WatchlistItems (WorkId TEXT PRIMARY KEY, State TEXT NOT NULL, Note TEXT NOT NULL DEFAULT '', UpdatedAt TEXT NOT NULL);"
        };
        foreach (var sql in statements)
        {
            await using var command = db.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(ct);
        }

        // Preserve databases made by the first prototype. Existing user rows are copied
        // into the richer episode-aware table and the legacy table is retained as a backup.
        await MigrateLegacyColumnsAsync(db, ct);
    }

    public async Task UpsertWorkAsync(MediaWork work, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO MediaWorks(Id,Kind,TitleZh,OriginalTitle,Aliases,SynopsisZh,OriginalSynopsis,Year,Countries,Genres,Languages,PosterUrl,SourceUrl,PrimarySource,WatchState,IsFavorite,CreatedAt,UpdatedAt,ReleaseDate,BackdropUrl,TaglineZh,OriginalTagline,RuntimeMinutes,StatusZh,OriginalStatus)
            VALUES(@id,@kind,@titleZh,@originalTitle,@aliases,@synopsisZh,@originalSynopsis,@year,@countries,@genres,@languages,@posterUrl,@sourceUrl,@source,@watchState,@favorite,@createdAt,@updatedAt,@releaseDate,@backdropUrl,@taglineZh,@originalTagline,@runtimeMinutes,@statusZh,@originalStatus)
            ON CONFLICT(Id) DO UPDATE SET Kind=@kind,TitleZh=@titleZh,OriginalTitle=@originalTitle,Aliases=@aliases,SynopsisZh=@synopsisZh,OriginalSynopsis=@originalSynopsis,Year=@year,Countries=@countries,Genres=@genres,Languages=@languages,PosterUrl=@posterUrl,SourceUrl=@sourceUrl,PrimarySource=@source,WatchState=@watchState,IsFavorite=@favorite,UpdatedAt=@updatedAt,ReleaseDate=@releaseDate,BackdropUrl=@backdropUrl,TaglineZh=@taglineZh,OriginalTagline=@originalTagline,RuntimeMinutes=@runtimeMinutes,StatusZh=@statusZh,OriginalStatus=@originalStatus;
            """;
        AddWorkParameters(command, work);
        await command.ExecuteNonQueryAsync(ct);
        await ReplaceExternalIdsAsync("work", work.Id, work.ExternalIds, db, ct);
        await ReplaceLocalizedFieldsAsync("work", work.Id, work.LocalizedFields, db, ct);
    }

    public async Task<MediaWork?> FindWorkByExternalIdAsync(string source, string value, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT EntityId FROM ExternalIds WHERE EntityType='work' AND Source=@source COLLATE NOCASE AND Value=@value COLLATE NOCASE LIMIT 1";
        command.Parameters.AddWithValue("@source", source);
        command.Parameters.AddWithValue("@value", value);
        var result = await command.ExecuteScalarAsync(ct);
        return result is null or DBNull ? null : await GetWorkAsync(Guid.Parse((string)result), ct);
    }

    public async Task<MediaWork?> GetWorkAsync(Guid id, CancellationToken ct = default)
    {
        var works = await GetWorksAsync(id, ct);
        return works.FirstOrDefault();
    }

    public async Task<IReadOnlyList<MediaWork>> GetWorksAsync(Guid? onlyId = null, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = onlyId is null
            ? "SELECT Id,Kind,TitleZh,OriginalTitle,Aliases,SynopsisZh,OriginalSynopsis,Year,Countries,Genres,Languages,PosterUrl,SourceUrl,PrimarySource,WatchState,IsFavorite,CreatedAt,UpdatedAt,ReleaseDate,BackdropUrl,TaglineZh,OriginalTagline,RuntimeMinutes,StatusZh,OriginalStatus FROM MediaWorks ORDER BY COALESCE(Year,0) DESC,TitleZh"
            : "SELECT Id,Kind,TitleZh,OriginalTitle,Aliases,SynopsisZh,OriginalSynopsis,Year,Countries,Genres,Languages,PosterUrl,SourceUrl,PrimarySource,WatchState,IsFavorite,CreatedAt,UpdatedAt,ReleaseDate,BackdropUrl,TaglineZh,OriginalTagline,RuntimeMinutes,StatusZh,OriginalStatus FROM MediaWorks WHERE Id=@id";
        if (onlyId is not null) command.Parameters.AddWithValue("@id", onlyId.Value.ToString());
        var works = new List<MediaWork>();
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct)) works.Add(ReadWork(reader));
        }
        foreach (var work in works)
        {
            await LoadExternalIdsAsync(work, db, ct);
            await LoadLocalizedFieldsAsync(work, db, ct);
            await LoadSeasonsAsync(work, db, ct);
            await LoadFilesAsync(work, db, ct);
        }
        return works;
    }

    public async Task UpsertPersonAsync(Person person, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO Persons(Id,NameZh,OriginalName,Aliases,BiographyZh,OriginalBiography,AvatarUrl,PrimarySource,UpdatedAt)
            VALUES(@id,@nameZh,@originalName,@aliases,@bioZh,@originalBio,@avatar,@source,@updatedAt)
            ON CONFLICT(Id) DO UPDATE SET NameZh=@nameZh,OriginalName=@originalName,Aliases=@aliases,BiographyZh=@bioZh,OriginalBiography=@originalBio,AvatarUrl=@avatar,PrimarySource=@source,UpdatedAt=@updatedAt;
            """;
        command.Parameters.AddWithValue("@id", person.Id.ToString());
        command.Parameters.AddWithValue("@nameZh", person.NameZh);
        command.Parameters.AddWithValue("@originalName", (object?)person.OriginalName ?? DBNull.Value);
        command.Parameters.AddWithValue("@aliases", JsonValue.Serialize(person.Aliases));
        command.Parameters.AddWithValue("@bioZh", (object?)person.BiographyZh ?? DBNull.Value);
        command.Parameters.AddWithValue("@originalBio", (object?)person.OriginalBiography ?? DBNull.Value);
        command.Parameters.AddWithValue("@avatar", (object?)person.AvatarUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("@source", person.PrimarySource);
        command.Parameters.AddWithValue("@updatedAt", person.UpdatedAt.ToString("O"));
        await command.ExecuteNonQueryAsync(ct);
        await ReplaceExternalIdsAsync("person", person.Id, person.ExternalIds, db, ct);
    }

    public async Task<IReadOnlyList<PersonSearchResult>> SearchPeopleAsync(string query, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT p.Id,p.NameZh,p.OriginalName,p.Aliases,p.BiographyZh,p.OriginalBiography,p.AvatarUrl,p.PrimarySource,p.UpdatedAt,COUNT(c.Id)
            FROM Persons p LEFT JOIN Credits c ON c.PersonId=p.Id
            WHERE @query='' OR p.NameZh LIKE @like OR p.OriginalName LIKE @like OR p.Aliases LIKE @like
            GROUP BY p.Id ORDER BY COUNT(c.Id) DESC,p.NameZh;
            """;
        query = query.Trim();
        command.Parameters.AddWithValue("@query", query);
        command.Parameters.AddWithValue("@like", $"%{query}%");
        var result = new List<PersonSearchResult>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var person = new Person
            {
                Id = Guid.Parse(reader.GetString(0)),
                NameZh = reader.GetString(1),
                OriginalName = GetString(reader, 2),
                Aliases = JsonValue.Strings(GetString(reader, 3)),
                BiographyZh = GetString(reader, 4),
                OriginalBiography = GetString(reader, 5),
                AvatarUrl = GetString(reader, 6),
                PrimarySource = reader.GetString(7),
                UpdatedAt = ParseDateTime(reader.GetString(8))
            };
            result.Add(new(person, reader.GetInt32(9), person.BiographyZh?.Split('。', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "", person.PrimarySource));
        }
        foreach (var item in result) await LoadPersonExternalIdsAsync(item.Person, db, ct);
        return result;
    }

    public async Task<Person?> FindPersonByExternalIdAsync(string source, string value, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT EntityId FROM ExternalIds WHERE EntityType='person' AND Source=@source COLLATE NOCASE AND Value=@value COLLATE NOCASE LIMIT 1";
        command.Parameters.AddWithValue("@source", source); command.Parameters.AddWithValue("@value", value);
        var result = await command.ExecuteScalarAsync(ct);
        if (result is null or DBNull) return null;
        return (await SearchPeopleAsync("", ct)).Select(x => x.Person).FirstOrDefault(x => x.Id == Guid.Parse((string)result));
    }

    public async Task AddCreditAsync(Credit credit, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO Credits(Id,PersonId,WorkId,Role,CharacterZh,CharacterOriginal,BillingOrder)
            VALUES(@id,@person,@work,@role,@characterZh,@characterOriginal,@order)
            ON CONFLICT(PersonId,WorkId,Role) DO UPDATE SET CharacterZh=@characterZh,CharacterOriginal=@characterOriginal,BillingOrder=@order;
            """;
        command.Parameters.AddWithValue("@id", credit.Id.ToString());
        command.Parameters.AddWithValue("@person", credit.PersonId.ToString());
        command.Parameters.AddWithValue("@work", credit.WorkId.ToString());
        command.Parameters.AddWithValue("@role", credit.Role.ToString());
        command.Parameters.AddWithValue("@characterZh", (object?)credit.CharacterZh ?? DBNull.Value);
        command.Parameters.AddWithValue("@characterOriginal", (object?)credit.CharacterOriginal ?? DBNull.Value);
        command.Parameters.AddWithValue("@order", (object?)credit.BillingOrder ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<PersonCredit>> GetPersonCreditsAsync(Guid personId, CreditRole? role = null, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT c.Role,c.CharacterZh,c.CharacterOriginal,c.BillingOrder,
                   p.Id,p.NameZh,p.OriginalName,p.Aliases,p.BiographyZh,p.OriginalBiography,p.AvatarUrl,p.PrimarySource,p.UpdatedAt,
                   w.Id,w.Kind,w.TitleZh,w.OriginalTitle,w.Aliases,w.SynopsisZh,w.OriginalSynopsis,w.Year,w.Countries,w.Genres,w.Languages,w.PosterUrl,w.SourceUrl,w.PrimarySource,w.WatchState,w.IsFavorite,w.CreatedAt,w.UpdatedAt,w.ReleaseDate,w.BackdropUrl,w.TaglineZh,w.OriginalTagline,w.RuntimeMinutes,w.StatusZh,w.OriginalStatus
            FROM Credits c JOIN Persons p ON p.Id=c.PersonId JOIN MediaWorks w ON w.Id=c.WorkId
            WHERE c.PersonId=@person AND (@role IS NULL OR c.Role=@role)
            ORDER BY COALESCE(w.Year,0) DESC,w.TitleZh;
            """;
        command.Parameters.AddWithValue("@person", personId.ToString());
        command.Parameters.AddWithValue("@role", role is null ? DBNull.Value : role.Value.ToString());
        var result = new List<PersonCredit>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var person = new Person
            {
                Id = Guid.Parse(reader.GetString(4)), NameZh = reader.GetString(5), OriginalName = GetString(reader, 6),
                Aliases = JsonValue.Strings(GetString(reader, 7)), BiographyZh = GetString(reader, 8), OriginalBiography = GetString(reader, 9),
                AvatarUrl = GetString(reader, 10), PrimarySource = reader.GetString(11), UpdatedAt = ParseDateTime(reader.GetString(12))
            };
            var work = ReadWork(reader, 13);
            result.Add(new(person, work, new Credit
            {
                PersonId = person.Id, WorkId = work.Id, Role = Enum.Parse<CreditRole>(reader.GetString(0)), CharacterZh = GetString(reader, 1),
                CharacterOriginal = GetString(reader, 2), BillingOrder = GetNullableInt(reader, 3)
            }));
        }
        return result;
    }

    public async Task UpsertSeasonAsync(Season season, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO Seasons(Id,WorkId,Number,TitleZh,OriginalTitle,Year) VALUES(@id,@work,@number,@title,@original,@year) ON CONFLICT(WorkId,Number) DO UPDATE SET TitleZh=@title,OriginalTitle=@original,Year=@year";
        command.Parameters.AddWithValue("@id", season.Id.ToString()); command.Parameters.AddWithValue("@work", season.WorkId.ToString()); command.Parameters.AddWithValue("@number", season.Number); command.Parameters.AddWithValue("@title", season.TitleZh); command.Parameters.AddWithValue("@original", (object?)season.OriginalTitle ?? DBNull.Value); command.Parameters.AddWithValue("@year", (object?)season.Year ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(ct);
        await using var idCommand = db.CreateCommand();
        idCommand.CommandText = "SELECT Id FROM Seasons WHERE WorkId=@work AND Number=@number";
        idCommand.Parameters.AddWithValue("@work", season.WorkId.ToString()); idCommand.Parameters.AddWithValue("@number", season.Number);
        season.Id = Guid.Parse((string)(await idCommand.ExecuteScalarAsync(ct))!);
    }

    public async Task UpsertEpisodeAsync(Episode episode, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO Episodes(Id,SeasonId,Number,TitleZh,OriginalTitle,AirDate,SynopsisZh) VALUES(@id,@season,@number,@title,@original,@air,@synopsis) ON CONFLICT(SeasonId,Number) DO UPDATE SET TitleZh=@title,OriginalTitle=@original,AirDate=@air,SynopsisZh=@synopsis";
        command.Parameters.AddWithValue("@id", episode.Id.ToString()); command.Parameters.AddWithValue("@season", episode.SeasonId.ToString()); command.Parameters.AddWithValue("@number", episode.Number); command.Parameters.AddWithValue("@title", episode.TitleZh); command.Parameters.AddWithValue("@original", (object?)episode.OriginalTitle ?? DBNull.Value); command.Parameters.AddWithValue("@air", (object?)episode.AirDate?.ToString("yyyy-MM-dd") ?? DBNull.Value); command.Parameters.AddWithValue("@synopsis", (object?)episode.SynopsisZh ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(ct);
        await using var idCommand = db.CreateCommand();
        idCommand.CommandText = "SELECT Id FROM Episodes WHERE SeasonId=@season AND Number=@number";
        idCommand.Parameters.AddWithValue("@season", episode.SeasonId.ToString()); idCommand.Parameters.AddWithValue("@number", episode.Number);
        episode.Id = Guid.Parse((string)(await idCommand.ExecuteScalarAsync(ct))!);
    }

    public async Task UpsertFileAsync(MediaFile file, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO MediaFiles(Id,WorkId,EpisodeId,FilePath,OriginalFileName,FileSize,FileModifiedAt,DurationSeconds,Resolution,Codec,Audio,Subtitles,IsPreferred,IsAvailable)
            VALUES(@id,@work,@episode,@path,@name,@size,@modified,@duration,@resolution,@codec,@audio,@subtitles,@preferred,@available)
            ON CONFLICT(FilePath) DO UPDATE SET WorkId=@work,EpisodeId=@episode,OriginalFileName=@name,FileSize=@size,FileModifiedAt=@modified,DurationSeconds=@duration,Resolution=@resolution,Codec=@codec,Audio=@audio,Subtitles=@subtitles,IsPreferred=@preferred,IsAvailable=@available;
            """;
        command.Parameters.AddWithValue("@id", file.Id.ToString()); command.Parameters.AddWithValue("@work", file.WorkId.ToString()); command.Parameters.AddWithValue("@episode", (object?)file.EpisodeId?.ToString() ?? DBNull.Value); command.Parameters.AddWithValue("@path", file.FilePath); command.Parameters.AddWithValue("@name", file.OriginalFileName); command.Parameters.AddWithValue("@size", file.FileSize); command.Parameters.AddWithValue("@modified", file.FileModifiedAt.ToString("O")); command.Parameters.AddWithValue("@duration", (object?)file.DurationSeconds ?? DBNull.Value); command.Parameters.AddWithValue("@resolution", (object?)file.Resolution ?? DBNull.Value); command.Parameters.AddWithValue("@codec", (object?)file.Codec ?? DBNull.Value); command.Parameters.AddWithValue("@audio", (object?)file.Audio ?? DBNull.Value); command.Parameters.AddWithValue("@subtitles", (object?)file.Subtitles ?? DBNull.Value); command.Parameters.AddWithValue("@preferred", file.IsPreferred ? 1 : 0); command.Parameters.AddWithValue("@available", file.IsAvailable ? 1 : 0);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteFileAsync(Guid fileId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand(); command.CommandText = "DELETE FROM MediaFiles WHERE Id=@id"; command.Parameters.AddWithValue("@id", fileId.ToString()); await command.ExecuteNonQueryAsync(ct);
    }

    public async Task AddMetricAsync(MetricSnapshot metric, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand(); command.CommandText = "INSERT INTO MetricSnapshots(WorkId,Kind,Value,Unit,Market,Source,CapturedAt,PeriodStart,PeriodEnd) VALUES(@work,@kind,@value,@unit,@market,@source,@captured,@start,@end)";
        command.Parameters.AddWithValue("@work", metric.WorkId.ToString()); command.Parameters.AddWithValue("@kind", metric.Kind.ToString()); command.Parameters.AddWithValue("@value", metric.Value); command.Parameters.AddWithValue("@unit", metric.Unit); command.Parameters.AddWithValue("@market", (object?)metric.Market ?? DBNull.Value); command.Parameters.AddWithValue("@source", metric.Source); command.Parameters.AddWithValue("@captured", metric.CapturedAt.ToString("O")); command.Parameters.AddWithValue("@start", (object?)metric.PeriodStart?.ToString("yyyy-MM-dd") ?? DBNull.Value); command.Parameters.AddWithValue("@end", (object?)metric.PeriodEnd?.ToString("yyyy-MM-dd") ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<MetricSnapshot>> GetMetricsAsync(CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand(); command.CommandText = "SELECT Id,WorkId,Kind,Value,Unit,Market,Source,CapturedAt,PeriodStart,PeriodEnd FROM MetricSnapshots";
        var result = new List<MetricSnapshot>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) result.Add(new() { Id = reader.GetInt64(0), WorkId = Guid.Parse(reader.GetString(1)), Kind = Enum.Parse<MetricKind>(reader.GetString(2)), Value = reader.GetDouble(3), Unit = reader.GetString(4), Market = GetString(reader, 5), Source = reader.GetString(6), CapturedAt = ParseDateTime(reader.GetString(7)), PeriodStart = ParseDate(reader, 8), PeriodEnd = ParseDate(reader, 9) });
        return result;
    }

    public async Task<IReadOnlyList<PersonalViewingStat>> GetPersonalStatsAsync(CancellationToken ct = default)
    {
        var raw = await GetPersonalStatsByEpisodeAsync(ct);
        return raw.GroupBy(x => x.WorkId).Select(group => new PersonalViewingStat
        {
            WorkId = group.Key,
            PlayCount = group.Sum(x => x.PlayCount),
            CompletedCount = group.Sum(x => x.CompletedCount),
            TotalWatchSeconds = group.Sum(x => x.TotalWatchSeconds),
            LastPlayedAt = group.Max(x => x.LastPlayedAt),
            IsFavorite = group.Any(x => x.IsFavorite)
        }).ToList();
    }

    public async Task<IReadOnlyList<PersonalViewingStat>> GetPersonalStatsByEpisodeAsync(CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand(); command.CommandText = "SELECT WorkId,EpisodeId,PlayCount,CompletedCount,TotalWatchSeconds,LastPlayedAt,IsFavorite FROM PersonalViewingStats";
        var result = new List<PersonalViewingStat>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) result.Add(new() { WorkId = Guid.Parse(reader.GetString(0)), EpisodeId = reader.IsDBNull(1) ? null : Guid.Parse(reader.GetString(1)), PlayCount = reader.GetInt32(2), CompletedCount = reader.GetInt32(3), TotalWatchSeconds = reader.GetInt64(4), LastPlayedAt = reader.IsDBNull(5) ? null : ParseDateTime(reader.GetString(5)), IsFavorite = reader.GetInt32(6) != 0 });
        return result;
    }

    public Task RecordPlayAsync(Guid workId, bool completed, long watchSeconds, CancellationToken ct = default) => RecordPlayAsync(workId, null, completed, watchSeconds, ct);

    public async Task RecordPlayAsync(Guid workId, Guid? episodeId, bool completed, long watchSeconds, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO PersonalViewingStats(StatKey,WorkId,EpisodeId,PlayCount,CompletedCount,TotalWatchSeconds,LastPlayedAt,IsFavorite)
            VALUES(@key,@work,@episode,1,@completed,@seconds,@now,0)
            ON CONFLICT(StatKey) DO UPDATE SET PlayCount=PlayCount+1,CompletedCount=CompletedCount+@completed,TotalWatchSeconds=TotalWatchSeconds+@seconds,LastPlayedAt=@now;
            UPDATE MediaWorks SET WatchState=CASE WHEN @completed=1 THEN 'Watched' ELSE 'Watching' END,UpdatedAt=@now WHERE Id=@work;
            """;
        var now = DateTime.UtcNow.ToString("O");
        command.Parameters.AddWithValue("@key", episodeId?.ToString() ?? workId.ToString()); command.Parameters.AddWithValue("@work", workId.ToString()); command.Parameters.AddWithValue("@episode", (object?)episodeId?.ToString() ?? DBNull.Value); command.Parameters.AddWithValue("@completed", completed ? 1 : 0); command.Parameters.AddWithValue("@seconds", Math.Max(0, watchSeconds)); command.Parameters.AddWithValue("@now", now);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task SetFavoriteAsync(Guid workId, bool favorite, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand(); command.CommandText = "UPDATE MediaWorks SET IsFavorite=@favorite,UpdatedAt=@now WHERE Id=@work; INSERT INTO PersonalViewingStats(StatKey,WorkId,EpisodeId,IsFavorite) VALUES(@key,@work,NULL,@favorite) ON CONFLICT(StatKey) DO UPDATE SET IsFavorite=@favorite"; command.Parameters.AddWithValue("@favorite", favorite ? 1 : 0); command.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O")); command.Parameters.AddWithValue("@work", workId.ToString()); command.Parameters.AddWithValue("@key", workId.ToString()); await command.ExecuteNonQueryAsync(ct);
    }

    public async Task SetWatchlistAsync(Guid workId, WatchState state, string note = "", CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct);
        await using var command = db.CreateCommand(); command.CommandText = "INSERT INTO WatchlistItems(WorkId,State,Note,UpdatedAt) VALUES(@work,@state,@note,@now) ON CONFLICT(WorkId) DO UPDATE SET State=@state,Note=@note,UpdatedAt=@now; UPDATE MediaWorks SET WatchState=@state,UpdatedAt=@now WHERE Id=@work"; command.Parameters.AddWithValue("@work", workId.ToString()); command.Parameters.AddWithValue("@state", state.ToString()); command.Parameters.AddWithValue("@note", note); command.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O")); await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var db = new SqliteConnection(_connectionString);
        await db.OpenAsync(ct);
        return db;
    }

    private static void AddWorkParameters(SqliteCommand command, MediaWork work)
    {
        command.Parameters.AddWithValue("@id", work.Id.ToString()); command.Parameters.AddWithValue("@kind", work.Kind.ToString()); command.Parameters.AddWithValue("@titleZh", work.TitleZh); command.Parameters.AddWithValue("@originalTitle", (object?)work.OriginalTitle ?? DBNull.Value); command.Parameters.AddWithValue("@aliases", JsonValue.Serialize(work.Aliases)); command.Parameters.AddWithValue("@synopsisZh", (object?)work.SynopsisZh ?? DBNull.Value); command.Parameters.AddWithValue("@originalSynopsis", (object?)work.OriginalSynopsis ?? DBNull.Value); command.Parameters.AddWithValue("@year", (object?)work.Year ?? DBNull.Value); command.Parameters.AddWithValue("@countries", JsonValue.Serialize(work.Countries)); command.Parameters.AddWithValue("@genres", JsonValue.Serialize(work.Genres)); command.Parameters.AddWithValue("@languages", JsonValue.Serialize(work.Languages)); command.Parameters.AddWithValue("@posterUrl", (object?)work.PosterUrl ?? DBNull.Value); command.Parameters.AddWithValue("@sourceUrl", (object?)work.SourceUrl ?? DBNull.Value); command.Parameters.AddWithValue("@source", work.PrimarySource); command.Parameters.AddWithValue("@watchState", work.WatchState.ToString()); command.Parameters.AddWithValue("@favorite", work.IsFavorite ? 1 : 0); command.Parameters.AddWithValue("@createdAt", work.CreatedAt.ToString("O")); command.Parameters.AddWithValue("@updatedAt", work.UpdatedAt.ToString("O")); command.Parameters.AddWithValue("@releaseDate", (object?)work.ReleaseDate?.ToString("yyyy-MM-dd") ?? DBNull.Value); command.Parameters.AddWithValue("@backdropUrl", (object?)work.BackdropUrl ?? DBNull.Value); command.Parameters.AddWithValue("@taglineZh", (object?)work.TaglineZh ?? DBNull.Value); command.Parameters.AddWithValue("@originalTagline", (object?)work.OriginalTagline ?? DBNull.Value); command.Parameters.AddWithValue("@runtimeMinutes", (object?)work.RuntimeMinutes ?? DBNull.Value); command.Parameters.AddWithValue("@statusZh", (object?)work.StatusZh ?? DBNull.Value); command.Parameters.AddWithValue("@originalStatus", (object?)work.OriginalStatus ?? DBNull.Value);
    }

    private static MediaWork ReadWork(SqliteDataReader reader, int offset = 0) => new()
    {
        Id = Guid.Parse(reader.GetString(offset)), Kind = Enum.Parse<MediaKind>(reader.GetString(offset + 1)), TitleZh = reader.GetString(offset + 2), OriginalTitle = GetString(reader, offset + 3), Aliases = JsonValue.Strings(GetString(reader, offset + 4)), SynopsisZh = GetString(reader, offset + 5), OriginalSynopsis = GetString(reader, offset + 6), Year = GetNullableInt(reader, offset + 7), Countries = JsonValue.Strings(reader.GetString(offset + 8)), Genres = JsonValue.Strings(reader.GetString(offset + 9)), Languages = JsonValue.Strings(reader.GetString(offset + 10)), PosterUrl = GetString(reader, offset + 11), SourceUrl = GetString(reader, offset + 12), PrimarySource = reader.GetString(offset + 13), WatchState = Enum.Parse<WatchState>(reader.GetString(offset + 14)), IsFavorite = reader.GetInt32(offset + 15) != 0, CreatedAt = ParseDateTime(reader.GetString(offset + 16)), UpdatedAt = ParseDateTime(reader.GetString(offset + 17)), ReleaseDate = ParseDate(reader, offset + 18), BackdropUrl = GetString(reader, offset + 19), TaglineZh = GetString(reader, offset + 20), OriginalTagline = GetString(reader, offset + 21), RuntimeMinutes = GetNullableInt(reader, offset + 22), StatusZh = GetString(reader, offset + 23), OriginalStatus = GetString(reader, offset + 24)
    };

    private static async Task LoadExternalIdsAsync(MediaWork work, SqliteConnection db, CancellationToken ct)
    {
        await using var command = db.CreateCommand(); command.CommandText = "SELECT Source,Value FROM ExternalIds WHERE EntityType='work' AND EntityId=@id"; command.Parameters.AddWithValue("@id", work.Id.ToString()); await using var reader = await command.ExecuteReaderAsync(ct); while (await reader.ReadAsync(ct)) work.ExternalIds[reader.GetString(0)] = reader.GetString(1);
    }

    private static async Task LoadPersonExternalIdsAsync(Person person, SqliteConnection db, CancellationToken ct)
    {
        await using var command = db.CreateCommand(); command.CommandText = "SELECT Source,Value FROM ExternalIds WHERE EntityType='person' AND EntityId=@id"; command.Parameters.AddWithValue("@id", person.Id.ToString()); await using var reader = await command.ExecuteReaderAsync(ct); while (await reader.ReadAsync(ct)) person.ExternalIds[reader.GetString(0)] = reader.GetString(1);
    }

    private static async Task LoadLocalizedFieldsAsync(MediaWork work, SqliteConnection db, CancellationToken ct)
    {
        await using var command = db.CreateCommand(); command.CommandText = "SELECT FieldName,ChineseValue,OriginalValue,Source,IsMachineTranslated,IsUserOverride,UpdatedAt FROM LocalizedFields WHERE EntityType='work' AND EntityId=@id"; command.Parameters.AddWithValue("@id", work.Id.ToString()); await using var reader = await command.ExecuteReaderAsync(ct); while (await reader.ReadAsync(ct)) work.LocalizedFields.Add(new() { FieldName = reader.GetString(0), ChineseValue = reader.GetString(1), OriginalValue = GetString(reader, 2), Source = reader.GetString(3), IsMachineTranslated = reader.GetInt32(4) != 0, IsUserOverride = reader.GetInt32(5) != 0, UpdatedAt = ParseDateTime(reader.GetString(6)) });
    }

    private static async Task LoadSeasonsAsync(MediaWork work, SqliteConnection db, CancellationToken ct)
    {
        await using var command = db.CreateCommand(); command.CommandText = "SELECT Id,Number,TitleZh,OriginalTitle,Year FROM Seasons WHERE WorkId=@work ORDER BY Number"; command.Parameters.AddWithValue("@work", work.Id.ToString()); var seasons = new List<Season>(); await using (var reader = await command.ExecuteReaderAsync(ct)) { while (await reader.ReadAsync(ct)) seasons.Add(new() { Id = Guid.Parse(reader.GetString(0)), WorkId = work.Id, Number = reader.GetInt32(1), TitleZh = reader.GetString(2), OriginalTitle = GetString(reader, 3), Year = GetNullableInt(reader, 4) }); }
        foreach (var season in seasons)
        {
            await using var episodeCommand = db.CreateCommand(); episodeCommand.CommandText = "SELECT e.Id,e.Number,e.TitleZh,e.OriginalTitle,e.AirDate,e.SynopsisZh,(SELECT COUNT(*) FROM MediaFiles f WHERE f.EpisodeId=e.Id) FROM Episodes e WHERE e.SeasonId=@season ORDER BY e.Number"; episodeCommand.Parameters.AddWithValue("@season", season.Id.ToString()); await using var reader = await episodeCommand.ExecuteReaderAsync(ct); while (await reader.ReadAsync(ct)) season.Episodes.Add(new() { Id = Guid.Parse(reader.GetString(0)), SeasonId = season.Id, Number = reader.GetInt32(1), TitleZh = reader.GetString(2), OriginalTitle = GetString(reader, 3), AirDate = ParseDate(reader, 4), SynopsisZh = GetString(reader, 5), FileCount = reader.GetInt32(6) });
            work.Seasons.Add(season);
        }
    }

    private static async Task LoadFilesAsync(MediaWork work, SqliteConnection db, CancellationToken ct)
    {
        await using var command = db.CreateCommand(); command.CommandText = "SELECT Id,WorkId,EpisodeId,FilePath,OriginalFileName,FileSize,FileModifiedAt,DurationSeconds,Resolution,Codec,Audio,Subtitles,IsPreferred,IsAvailable FROM MediaFiles WHERE WorkId=@id ORDER BY IsPreferred DESC,OriginalFileName"; command.Parameters.AddWithValue("@id", work.Id.ToString()); await using var reader = await command.ExecuteReaderAsync(ct); while (await reader.ReadAsync(ct)) work.Files.Add(new() { Id = Guid.Parse(reader.GetString(0)), WorkId = Guid.Parse(reader.GetString(1)), EpisodeId = reader.IsDBNull(2) ? null : Guid.Parse(reader.GetString(2)), FilePath = reader.GetString(3), OriginalFileName = reader.GetString(4), FileSize = reader.GetInt64(5), FileModifiedAt = ParseDateTime(reader.GetString(6)), DurationSeconds = GetNullableLong(reader, 7), Resolution = GetString(reader, 8), Codec = GetString(reader, 9), Audio = GetString(reader, 10), Subtitles = GetString(reader, 11), IsPreferred = reader.GetInt32(12) != 0, IsAvailable = reader.GetInt32(13) != 0 });
    }

    private static async Task ReplaceExternalIdsAsync(string entityType, Guid entityId, IReadOnlyDictionary<string, string> ids, SqliteConnection db, CancellationToken ct)
    {
        await using (var delete = db.CreateCommand()) { delete.CommandText = "DELETE FROM ExternalIds WHERE EntityType=@type AND EntityId=@id"; delete.Parameters.AddWithValue("@type", entityType); delete.Parameters.AddWithValue("@id", entityId.ToString()); await delete.ExecuteNonQueryAsync(ct); }
        foreach (var item in ids.Where(x => !string.IsNullOrWhiteSpace(x.Value))) { await using var insert = db.CreateCommand(); insert.CommandText = "INSERT OR IGNORE INTO ExternalIds(EntityType,EntityId,Source,Value) VALUES(@type,@id,@source,@value)"; insert.Parameters.AddWithValue("@type", entityType); insert.Parameters.AddWithValue("@id", entityId.ToString()); insert.Parameters.AddWithValue("@source", item.Key); insert.Parameters.AddWithValue("@value", item.Value); await insert.ExecuteNonQueryAsync(ct); }
    }

    private static async Task ReplaceLocalizedFieldsAsync(string entityType, Guid entityId, IReadOnlyCollection<LocalizedFieldValue> fields, SqliteConnection db, CancellationToken ct)
    {
        await using (var delete = db.CreateCommand()) { delete.CommandText = "DELETE FROM LocalizedFields WHERE EntityType=@type AND EntityId=@id"; delete.Parameters.AddWithValue("@type", entityType); delete.Parameters.AddWithValue("@id", entityId.ToString()); await delete.ExecuteNonQueryAsync(ct); }
        foreach (var field in fields) { await using var insert = db.CreateCommand(); insert.CommandText = "INSERT INTO LocalizedFields(EntityType,EntityId,FieldName,ChineseValue,OriginalValue,Source,IsMachineTranslated,IsUserOverride,UpdatedAt) VALUES(@type,@id,@field,@zh,@original,@source,@machine,@user,@updated)"; insert.Parameters.AddWithValue("@type", entityType); insert.Parameters.AddWithValue("@id", entityId.ToString()); insert.Parameters.AddWithValue("@field", field.FieldName); insert.Parameters.AddWithValue("@zh", field.ChineseValue); insert.Parameters.AddWithValue("@original", (object?)field.OriginalValue ?? DBNull.Value); insert.Parameters.AddWithValue("@source", field.Source); insert.Parameters.AddWithValue("@machine", field.IsMachineTranslated ? 1 : 0); insert.Parameters.AddWithValue("@user", field.IsUserOverride ? 1 : 0); insert.Parameters.AddWithValue("@updated", field.UpdatedAt.ToString("O")); await insert.ExecuteNonQueryAsync(ct); }
    }

    private static async Task MigrateLegacyColumnsAsync(SqliteConnection db, CancellationToken ct)
    {
        await EnsureColumnAsync(db, "MediaWorks", "Aliases", "TEXT NOT NULL DEFAULT '[]'", ct);
        await EnsureColumnAsync(db, "MediaWorks", "ReleaseDate", "TEXT NULL", ct);
        await EnsureColumnAsync(db, "MediaWorks", "BackdropUrl", "TEXT NULL", ct);
        await EnsureColumnAsync(db, "MediaWorks", "TaglineZh", "TEXT NULL", ct);
        await EnsureColumnAsync(db, "MediaWorks", "OriginalTagline", "TEXT NULL", ct);
        await EnsureColumnAsync(db, "MediaWorks", "RuntimeMinutes", "INTEGER NULL", ct);
        await EnsureColumnAsync(db, "MediaWorks", "StatusZh", "TEXT NULL", ct);
        await EnsureColumnAsync(db, "MediaWorks", "OriginalStatus", "TEXT NULL", ct);
        await EnsureColumnAsync(db, "Persons", "Aliases", "TEXT NOT NULL DEFAULT '[]'", ct);
        var columns = await GetColumnsAsync(db, "PersonalViewingStats", ct);
        if (columns.Contains("StatKey", StringComparer.OrdinalIgnoreCase)) return;
        if (!columns.Contains("WorkId", StringComparer.OrdinalIgnoreCase)) return;
        var hasEpisode = columns.Contains("EpisodeId", StringComparer.OrdinalIgnoreCase);
        await ExecuteAsync(db, "CREATE TABLE IF NOT EXISTS PersonalViewingStats_v2 (StatKey TEXT PRIMARY KEY, WorkId TEXT NOT NULL, EpisodeId TEXT NULL, PlayCount INTEGER NOT NULL DEFAULT 0, CompletedCount INTEGER NOT NULL DEFAULT 0, TotalWatchSeconds INTEGER NOT NULL DEFAULT 0, LastPlayedAt TEXT NULL, IsFavorite INTEGER NOT NULL DEFAULT 0);", ct);
        var episodeExpression = hasEpisode ? "EpisodeId" : "NULL";
        await ExecuteAsync(db, $"INSERT OR IGNORE INTO PersonalViewingStats_v2(StatKey,WorkId,EpisodeId,PlayCount,CompletedCount,TotalWatchSeconds,LastPlayedAt,IsFavorite) SELECT WorkId,WorkId,{episodeExpression},PlayCount,CompletedCount,TotalWatchSeconds,LastPlayedAt,IsFavorite FROM PersonalViewingStats;", ct);
        await ExecuteAsync(db, "ALTER TABLE PersonalViewingStats RENAME TO PersonalViewingStats_v1_backup; ALTER TABLE PersonalViewingStats_v2 RENAME TO PersonalViewingStats; CREATE INDEX IF NOT EXISTS IX_PersonalViewingStats_Work ON PersonalViewingStats(WorkId);", ct);
    }

    private static async Task EnsureColumnAsync(SqliteConnection db, string table, string column, string definition, CancellationToken ct)
    {
        var columns = await GetColumnsAsync(db, table, ct);
        if (columns.Contains(column, StringComparer.OrdinalIgnoreCase)) return;
        await ExecuteAsync(db, $"ALTER TABLE {table} ADD COLUMN {column} {definition};", ct);
    }

    private static async Task<HashSet<string>> GetColumnsAsync(SqliteConnection db, string table, CancellationToken ct)
    {
        await using var command = db.CreateCommand(); command.CommandText = $"PRAGMA table_info({table})"; var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase); await using var reader = await command.ExecuteReaderAsync(ct); while (await reader.ReadAsync(ct)) result.Add(reader.GetString(1)); return result;
    }

    private static async Task ExecuteAsync(SqliteConnection db, string sql, CancellationToken ct)
    {
        await using var command = db.CreateCommand(); command.CommandText = sql; await command.ExecuteNonQueryAsync(ct);
    }

    private static string? GetString(SqliteDataReader reader, int index) => reader.IsDBNull(index) ? null : reader.GetString(index);
    private static int? GetNullableInt(SqliteDataReader reader, int index) => reader.IsDBNull(index) ? null : reader.GetInt32(index);
    private static long? GetNullableLong(SqliteDataReader reader, int index) => reader.IsDBNull(index) ? null : reader.GetInt64(index);
    private static DateTime ParseDateTime(string value) => DateTime.TryParse(value, null, System.Globalization.DateTimeStyles.RoundtripKind, out var result) ? result : DateTime.UtcNow;
    private static DateOnly? ParseDate(SqliteDataReader reader, int index) => reader.IsDBNull(index) || !DateOnly.TryParse(reader.GetString(index), out var result) ? null : result;
}
