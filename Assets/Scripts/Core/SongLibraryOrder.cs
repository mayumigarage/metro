using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

/// <summary>How the genre select sorts the library into folders.</summary>
public enum SongGrouping
{
    Genre,
    Level,
    Added,
    Artist,
    Title,
    All
}

/// <summary>The order of the songs (stations) on a line of the song select.</summary>
public enum SongSort
{
    Level,
    Title,
    Artist,
    Added
}

/// <summary>
/// The player's choice of folders (genre select) and song order (song select), kept in
/// PlayerPrefs, with the folders of each grouping, the comparison the order uses and the
/// date each chart joined the library (<see cref="GetAdded"/>).
/// </summary>
public static class SongLibraryOrder
{
    private const string Prefix = "metro.library.";
    private const string AddedKey = Prefix + "added";
    private const string SortKey = Prefix + "songSort";

    public static readonly string[] GroupingNames = { "ジャンル", "レベル", "追加日", "アーティスト", "曲名", "すべて" };

    /// <summary>The genre select's heading for each grouping.</summary>
    public static readonly string[] GroupingTitles = { "ジャンル", "レベル", "追加日", "アーティスト", "曲名", "すべての曲" };

    public static readonly string[] SortNames = { "レベル", "曲名", "アーティスト", "追加日" };

    private static readonly Color Red = SignKit.MetroRed;
    private static readonly Color Orange = new Color32(0xF0, 0x83, 0x00, 0xFF);
    private static readonly Color Amber = new Color32(0xF5, 0xB7, 0x00, 0xFF);
    private static readonly Color Green = new Color32(0x00, 0x99, 0x44, 0xFF);
    private static readonly Color Teal = new Color32(0x0A, 0x93, 0x96, 0xFF);
    private static readonly Color Blue = new Color32(0x00, 0x68, 0xB7, 0xFF);
    private static readonly Color Violet = new Color32(0x8B, 0x6F, 0xD0, 0xFF);

    private static bool loaded;
    private static SongGrouping grouping;
    private static SongSort sort;
    private static bool descending;
    private static SongGenre[][] folders;
    private static Dictionary<string, long> added;
    private static StringComparer nameComparer;

    public static SongGrouping Grouping
    {
        get { Load(); return grouping; }
        set
        {
            Load();
            grouping = (SongGrouping)Mathf.Clamp((int)value, 0, GroupingNames.Length - 1);
            PlayerPrefs.SetInt(Prefix + "grouping", (int)grouping);
        }
    }

    public static SongSort Sort
    {
        get { Load(); return sort; }
        set
        {
            Load();
            sort = (SongSort)Mathf.Clamp((int)value, 0, SortNames.Length - 1);
            PlayerPrefs.SetInt(SortKey, (int)sort);
        }
    }

    /// <summary>false = easiest / A / oldest first; true = the other way round.</summary>
    public static bool Descending
    {
        get { Load(); return descending; }
        set
        {
            Load();
            descending = value;
            PlayerPrefs.SetInt(Prefix + "descending", descending ? 1 : 0);
        }
    }

    /// <summary>What the order runs from and to, for the direction plate: "A → Z", "OLD → NEW"...</summary>
    public static string DirectionLabel
    {
        get
        {
            string[] ends = Sort switch
            {
                SongSort.Title => new[] { "A", "Z" },
                SongSort.Artist => new[] { "A", "Z" },
                SongSort.Added => new[] { "古", "新" },
                _ => new[] { "易", "難" }
            };

            return Descending ? $"{ends[1]} → {ends[0]}" : $"{ends[0]} → {ends[1]}";
        }
    }

