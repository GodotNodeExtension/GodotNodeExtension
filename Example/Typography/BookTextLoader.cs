using System.Collections.Generic;
using Godot;

namespace GodotNodeExtension.Example.Typography;

/// <summary>One chapter read from a plain-text book asset.</summary>
public sealed class BookChapter
{
    /// <summary>Chapter title, without the markdown heading marker.</summary>
    public required string Title { get; init; }

    /// <summary>Non-empty text lines in reading order.</summary>
    public List<string> Paragraphs { get; } = [];
}

/// <summary>
/// Reads a plain-text book made of <c>## Chapter title</c> headings and blank-line-separated paragraphs.
/// The host owns this preprocessing; the typography engine only receives the resulting document.
/// </summary>
public static class BookTextLoader
{
    /// <summary>Load and split a book asset from a Godot resource path.</summary>
    /// <param name="resourcePath">Resource path of the plain-text asset.</param>
    /// <returns>Chapters in file order.</returns>
    public static List<BookChapter> Load(string resourcePath) =>
        Parse(FileAccess.GetFileAsString(resourcePath));

    /// <summary>Split plain text into chapters and paragraphs.</summary>
    /// <param name="text">Plain book text.</param>
    /// <returns>Chapters in file order.</returns>
    public static List<BookChapter> Parse(string text)
    {
        var chapters = new List<BookChapter>();
        BookChapter? current = null;

        foreach (string rawLine in text.Split('\n'))
        {
            string line = rawLine.Trim();

            if (line.StartsWith("## ", System.StringComparison.Ordinal))
            {
                current = new BookChapter { Title = line[3..].Trim() };
                chapters.Add(current);
                continue;
            }

            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            current?.Paragraphs.Add(line);
        }

        return chapters;
    }
}
