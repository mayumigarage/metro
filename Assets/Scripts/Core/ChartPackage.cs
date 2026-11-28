using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using CompressionLevel = System.IO.Compression.CompressionLevel;
using ZipArchive = System.IO.Compression.ZipArchive;
using ZipArchiveEntry = System.IO.Compression.ZipArchiveEntry;
using ZipArchiveMode = System.IO.Compression.ZipArchiveMode;

/// <summary>
/// Sharing charts between players. A chart package (<c>.metrochart</c>) is a zip holding one song:
/// the chart JSON of each difficulty, the music and the cover art, all as flat files, with each
/// chart's <c>audio</c> / <c>jacket</c> naming a file of the package. A zip made by hand the same
/// way imports too, and so does a bare chart JSON (its music and art are looked for beside it).
///
/// Packages come from other people, so nothing in one decides where a file is written: only the
/// file names are taken (never their folders), only known file types, within size limits.
/// </summary>
public static class ChartPackage
{
    public const string Extension = "metrochart";

    private const int MaxEntries = 200;
    private const long MaxChartBytes = 8L * 1024 * 1024;
    private const long MaxImageBytes = 20L * 1024 * 1024;
    private const long MaxAudioBytes = 200L * 1024 * 1024;
    private const long MaxTotalBytes = 500L * 1024 * 1024;

    private static readonly string[] AudioExtensions = { ".wav", ".ogg", ".mp3", ".aif", ".aiff" };
    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg" };

    /// <summary>What an import did: for the screen that asked for it.</summary>
    public sealed class ImportResult
    {
        /// <summary>The chart files written.</summary>
        public readonly List<string> Paths = new List<string>();

        /// <summary>Genre of the first chart written (or already there): where to look for it.</summary>
        public SongGenre Genre;

        /// <summary>The first chart written (or already there).</summary>
        public SongChartData Chart;
    }

    /// <summary>A chart that is already in the library.</summary>
    private sealed class Existing
    {
        public string Id;
        public SongChartData Chart;
    }

    /// <summary>A chart read from a package, before anything is written.</summary>
    private sealed class Incoming
    {
        public string Name;
        public SongChartData Chart;

        /// <summary>The file the chart's music / art comes from, null when none came with it.</summary>
        public string AudioFile;
        public string JacketFile;

        /// <summary>The library chart this one would replace (same song and difficulty), if any.</summary>
        public Existing Match;

        public bool AlreadyThere;
    }

    // ---- Import ---------------------------------------------------------------------

    /// <summary>
    /// Asks for a package or chart file, imports it and says what happened. Null when nothing was
    /// imported (cancelled, or it could not be read). The caller reloads the library.
    /// </summary>
    public static ImportResult ImportInteractive()
    {
        string filter = $"譜面パッケージ・譜面 (*.{Extension};*.zip;*.json)\0*.{Extension};*.zip;*.json\0すべてのファイル (*.*)\0*.*\0\0";
        string source = NativeDialogs.OpenFile("譜面を読み込む", filter, DownloadsDirectory());
        if (string.IsNullOrEmpty(source))
        {
            return null;
        }

        string temporary = Path.Combine(Application.temporaryCachePath, "ChartImport", Guid.NewGuid().ToString("N"));
        try
        {
            List<Incoming> incoming = Read(source, temporary);
            if (incoming.Count == 0)
            {
                NativeDialogs.Notify("譜面を読み込めません", $"{Path.GetFileName(source)} に譜面が見つかりませんでした。");
                return null;
            }

            MatchExisting(incoming);
            List<Incoming> clashes = incoming.Where(item => !item.AlreadyThere && item.Match != null).ToList();
            bool overwrite = false;
            if (clashes.Count > 0)
            {
                string names = string.Join("\n", clashes.Select(item => $"・{Describe(item.Match.Chart)}（{item.Match.Id}）"));
                switch (NativeDialogs.AskSave("同じ曲の譜面があります",
                    $"同じ曲・同じ難易度の譜面がすでにあります。\n\n{names}\n\n上書きしますか？\n\nはい: 上書きする\nいいえ: 別の譜面として追加する\nキャンセル: 読み込まない"))
                {
                    case NativeDialogs.Answer.Yes:
                        overwrite = true;
                        break;
                    case NativeDialogs.Answer.No:
                        break;
                    default:
                        return null;
                }
            }

            List<string> warnings = new List<string>();
            ImportResult result = Install(incoming, overwrite, warnings);
            NativeDialogs.Notify("譜面の読み込み", Summarize(incoming, warnings));
            return result;
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            Debug.LogWarning($"Chart import of '{source}' failed: {exception}");
            NativeDialogs.Notify("譜面を読み込めません", exception.Message);
            return null;
        }
        finally
        {
            DeleteTemporary(temporary);
        }
    }

