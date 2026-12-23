using System.Text;

namespace Atlas.AI.Retrieval;

/// <summary>
/// Splits a text into passages of about 500 tokens that overlap by about 15%, at headings, paragraphs and sentences
/// where it can. A Markdown heading starts a new passage and is repeated in every passage of its section.
/// </summary>
internal static class Chunker
{
    /// <summary>Part of every stamp: raising it makes the next check split and index everything again.</summary>
    public const int Version = 1;
    public const int TargetTokens = 500;
    public const int OverlapTokens = 75;

    public static IReadOnlyList<string> Split(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var passages = new List<string>();
        foreach (var (heading, body) in Sections(text.ReplaceLineEndings("\n")))
        {
            var room = Math.Max(TargetTokens - Tokens(heading), TargetTokens / 2);
            var current = new List<string>();
            var size = 0;
            var fresh = false; // Whether it holds anything that the passage before it doesn't.
            foreach (var piece in Pieces(body, room - OverlapTokens))
            {
                var tokens = Tokens(piece);
                if (size + tokens > room && fresh)
                {
                    passages.Add(Join(heading, current));
                    current = Tail(current);
                    size = current.Sum(Tokens);
                }

                current.Add(piece);
                size += tokens;
                fresh = true;
            }

            if (fresh || heading.Length > 0)
            {
                passages.Add(Join(heading, current));
            }
        }

        return passages;
    }

    /// <summary>
    /// A cautious guess at the tokens in a text, without the model's own tokenizer: a Latin word is one for every four
    /// letters, and every other character counts as one, as Indian and East Asian scripts are split that finely.
    /// </summary>
    public static int Tokens(string text)
    {
        var total = 0;
        var run = 0;
        foreach (var c in text)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                run++;
                continue;
            }

            total += (run + 3) / 4;
            run = 0;
            if (!char.IsWhiteSpace(c))
            {
                total++;
            }
        }

        return total + ((run + 3) / 4);
    }

    private static IEnumerable<(string Heading, string Body)> Sections(string text)
    {
        var heading = "";
        var body = new StringBuilder();
        foreach (var line in text.Split('\n'))
        {
            var hashes = line.TakeWhile(c => c == '#').Count();
            if (hashes is >= 1 and <= 6 && line.Length > hashes + 1 && line[hashes] == ' ' && line.Length <= 200)
            {
                if (heading.Length > 0 || !string.IsNullOrWhiteSpace(body.ToString()))
                {
                    yield return (heading, body.ToString());
                }

                heading = line[(hashes + 1)..].Trim();
                body.Clear();
            }
            else
            {
                body.Append(line).Append('\n');
            }
        }

        if (heading.Length > 0 || !string.IsNullOrWhiteSpace(body.ToString()))
        {
            yield return (heading, body.ToString());
        }
    }

    /// <summary>Sentences, and the end of each paragraph as a line break. One that is too long by itself is cut at words, then anywhere.</summary>
    private static IEnumerable<string> Pieces(string body, int most)
    {
        foreach (var paragraph in body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var sentences = Sentences(paragraph).ToList();
            for (var i = 0; i < sentences.Count; i++)
            {
                var end = i == sentences.Count - 1 ? "\n" : " ";
                foreach (var part in Tokens(sentences[i]) <= most ? [sentences[i]] : Cut(sentences[i], most))
                {
                    yield return part + end;
                }
            }
        }
    }

    private static IEnumerable<string> Sentences(string paragraph)
    {
        var start = 0;
        for (var i = 0; i < paragraph.Length - 1; i++)
        {
            // The danda ends a sentence in Hindi and other Indian languages; the wide full stop does in Japanese and Chinese.
            if ((paragraph[i] is '.' or '!' or '?' or '…' or '।' && char.IsWhiteSpace(paragraph[i + 1])) || paragraph[i] is '。' or '！' or '？')
            {
                yield return paragraph[start..(i + 1)].Trim();
                start = i + 1;
            }
        }

        if (paragraph[start..].Trim() is { Length: > 0 } rest)
        {
            yield return rest;
        }
    }

    private static IEnumerable<string> Cut(string sentence, int most)
    {
        var current = new StringBuilder();
        var size = 0;
        foreach (var word in sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            // No more characters than tokens allowed can never be too much, whatever the script.
            foreach (var part in Tokens(word) <= most ? [word] : word.Chunk(most).Select(c => new string(c)))
            {
                var tokens = Tokens(part);
                if (size + tokens > most && size > 0)
                {
                    yield return current.ToString().TrimEnd();
                    current.Clear();
                    size = 0;
                }

                current.Append(part).Append(' ');
                size += tokens;
            }
        }

        if (size > 0)
        {
            yield return current.ToString().TrimEnd();
        }
    }

    private static List<string> Tail(List<string> pieces)
    {
        var tail = new List<string>();
        var size = 0;
        for (var i = pieces.Count - 1; i >= 0 && size + Tokens(pieces[i]) <= OverlapTokens; i--)
        {
            tail.Insert(0, pieces[i]);
            size += Tokens(pieces[i]);
        }

        return tail;
    }

    private static string Join(string heading, List<string> pieces) =>
        (heading.Length == 0 ? string.Concat(pieces) : $"{heading}\n{string.Concat(pieces)}").Trim();
}