    private static void Load()
    {
        if (loaded)
        {
            return;
        }

        loaded = true;
        grouping = (SongGrouping)Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "grouping", 0), 0, GroupingNames.Length - 1);
        sort = (SongSort)Mathf.Clamp(PlayerPrefs.GetInt(SortKey, 0), 0, SortNames.Length - 1);
        descending = PlayerPrefs.GetInt(Prefix + "descending", 0) != 0;
    }

    // ---- Folders ----

    /// <summary>The folders of the genre select for <paramref name="mode"/>, left to right.</summary>
    public static SongGenre[] Folders(SongGrouping mode)
    {
        folders ??= BuildFolders();
        return folders[Mathf.Clamp((int)mode, 0, folders.Length - 1)];
    }

    /// <summary>The folders of the current grouping.</summary>
    public static SongGenre[] CurrentFolders => Folders(Grouping);

    /// <summary>The folder of the current grouping that holds <paramref name="chart"/> (the first one; null if none).</summary>
    public static SongGenre FolderOf(SongChartData chart)
    {
        foreach (SongGenre folder in CurrentFolders)
        {
            if (folder.Contains(chart))
            {
                return folder;
            }
        }

        return null;
    }

    private static SongGenre[][] BuildFolders()
    {
        return new[]
        {
            SongGenre.All,
            CreateLevelFolders(),
            new[]
            {
                SongGenre.CreateFolder(0, "added-today", "T", "追加日 今日", Red, chart => GetAgeDays(chart) < 1, "今日"),
                SongGenre.CreateFolder(1, "added-week", "W", "追加日 1週間以内", Orange, chart => GetAgeDays(chart) >= 1 && GetAgeDays(chart) < 7, "1週間以内"),
                SongGenre.CreateFolder(2, "added-month", "M", "追加日 1か月以内", Teal, chart => GetAgeDays(chart) >= 7 && GetAgeDays(chart) < 30, "1か月以内"),
                SongGenre.CreateFolder(3, "added-earlier", "E", "追加日 それ以前", Violet, chart => GetAgeDays(chart) >= 30, "それ以前")
            },
            CreateInitialFolders("artist", "アーティスト", chart => chart.artist),
            CreateInitialFolders("title", "曲名", chart => chart.title),
            new[] { SongGenre.CreateFolder(0, "all", "A", "すべての曲", Blue, chart => true, "すべての曲") }
        };
    }

    // The top of each level folder's range; the last one takes everything above.
    private static readonly int[] LevelTops = { 3, 6, 9, 12, 15, int.MaxValue };

    /// <summary>One folder per range of chart levels (Lv 1–3 … Lv 16+); a song is in each folder it has a chart of.</summary>
    private static SongGenre[] CreateLevelFolders()
    {
        Color[] colors = { Teal, Green, Amber, Orange, Red, Violet };
        SongGenre[] result = new SongGenre[LevelTops.Length];
        for (int index = 0; index < result.Length; index++)
        {
            int bottom = index == 0 ? int.MinValue : LevelTops[index - 1] + 1;
            int top = LevelTops[index];
            string range = index == 0 ? $"1–{top}" : top == int.MaxValue ? $"{bottom}+" : $"{bottom}–{top}";
            result[index] = SongGenre.CreateFolder(index, $"level-{index}", "LV", $"レベル {range}",
                colors[index], chart => chart.level >= bottom && chart.level <= top, $"Lv {range}");
        }

        return result;
    }

    private static readonly string[] InitialLetters = { "A", "G", "M", "S", "あ", "#" };
    private static readonly string[] InitialNames = { "A – F", "G – L", "M – R", "S – Z", "かな", "漢字・その他" };

    private static SongGenre[] CreateInitialFolders(string id, string japanese, Func<SongChartData, string> text)
    {
        Color[] colors = { Red, Orange, Amber, Green, Teal, Violet };
        SongGenre[] result = new SongGenre[InitialLetters.Length];
        for (int index = 0; index < result.Length; index++)
        {
            int bucket = index;
            result[index] = SongGenre.CreateFolder(index, $"{id}-{index}", InitialLetters[index], $"{japanese} {InitialNames[index]}",
                colors[index], chart => GetInitialBucket(text(chart)) == bucket, InitialNames[index]);
        }

        return result;
    }

    /// <summary>
    /// Which initial folder <paramref name="text"/> goes in: 0 A–F, 1 G–L, 2 M–R, 3 S–Z (full-width
    /// letters too), 4 hiragana / katakana, 5 anything else (digits, kanji, symbols, empty).
    /// </summary>
    public static int GetInitialBucket(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 5;
        }

        char first = text.Trim()[0];
        if (first >= '！' && first <= '～')
        {
            first = (char)(first - 0xFEE0);
        }

        first = char.ToUpperInvariant(first);
        if (first >= 'A' && first <= 'Z')
        {
            return first <= 'F' ? 0 : first <= 'L' ? 1 : first <= 'R' ? 2 : 3;
        }

        bool kana = (first >= 'ぁ' && first <= 'ヿ') || (first >= 'ｦ' && first <= 'ﾝ');
        return kana ? 4 : 5;
    }

    // ---- Song order ----

    /// <summary>
    /// Sorts the song groups of a line (each a list of library indices, see
    /// <see cref="ChartLoader.GetSongGroups"/>) in the current order. The groups come in
    /// library order (easiest first), which is the LEVEL order and breaks every tie.
    /// </summary>
    public static void SortGroups(List<List<int>> groups, IReadOnlyList<SongChartData> songs)
    {
        Dictionary<List<int>, int> libraryOrder = new Dictionary<List<int>, int>();
        for (int index = 0; index < groups.Count; index++)
        {
            libraryOrder[groups[index]] = index;
        }

        SongSort key = Sort;
        int sign = Descending ? -1 : 1;
        groups.Sort((left, right) =>
        {
            int result = key switch
            {
                SongSort.Title => CompareNames(songs[left[0]].title, songs[right[0]].title),
                SongSort.Artist => CompareNames(songs[left[0]].artist, songs[right[0]].artist),
                SongSort.Added => GetGroupAdded(left, songs).CompareTo(GetGroupAdded(right, songs)),
                _ => 0
            };

            if (result == 0)
            {
                result = libraryOrder[left].CompareTo(libraryOrder[right]);
            }

            return result * sign;
        });
    }

    /// <summary>Names in dictionary order (kana and width ignored); an empty one goes after the rest.</summary>
    private static int CompareNames(string left, string right)
    {
        bool leftEmpty = string.IsNullOrWhiteSpace(left);
        bool rightEmpty = string.IsNullOrWhiteSpace(right);
        if (leftEmpty || rightEmpty)
        {
            return leftEmpty == rightEmpty ? 0 : leftEmpty ? 1 : -1;
        }

        if (nameComparer == null)
        {
            try
            {
                nameComparer = StringComparer.Create(CultureInfo.GetCultureInfo("ja-JP"), CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth);
            }
            catch (Exception)
            {
                // Without culture data (invariant globalisation) plain ordinal order still sorts A–Z.
                nameComparer = StringComparer.OrdinalIgnoreCase;
            }
        }

        return nameComparer.Compare(left.Trim(), right.Trim());
    }

    /// <summary>A song joined the library with its first difficulty.</summary>
    private static long GetGroupAdded(List<int> group, IReadOnlyList<SongChartData> songs)
    {
        long earliest = long.MaxValue;
        foreach (int index in group)
        {
            earliest = Math.Min(earliest, GetAdded(songs[index]).Ticks);
        }

        return earliest;
    }

    // ---- Added dates ----

    /// <summary>
    /// When the chart joined the library: the first time this game saw it, or its file's creation
    /// time when it has a file in the chart folder (made in the chart editor or imported).
    /// Remembered in PlayerPrefs, so it stays put when the file is saved again.
    /// </summary>
    public static DateTime GetAdded(SongChartData chart)
    {
        if (chart == null || string.IsNullOrEmpty(chart.id))
        {
            return DateTime.Now;
        }

        LoadAdded();
        if (added.TryGetValue(chart.id, out long ticks))
        {
            return new DateTime(ticks, DateTimeKind.Local);
        }

        DateTime when = DateTime.Now;
        try
        {
            string path = Path.Combine(ChartLoader.UserChartsDirectory, chart.id + ".json");
            if (File.Exists(path))
            {
                DateTime created = File.GetCreationTime(path);
                if (created < when)
                {
                    when = created;
                }
            }
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
        {
            // No file date: the chart counts as added now.
        }

        added[chart.id] = when.Ticks;
        SaveAdded();
        return when;
    }

    /// <summary>Whole days since the chart was added, counted in calendar days (added today = 0).</summary>
    private static int GetAgeDays(SongChartData chart)
    {
        return (int)(DateTime.Today - GetAdded(chart).Date).TotalDays;
    }

    private static void LoadAdded()
    {
        if (added != null)
        {
            return;
        }

        added = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in PlayerPrefs.GetString(AddedKey, string.Empty).Split('\n'))
        {
            int tab = line.LastIndexOf('\t');
            if (tab > 0 && long.TryParse(line.Substring(tab + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks))
            {
                added[line.Substring(0, tab)] = ticks;
            }
        }
    }

    private static void SaveAdded()
    {
        List<string> lines = new List<string>();
        foreach (KeyValuePair<string, long> entry in added)
        {
            lines.Add(entry.Key + "\t" + entry.Value.ToString(CultureInfo.InvariantCulture));
        }

        PlayerPrefs.SetString(AddedKey, string.Join("\n", lines));
    }
}