    private static string Summarize(List<Incoming> incoming, List<string> warnings)
    {
        StringBuilder text = new StringBuilder();
        List<Incoming> added = incoming.Where(item => !item.AlreadyThere).ToList();
        if (added.Count > 0)
        {
            text.Append($"{added.Count} 譜面を読み込みました。\n");
            foreach (Incoming item in added)
            {
                text.Append($"\n・{Describe(item.Chart)}");
            }
        }

        int skipped = incoming.Count - added.Count;
        if (skipped > 0)
        {
            text.Append(added.Count > 0 ? "\n\n" : string.Empty).Append($"{skipped} 譜面は同じものがすでにあるため、読み込みませんでした。");
        }

        if (warnings.Count > 0)
        {
            text.Append("\n\n注意:");
            foreach (string warning in warnings.Distinct())
            {
                text.Append('\n').Append(warning);
            }
        }

        return text.ToString();
    }

    private static string Describe(SongChartData chart)
    {
        string artist = string.IsNullOrWhiteSpace(chart.artist) ? string.Empty : " / " + chart.artist;
        return $"{chart.title}{artist}  [{chart.Difficulty.Name} Lv{chart.level}]";
    }

    /// <summary>The charts of a package or of a bare chart file; a package is unpacked into <paramref name="temporary"/>.</summary>
    private static List<Incoming> Read(string source, string temporary)
    {
        bool bare = string.Equals(Path.GetExtension(source), ".json", StringComparison.OrdinalIgnoreCase);
        // File name -> where its content is now.
        Dictionary<string, string> files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<string> chartFiles = new List<string>();
        if (bare)
        {
            foreach (string path in Directory.GetFiles(Path.GetDirectoryName(source)))
            {
                if (IsMedia(path) && new FileInfo(path).Length <= SizeLimit(path))
                {
                    files[Path.GetFileName(path)] = path;
                }
            }

            if (new FileInfo(source).Length <= MaxChartBytes)
            {
                chartFiles.Add(source);
            }
        }
        else
        {
            Unpack(source, temporary, files);
            chartFiles.AddRange(files.Values.Where(path => Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase)));
            chartFiles.Sort(StringComparer.OrdinalIgnoreCase);
        }

        List<Incoming> charts = new List<Incoming>();
        foreach (string path in chartFiles)
        {
            string json = File.ReadAllText(path);
            // Any other JSON would parse into an empty chart.
            if (!json.Contains("\"notes\"") && !json.Contains("\"lasers\""))
            {
                continue;
            }

            string name = Path.GetFileNameWithoutExtension(path);
            SongChartData chart = ChartLoader.Parse(json, name);
            if (chart == null)
            {
                continue;
            }

            Sanitize(chart);
            // A package is one song, so its only music / art belongs to its charts even under another name.
            charts.Add(new Incoming
            {
                Name = name,
                Chart = chart,
                AudioFile = FindMedia(chart.audio, files, AudioExtensions, !bare),
                JacketFile = FindMedia(chart.jacket, files, ImageExtensions, !bare)
            });
        }

