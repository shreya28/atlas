namespace Atlas.Modules.Trips.Documents;

/// <summary>Recognises the allowed file types from their first bytes. The name and the browser's declared type are never trusted.</summary>
internal static class FileSignatures
{
    public static (string ContentType, string Extension)? Detect(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith("%PDF-"u8))
        {
            return ("application/pdf", ".pdf");
        }

        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF)
        {
            return ("image/jpeg", ".jpg");
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return ("image/png", ".png");
        }

        if (head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8))
        {
            return ("image/webp", ".webp");
        }

        return null;
    }

    /// <summary>A safe display name: no folders, no control or reserved characters, at most 120 characters, ending in the real extension.</summary>
    public static string SafeFileName(string? name, string extension)
    {
        var baseName = Path.GetFileName((name ?? string.Empty).Replace('\\', '/'));
        var cleaned = new string(baseName.Where(c => !char.IsControl(c) && c is not ('"' or '<' or '>' or '|' or ':' or '*' or '?' or '/')).ToArray()).Trim().Trim('.');
        var stem = Path.GetFileNameWithoutExtension(cleaned);
        if (string.IsNullOrWhiteSpace(stem))
        {
            stem = "document";
        }

        if (stem.Length > 120)
        {
            stem = stem[..120];
        }

        return stem + extension;
    }
}
