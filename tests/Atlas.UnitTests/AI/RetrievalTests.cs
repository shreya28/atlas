using Atlas.AI.Retrieval;

namespace Atlas.UnitTests.AI;

public sealed class RetrievalTests
{
    private static string Sentences(int count) => string.Join(' ', Enumerable.Range(1, count).Select(i => $"On day {i} we walked slowly along the river and stopped for tea."));

    [Fact]
    public void A_short_text_is_one_passage_and_an_empty_one_is_none()
    {
        Chunker.Split("We ate dosa.\n\nThen it rained.").Should().Equal("We ate dosa.\nThen it rained.");
        Chunker.Split(" \n ").Should().BeEmpty();
    }

    [Fact]
    public void A_long_text_is_split_at_sentences_with_an_overlap_and_nothing_is_lost()
    {
        var passages = Chunker.Split(Sentences(150));

        passages.Should().HaveCountGreaterThan(3);
        passages.Should().OnlyContain(p => Chunker.Tokens(p) <= Chunker.TargetTokens && p.EndsWith('.') && p.StartsWith("On day"));
        for (var i = 1; i <= 150; i++)
        {
            passages.Should().Contain(p => p.Contains($"On day {i} we"));
        }

        for (var i = 1; i < passages.Count; i++)
        {
            var first = passages[i][..passages[i].IndexOf('.')];
            passages[i - 1].Should().Contain(first, "each passage begins with the end of the one before");
            var shared = passages[i].Split(". ").Count(s => passages[i - 1].Contains(s));
            (shared * Chunker.Tokens(first)).Should().BeInRange(1, Chunker.OverlapTokens + 5);
        }
    }

    [Fact]
    public void A_heading_starts_a_passage_and_is_repeated_through_its_section()
    {
        var passages = Chunker.Split($"Before.\n# Hampi\n{Sentences(80)}\n## Badami\nCaves.");

        passages[0].Should().Be("Before.");
        passages.Skip(1).SkipLast(1).Should().HaveCountGreaterThan(1).And.OnlyContain(p => p.StartsWith("Hampi\n"));
        passages[^1].Should().Be("Badami\nCaves.");
    }

    [Theory]
    [InlineData("a")] // One endless word.
    [InlineData("தமிழ்")] // No spaces: every character counts as a token.
    [InlineData("word ")] // One sentence without an end.
    public void Text_without_sentences_is_still_kept_under_the_limit(string piece)
    {
        var passages = Chunker.Split(string.Concat(Enumerable.Repeat(piece, 20_000 / piece.Length)));

        passages.Should().HaveCountGreaterThan(1).And.OnlyContain(p => Chunker.Tokens(p) <= Chunker.TargetTokens);
    }

    [Fact]
    public void Tokens_are_counted_with_caution_for_other_scripts()
    {
        Chunker.Tokens("We ate dosa.").Should().Be(4);
        Chunker.Tokens("International").Should().Be(4);
        Chunker.Tokens("கோவில்").Should().Be(6);
    }

    [Fact]
    public void Merging_prefers_what_both_lists_have_and_counts_an_item_once()
    {
        Guid Id(int n) => new($"00000000-0000-0000-0000-{n:D12}");
        var merged = Fusion.Merge(
            [
                new(Id(1), Id(101), ByWords: 1, ByMeaning: null),
                new(Id(2), Id(102), ByWords: 2, ByMeaning: 2),
                new(Id(3), Id(103), ByWords: null, ByMeaning: 1),
                new(Id(4), Id(102), ByWords: 3, ByMeaning: null),
            ], 10);

        merged.Select(m => m.DocumentId).Should().Equal(Id(102), Id(101), Id(103));
        merged[0].ChunkId.Should().Be(Id(2), "an item is shown with its best passage");
        merged[1].Score.Should().Be(merged[2].Score, "first by words and first by meaning are worth the same");
        Fusion.Merge([new(Id(1), Id(101), 1, null)], 0).Should().BeEmpty();
    }

    [Fact]
    public async Task The_queue_forgets_doubles_and_wakes_the_worker_once()
    {
        using var queue = new ChangeQueue();
        var id = Guid.NewGuid();
        queue.Add("journal", [id, id]);
        queue.Add("journal", [id]);

        queue.HasWaiting.Should().BeTrue();
        await queue.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        queue.TakeAll().Should().Equal(("journal", id));
        queue.HasWaiting.Should().BeFalse();
    }

    [Theory]
    [InlineData("We walked. Nobody was there", "We walked. Nobody was there.", true, "We walked. Nobody was there.")]
    [InlineData("sunrise, all the way", "We walked before sunrise, all the way to the river.", true, "… sunrise, all the way …")]
    [InlineData("We walked", "We walked before sunrise.", true, "We walked …")]
    [InlineData("We walked.", "We walked.", false, "… We walked.")]
    [InlineData("", "", true, "")]
    public void An_excerpt_shows_where_it_was_cut(string cut, string text, bool first, string expected) =>
        Excerpt.Of(cut, text, first).Should().Be(expected);
}