        return charts;
    }

    private static void Unpack(string source, string temporary, Dictionary<string, string> files)
    {
        Directory.CreateDirectory(temporary);
        using FileStream stream = File.OpenRead(source);
        using ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read);
        if (zip.Entries.Count > MaxEntries)
        {
            throw new InvalidDataException("パッケージ内のファイルが多すぎます。");
        }

        long total = 0;
        byte[] buffer = new byte[81920];
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            // Only the name: a path inside the zip never chooses where a file goes.
            string full = entry.FullName.Replace('\\', '/');
            string name = full.Substring(full.LastIndexOf('/') + 1);
            if (name.Length == 0 || name[0] == '.' || full.StartsWith("__MACOSX/", StringComparison.Ordinal)
                || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || files.ContainsKey(name)
                || !(IsMedia(name) || name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            long limit = SizeLimit(name);
            long written = 0;
            string path = Path.Combine(temporary, name);
            using (Stream input = entry.Open())
            using (FileStream output = File.Create(path))
            {
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    // Counted as it unpacks: the sizes written in a zip need not be true.
                    written += read;
                    total += read;
                    if (written > limit || total > MaxTotalBytes)
                    {
                        throw new InvalidDataException($"{name} が大きすぎます。");
                    }

                    output.Write(buffer, 0, read);
                }
            }

            files[name] = path;
        }
    }

    /// <summary>The file a chart's audio / jacket value means among <paramref name="files"/>, or null.</summary>
    private static string FindMedia(string value, Dictionary<string, string> files, string[] extensions, bool takeTheOnlyOne)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            string reference = AudioImport.IsFileAudio(value) ? value.Substring(AudioImport.FilePrefix.Length) : value;
            reference = reference.Replace('\\', '/');
            string name = reference.Substring(reference.LastIndexOf('/') + 1);
            if (HasExtension(name, extensions) && files.TryGetValue(name, out string exact))
            {
                return exact;
            }

            foreach (string extension in extensions)
            {
                if (files.TryGetValue(name + extension, out string path))
                {
                    return path;
                }
            }
        }

        if (!takeTheOnlyOne)
        {
            return null;
        }

        List<string> candidates = files.Where(file => HasExtension(file.Key, extensions)).Select(file => file.Value).ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }

    /// <summary>Values the game takes for granted in its own charts, which a stranger's file need not keep to.</summary>
    private static void Sanitize(SongChartData chart)
    {
        chart.bpm = chart.bpm >= 1f && chart.bpm <= 1000f ? chart.bpm : 120f;
        chart.level = Mathf.Clamp(chart.level, 0, 99);
        chart.difficulty = chart.Difficulty.Index;
        chart.notes = chart.notes.Where(note => IsTime(note.time)).ToArray();
        foreach (TapNoteData note in chart.notes)
        {
            note.lane = Mathf.Clamp(note.lane, 0, RhythmStageView.LaneCount - 1);
            note.duration = IsTime(note.duration) ? note.duration : 0d;
            string stick = note.stick?.Trim().ToUpperInvariant();
            note.stick = string.IsNullOrEmpty(stick) ? null : stick[0] == 'L' ? "L" : stick[0] == 'R' ? "R" : null;
        }

        chart.lasers = chart.lasers.Where(laser => laser.points.All(point => IsTime(point.time)
            && !float.IsNaN(point.x) && !float.IsNaN(point.y))).ToArray();
        foreach (LaserNoteData laser in chart.lasers)
        {
            laser.side = Mathf.Clamp(laser.side, 0, 1);
        }

        chart.guides = chart.guides.Where(IsTime).ToArray();
    }

    /// <summary>A song time that makes sense: not negative and under an hour.</summary>
    private static bool IsTime(double time)
    {
        return time >= 0d && time <= 3600d;
    }

    /// <summary>Marks the charts the library already has, and those that would replace one of its charts.</summary>
    private static void MatchExisting(List<Incoming> incoming)
    {
        List<Existing> library = LoadLibraryCharts();
        HashSet<Existing> claimed = new HashSet<Existing>();
        foreach (Incoming item in incoming)
        {
            List<Existing> same = library.Where(existing => IsSameSong(existing.Chart, item.Chart)
                && existing.Chart.Difficulty == item.Chart.Difficulty && !claimed.Contains(existing)).ToList();
            Existing identical = same.FirstOrDefault(existing => IsIdentical(existing.Chart, item));
            item.AlreadyThere = identical != null;
            item.Match = identical
                ?? same.FirstOrDefault(existing => string.Equals(existing.Id, item.Name, StringComparison.OrdinalIgnoreCase))
                ?? same.FirstOrDefault();
            if (item.Match != null)
            {
                claimed.Add(item.Match);
            }
        }
    }

    private static bool IsIdentical(SongChartData existing, Incoming item)
    {
        return WriteWith(existing, null, null) == WriteWith(item.Chart, null, null)
            && IsSameMedia(existing.audio, item.Chart.audio, item.AudioFile, true)
            && IsSameMedia(existing.jacket, item.Chart.jacket, item.JacketFile, false);
    }

    private static bool IsSameMedia(string existingValue, string incomingValue, string incomingFile, bool audio)
    {
        if (incomingFile == null)
        {
            return (existingValue ?? string.Empty) == (incomingValue ?? string.Empty);
        }

        string existingFile = ResolveSourceFile(existingValue, audio);
        return existingFile != null && new FileInfo(existingFile).Length == new FileInfo(incomingFile).Length
            && File.ReadAllBytes(existingFile).AsSpan().SequenceEqual(File.ReadAllBytes(incomingFile));
    }

    private static ImportResult Install(List<Incoming> incoming, bool overwrite, List<string> warnings)
    {
        ImportResult result = new ImportResult();
        string folder = ChartLoader.UserChartsDirectory;
        Directory.CreateDirectory(folder);
        HashSet<string> taken = new HashSet<string>(LoadLibraryCharts().Select(existing => existing.Id), StringComparer.OrdinalIgnoreCase);
        // To tell the files this import creates from ones that were already here: only the former may be deleted later.
        HashSet<string> mediaBefore = MediaFiles();
        foreach (Incoming item in incoming)
        {
            SongChartData chart = item.Chart;
            result.Genre ??= chart.Genre;
            result.Chart ??= chart;
            if (item.AlreadyThere)
            {
                continue;
            }

            chart.audio = InstallMedia(item.AudioFile, chart.audio, true, chart, warnings);
            chart.jacket = InstallMedia(item.JacketFile, chart.jacket, false, chart, warnings);
            RecordNewMedia(chart.audio, true, mediaBefore);
            RecordNewMedia(chart.jacket, false, mediaBefore);

            string id = overwrite && item.Match != null ? item.Match.Id : FreeName(item.Name, folder, taken);
            taken.Add(id);
            string path = Path.Combine(folder, id + ".json");
            // Overwriting a chart of the player's own does not make it deletable as an imported one.
            bool isNew = !File.Exists(path);
            File.WriteAllText(path, ChartJsonWriter.Write(chart), new UTF8Encoding(false));
            if (isNew)
            {
                ImportedCharts.AddChart(id);
            }
#if UNITY_EDITOR
            // The game reads this folder through Resources, which only sees imported assets.
            UnityEditor.AssetDatabase.ImportAsset($"Assets/Resources/{ChartLoader.ResourcesFolder}/{id}.json",
                UnityEditor.ImportAssetOptions.ForceSynchronousImport);
#endif
            result.Paths.Add(path);
        }

        return result;
    }

    /// <summary>Every file of the folders imported music and art go to.</summary>
    private static HashSet<string> MediaFiles()
    {
        HashSet<string> files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
#if UNITY_EDITOR
        string root = Path.Combine(Application.dataPath, "Resources");
#else
        string root = Application.persistentDataPath;
#endif
        foreach (string name in new[] { "Audio", "Jackets" })
        {
            string folder = Path.Combine(root, name);
            if (Directory.Exists(folder))
            {
                files.UnionWith(Directory.GetFiles(folder).Select(Path.GetFullPath));
            }
        }

        return files;
    }

    private static void RecordNewMedia(string value, bool audio, HashSet<string> mediaBefore)
    {
        string file = ResolveSourceFile(value, audio);
        if (file != null && !mediaBefore.Contains(Path.GetFullPath(file)))
        {
            ImportedCharts.AddMedia(value);
        }
    }

    /// <summary>The value for the imported chart's audio / jacket field.</summary>
    private static string InstallMedia(string file, string value, bool audio, SongChartData chart, List<string> warnings)
    {
        string kind = audio ? "音源" : "表紙画像";
        if (file != null)
        {
            string imported = audio ? AudioImport.Import(file) : ChartJacket.Import(file);
            if (imported == null)
            {
                warnings.Add($"{chart.title}: {kind}を取り込めませんでした。");
            }

            return imported;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        // Nothing came with it. A Resources path can still be music this game ships with;
        // a path to a file of the author's own computer means nothing here.
        string kept = AudioImport.IsFileAudio(value) ? null : value;
        bool found = kept != null && (audio ? Resources.Load<AudioClip>(kept) != null : Resources.Load<Texture2D>(kept) != null);
        if (!found)
        {
            warnings.Add($"{chart.title}: {kind}が付いていません。");
        }

        return kept;
    }

    private static string FreeName(string name, string folder, HashSet<string> taken)
    {
        string candidate = name;
        for (int number = 2; taken.Contains(candidate) || File.Exists(Path.Combine(folder, candidate + ".json")); number++)
        {
            candidate = name + "_" + number;
        }

        return candidate;
    }

    // ---- Export ---------------------------------------------------------------------

    /// <summary>
    /// Writes <paramref name="current"/> and the other difficulties of the same song, with their music
    /// and art, to the package <paramref name="path"/>. Returns a message saying what went in.
    /// </summary>
    public static string Export(SongChartData current, string currentId, string path)
    {
        List<Existing> charts = new List<Existing> { new Existing { Id = currentId, Chart = current } };
        charts.AddRange(LoadLibraryCharts().Where(existing => IsSameSong(existing.Chart, current)
            && !string.Equals(existing.Id, currentId, StringComparison.OrdinalIgnoreCase)));

        List<string> missing = new List<string>();
        // Source file -> its name in the package.
        Dictionary<string, string> media = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string unfinished = path + ".tmp";
        using (FileStream stream = File.Create(unfinished))
        using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach (Existing item in charts)
            {
                string audio = Pack(item.Chart.audio, true, media, names, missing);
                string jacket = Pack(item.Chart.jacket, false, media, names, missing);
                ZipArchiveEntry entry = zip.CreateEntry(item.Id + ".json", CompressionLevel.Optimal);
                using StreamWriter writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(WriteWith(item.Chart, audio, jacket));
            }

            foreach (KeyValuePair<string, string> file in media)
            {
                // Compressed formats gain nothing from being deflated again.
                string extension = Path.GetExtension(file.Value).ToLowerInvariant();
                CompressionLevel level = extension == ".mp3" || extension == ".ogg" || ImageExtensions.Contains(extension)
                    ? CompressionLevel.NoCompression
                    : CompressionLevel.Optimal;
                using Stream output = zip.CreateEntry(file.Value, level).Open();
                using FileStream input = File.OpenRead(file.Key);
                input.CopyTo(output);
            }
        }

        if (File.Exists(path))
        {
            File.Delete(path);
        }

        File.Move(unfinished, path);

        string message = $"{charts.Count} 譜面を {Path.GetFileName(path)} に書き出しました。";
        if (media.Keys.All(file => !HasExtension(file, AudioExtensions)))
        {
            message += "\n\n注意: 音源は入っていません。";
        }

        if (missing.Count > 0)
        {
            message += "\n\n次のファイルが見つからないため、入れられませんでした:\n" + string.Join("\n", missing.Distinct());
        }

        return message;
    }

    /// <summary>Takes a chart's audio / jacket into the package and returns what the packed chart should call it.</summary>
    private static string Pack(string value, bool audio, Dictionary<string, string> media, HashSet<string> names, List<string> missing)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string source = ResolveSourceFile(value, audio);
        if (source == null)
        {
            // A build cannot get at the files of the songs it ships with: the other player has them too.
            bool bundled = !AudioImport.IsFileAudio(value)
                && (audio ? Resources.Load<AudioClip>(value) != null : Resources.Load<Texture2D>(value) != null);
            if (!bundled)
            {
                missing.Add(value);
            }

            return value;
        }

        if (media.TryGetValue(source, out string packed))
        {
            return packed;
        }

        string baseName = Path.GetFileNameWithoutExtension(source);
        string extension = Path.GetExtension(source).ToLowerInvariant();
        packed = baseName + extension;
        for (int number = 2; !names.Add(packed); number++)
        {
            packed = $"{baseName}_{number}{extension}";
        }

        media.Add(source, packed);
        return packed;
    }

    // ---- Shared ---------------------------------------------------------------------

    /// <summary>The file behind a chart's audio / jacket value, null when there is none to be had.</summary>
    private static string ResolveSourceFile(string value, bool audio)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (AudioImport.IsFileAudio(value))
        {
            string file = AudioImport.ResolveFilePath(value);
            return file != null && File.Exists(file) ? file : null;
        }

