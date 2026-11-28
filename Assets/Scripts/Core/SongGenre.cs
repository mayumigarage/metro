using System;
using UnityEngine;

/// <summary>
/// The genre folders of the song select, drawn as subway lines: each genre has a line
/// letter and colour, and its songs are the stations of that line. A chart picks its
/// folder with "genre" (the id or the letter); a chart without one is an original.
/// The genre select can also sort the library into other folders (added date, title /
/// artist initials, everything): those are SongGenre instances too, made by
/// <see cref="SongLibraryOrder"/> with their own rule for which songs they hold.
/// </summary>
public sealed class SongGenre
{
    public static readonly SongGenre[] All =
    {
        new SongGenre(0, "pops", "P", "ポップス", new Color32(0xF0, 0x6E, 0xAA, 0xFF)),
        new SongGenre(1, "vocaloid", "V", "ボカロ", new Color32(0x00, 0xA9, 0xA5, 0xFF)),
        new SongGenre(2, "game", "G", "ゲーム", new Color32(0x8B, 0x6F, 0xD0, 0xFF)),
        new SongGenre(3, "original", "M", "オリジナル", new Color32(0xE6, 0x00, 0x12, 0xFF))
    };

    /// <summary>Position in <see cref="All"/> (or in its own grouping's folders, <see cref="SongLibraryOrder.Folders"/>).</summary>
    public readonly int Index;

    /// <summary>The chart's "genre" value.</summary>
    public readonly string Id;

    /// <summary>Line letter on the badges, e.g. P for P01, P02...</summary>
    public readonly string Letter;

    public readonly string Name;

    /// <summary>The name under the folder's badge on the genre select.</summary>
    public readonly string ShortName;

    public readonly Color Color;

    /// <summary>Which songs a folder of another grouping holds; null for a genre (the chart's "genre").</summary>
    private readonly Func<SongChartData, bool> match;

    private SongGenre(int index, string id, string letter, string name, Color color, Func<SongChartData, bool> match = null, string shortName = null)
    {
        this.match = match;
        Index = index;
        Id = id;
        Letter = letter;
        Name = name;
        ShortName = shortName ?? name;
        Color = color;
    }

    /// <summary>A folder of another grouping than genre: the songs <paramref name="match"/> accepts.</summary>
    public static SongGenre CreateFolder(int index, string id, string letter, string name, Color color, Func<SongChartData, bool> match, string shortName = null)
    {
        return new SongGenre(index, id, letter, name, color, match ?? (chart => false), shortName);
    }

    /// <summary>Whether <paramref name="chart"/> is one of this folder's songs.</summary>
    public bool Contains(SongChartData chart)
    {
        return chart != null && (match != null ? match(chart) : chart.Genre == this);
    }

    /// <summary>Where charts without a (known) genre go.</summary>
    public static SongGenre Default => All[All.Length - 1];

    /// <summary>The genre a chart's "genre" value names (its id or its letter, any case); Default otherwise.</summary>
    public static SongGenre Find(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return Default;
        }

        string trimmed = key.Trim();
        foreach (SongGenre genre in All)
        {
            if (string.Equals(genre.Id, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(genre.Letter, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return genre;
            }
        }

        return Default;
    }

    /// <summary>Station number of a song on its line: "01", "02"...</summary>
    public static string FormatStation(int number)
    {
        return Mathf.Clamp(number, 0, 99).ToString("00");
    }
}
