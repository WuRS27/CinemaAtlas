namespace CinemaAtlas.Core;

/// <summary>\u5728\u7EBF\u8D44\u6599\u6E90\u7684\u7EDF\u4E00\u534F\u8BAE\u3002\u5B9E\u73B0\u53EF\u4EE5\u53EA\u8986\u76D6\u81EA\u5DF1\u62E5\u6709\u7684\u5B57\u6BB5\u3002</summary>
public interface IMetadataSource
{
    string Name { get; }
    bool IsConfigured { get; }
    Task<IReadOnlyList<PersonSearchResult>> SearchPeopleAsync(string query, CancellationToken ct = default);
    Task<IReadOnlyList<PersonCredit>> GetFilmographyAsync(Person person, CreditRole role, CancellationToken ct = default);
    Task<MediaWork?> GetWorkAsync(string sourceId, MediaKind kind, CancellationToken ct = default);
}

/// <summary>Optional person-detail capability for sources that can provide biographies and stable IDs.</summary>
public interface IPersonMetadataSource
{
    Task<Person?> GetPersonAsync(Person person, CancellationToken ct = default);
}

public interface ITranslationProvider
{
    string Name { get; }
    bool IsConfigured { get; }
    Task<string?> TranslateToChineseAsync(string sourceText, string sourceLanguage, CancellationToken ct = default);
}

public static class SourceCatalog
{
    public static IReadOnlyList<SourceDescriptor> Describe(string? tmdbKey = null, string? omdbKey = null, string? kobisKey = null, bool tvmazeConfigured = true) =>
    [
        new("\u8C46\u74E3", "\u4E2D\u65E5\u97E9\u4E2D\u6587\u6807\u9898\u3001\u7B80\u4ECB\u4E0E\u8BC4\u5206", false, true, "\u652F\u6301\u4F5C\u54C1\u7EA7\u8C46\u74E3\u94FE\u63A5\u6216 subject ID\uFF0C\u6309\u9700\u5237\u65B0"),
        new("\u732B\u773C", "\u4E2D\u56FD\u5927\u9646\u4E0A\u6620\u3001\u7968\u623F\u3001\u60F3\u770B\u4EBA\u6570", false, false, "\u8865\u5145\u5B57\u6BB5\uFF1B\u9075\u5B88\u7F51\u7AD9\u6761\u6B3E"),
        new("TMDb", "\u5168\u7403\u7535\u5F71\u3001\u7535\u89C6\u5267\u3001\u5B63\u96C6\u4E0E\u6D77\u62A5", true, !string.IsNullOrWhiteSpace(tmdbKey), string.IsNullOrWhiteSpace(tmdbKey) ? "\u672A\u914D\u7F6E API key" : "\u5DF2\u914D\u7F6E\uFF0C\u53EF\u5728\u7EBF\u641C\u7D22"),
        new("IMDb \u6570\u636E\u96C6", "IMDb \u7F16\u53F7\u3001\u4EBA\u7269\u4F5C\u54C1\u4E0E\u8BC4\u5206\u7D22\u5F15", false, false, "\u53EF\u5BFC\u5165\u516C\u5F00\u6570\u636E\u96C6"),
        new("OMDb", "IMDb \u8BC4\u5206\u3001\u7B80\u4ECB\u548C\u6D77\u62A5\u8865\u5145", true, !string.IsNullOrWhiteSpace(omdbKey), string.IsNullOrWhiteSpace(omdbKey) ? "\u672A\u914D\u7F6E API key" : "\u5DF2\u914D\u7F6E\uFF0C\u53EF\u5237\u65B0\u8BE6\u60C5"),
        new("KOBIS", "\u97E9\u56FD\u7535\u5F71\u89C2\u4F17\u6570\u4E0E\u7968\u623F", true, !string.IsNullOrWhiteSpace(kobisKey), string.IsNullOrWhiteSpace(kobisKey) ? "\u672A\u914D\u7F6E API key" : "\u5DF2\u914D\u7F6E"),
        new("Bangumi", "\u65E5\u672C\u52A8\u753B\u3001\u756A\u7EC4\u4E0E\u8BC4\u5206", false, true, "\u5DF2\u542F\u7528\u516C\u5F00\u63A5\u53E3\uFF1B\u4E2D\u6587\u5B57\u6BB5\u5355\u72EC\u4FDD\u5B58"),
        new("TVmaze", "\u7535\u89C6\u5267\u3001\u5B63\u3001\u96C6\u548C\u64AD\u51FA\u65E5\u671F", false, tvmazeConfigured, tvmazeConfigured ? "\u5DF2\u542F\u7528\u516C\u5F00\u63A5\u53E3" : "\u672A\u542F\u7528")
    ];
}