#if UNITY_EDITOR
        UnityEngine.Object asset = audio ? Resources.Load<AudioClip>(value) : (UnityEngine.Object)Resources.Load<Texture2D>(value);
        string assetPath = asset != null ? UnityEditor.AssetDatabase.GetAssetPath(asset) : null;
        return string.IsNullOrEmpty(assetPath) || !File.Exists(assetPath) ? null : Path.GetFullPath(assetPath);
#else
        return null;
#endif
    }

    /// <summary>The charts on disk now (the loaded library may be out of date).</summary>
    public static List<SongChartData> LibraryCharts()
    {
        return LoadLibraryCharts().Select(existing => existing.Chart).ToList();
    }

    /// <summary>Every chart the song select would show, by id (a player's file replaces a bundled chart of its name).</summary>
    private static List<Existing> LoadLibraryCharts()
    {
        Dictionary<string, Existing> charts = new Dictionary<string, Existing>(StringComparer.OrdinalIgnoreCase);
        void Add(string id, string json)
        {
            SongChartData chart = ChartLoader.Parse(json, id);
            if (chart != null)
            {
                charts[id] = new Existing { Id = id, Chart = chart };
            }
        }

#if !UNITY_EDITOR
        foreach (TextAsset asset in Resources.LoadAll<TextAsset>(ChartLoader.ResourcesFolder))
        {
            Add(asset.name, asset.text);
        }
#endif
        // In the Editor this folder is the Resources folder itself.
        if (Directory.Exists(ChartLoader.UserChartsDirectory))
        {
            foreach (string path in Directory.GetFiles(ChartLoader.UserChartsDirectory, "*.json"))
            {
                Add(Path.GetFileNameWithoutExtension(path), File.ReadAllText(path));
            }
        }

        return charts.Values.ToList();
    }

    /// <summary>Same title, artist and genre: the difficulties of one song, as the song select groups them.</summary>
    private static bool IsSameSong(SongChartData left, SongChartData right)
    {
        return left.Genre == right.Genre
            && string.Equals((left.title ?? string.Empty).Trim(), (right.title ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
            && string.Equals((left.artist ?? string.Empty).Trim(), (right.artist ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The chart's JSON with another audio and jacket value; the chart itself is left as it was.</summary>
    private static string WriteWith(SongChartData chart, string audio, string jacket)
    {
        string oldAudio = chart.audio;
        string oldJacket = chart.jacket;
        chart.audio = audio;
        chart.jacket = jacket;
        string json = ChartJsonWriter.Write(chart);
        chart.audio = oldAudio;
        chart.jacket = oldJacket;
        return json;
    }

    private static bool HasExtension(string name, string[] extensions)
    {
        return extensions.Contains(Path.GetExtension(name).ToLowerInvariant());
    }

    private static bool IsMedia(string name)
    {
        return HasExtension(name, AudioExtensions) || HasExtension(name, ImageExtensions);
    }

    private static long SizeLimit(string name)
    {
        return HasExtension(name, AudioExtensions) ? MaxAudioBytes : HasExtension(name, ImageExtensions) ? MaxImageBytes : MaxChartBytes;
    }

    public static bool IsFileError(Exception exception)
    {
        return exception is IOException || exception is UnauthorizedAccessException || exception is InvalidDataException
            || exception is NotSupportedException || exception is ArgumentException;
    }

    private static string DownloadsDirectory()
    {
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        return Directory.Exists(downloads) ? downloads : null;
    }

    private static void DeleteTemporary(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            Debug.LogWarning($"Temporary folder '{folder}' could not be removed: {exception.Message}");
        }
    }
}
