namespace FlashTool.Core.Shell;

/// <summary>
/// The file extensions of the "Open with FlashTool" item of the Windows Explorer context menu:
/// defaults, parsing of the list typed by the user and formatting.
/// </summary>
public static class ExplorerMenuExtensions
{
    /// <summary>
    /// Every extension FlashTool opens: plain images first, then the containers it unpacks on the fly.
    /// Explorer looks only at the last extension, so ".img.xz" is covered by ".xz".
    /// </summary>
    public static readonly IReadOnlyList<string> Defaults =
    [
        ".img", ".iso", ".bin", ".raw", ".dd", ".wic",
        ".xz", ".gz", ".zst", ".bz2", ".zip", ".7z",
    ];

    /// <summary>The longest extension accepted (without the dot).</summary>
    public const int MaxLength = 32;

    public static string DefaultText => Format(Defaults);

    /// <summary>"img, iso, xz": the form shown in the settings.</summary>
    public static string Format(IEnumerable<string> extensions) => string.Join(", ", extensions.Select(e => e.TrimStart('.')));

    /// <summary>
    /// Reads a list typed by the user: separated by commas, semicolons or spaces, with or without the dot or "*.".
    /// On success gives lower-case extensions with a dot, without repeats, in the order typed.
    /// On failure <paramref name="invalid"/> is the first entry that is not an extension,
    /// or null when the list is empty.
    /// </summary>
    public static bool TryParse(string? text, out IReadOnlyList<string> extensions, out string? invalid)
    {
        var result = new List<string>();
        foreach (var raw in (text ?? string.Empty).Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var name = raw.StartsWith("*.", StringComparison.Ordinal) ? raw[2..] : raw.TrimStart('.');
            if (name.Length == 0 || name.Length > MaxLength || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            {
                extensions = [];
                invalid = raw;
                return false;
            }

            var ext = "." + name.ToLowerInvariant();
            if (!result.Contains(ext))
            {
                result.Add(ext);
            }
        }

        extensions = result;
        invalid = null;
        return result.Count > 0;
    }
}
