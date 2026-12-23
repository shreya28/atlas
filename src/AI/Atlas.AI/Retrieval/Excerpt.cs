namespace Atlas.AI.Retrieval;

/// <summary>Shows where a quoted passage was cut out of its text.</summary>
internal static class Excerpt
{
    public static string Of(string cut, string text, bool first)
    {
        cut = cut.Trim();
        text = text.Trim();
        var at = text.IndexOf(cut, StringComparison.Ordinal);
        if (cut.Length == 0 || at < 0)
        {
            return cut;
        }

        var rest = text[(at + cut.Length)..];
        // The database leaves out the full stop at the very end.
        return $"{(at > 0 || !first ? "… " : "")}{cut}{(rest.Any(char.IsLetterOrDigit) ? " …" : rest)}";
    }
}
