using CinemaAtlas.Core;

namespace CinemaAtlas.Tests;

public sealed class TitleMatcherTests
{
    [Fact]
    public void Extracts_external_id_and_episode_number()
    {
        const string name = "Breaking.Bad.S02E03.2009.tt0903747.1080p.mkv";

        Assert.Equal("tt0903747", TitleMatcher.ExtractImdbId(name));
        Assert.Equal((2, 3), TitleMatcher.ExtractSeasonEpisode(name));
        Assert.Equal(2009, TitleMatcher.ExtractYear(name));
    }

    [Fact]
    public void Exact_chinese_or_original_title_gets_high_match_score()
    {
        var work = new MediaWork { TitleZh = "盗梦空间", OriginalTitle = "Inception", Year = 2010 };

        Assert.True(TitleMatcher.Score(work, "Inception.2010.1080p.mkv") >= 80);
        Assert.True(TitleMatcher.Score(work, "盗梦空间.2010.mkv") >= 80);
    }
}
