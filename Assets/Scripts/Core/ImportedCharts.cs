using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Remembers which chart files and which music / art files came in by import (<see cref="ChartPackage"/>),
/// and deletes them. Only those can be deleted: the bundled charts and the ones the player made are never
/// listed here. The list is in PlayerPrefs, which the Editor and a build keep apart, as they do the files.
/// </summary>
public static class ImportedCharts
{
    private const string Key = "metro.imported";

    [Serializable]
    private sealed class Registry
    {
        /// <summary>Chart ids (file names) written as new files by an import.</summary>
        public List<string> charts = new List<string>();

        /// <summary><c>audio</c> / <c>jacket</c> values whose file an import created.</summary>
        public List<string> media = new List<string>();
    }

    /// <summary>True for a chart that came in by import and whose file is still there.</summary>
    public static bool Contains(string id)
    {
        return !string.IsNullOrEmpty(id) && IndexOf(Load().charts, id) >= 0 && File.Exists(ChartPath(id));
    }

    public static void AddChart(string id)
    {
        Edit(registry => AddOnce(registry.charts, id));
    }

    public static void AddMedia(string value)
    {
        Edit(registry => AddOnce(registry.media, value));
    }

    /// <summary>The chart file of this name is no longer an imported one (the editor made a new chart under it).</summary>
    public static void Forget(string id)
    {
        Edit(registry => registry.charts.RemoveAll(other => Same(other, id)));
    }

    public static void Rename(string oldId, string newId)
    {
        Edit(registry =>
        {
            int index = IndexOf(registry.charts, oldId);
            if (index >= 0)
            {
                registry.charts[index] = newId;
            }
        });
    }

    /// <summary>
    /// Asks which of a song's imported charts to delete when <paramref name="chosen"/> is selected:
    /// <paramref name="ofSong"/> holds every imported difficulty of it. Null = leave them all.
    /// </summary>
    public static List<SongChartData> AskWhatToDelete(SongChartData chosen, List<SongChartData> ofSong)
    {
        const string title = "曲の削除";
#if UNITY_EDITOR
        const string fate = "ファイルはごみ箱に移ります。";
#else
        const string fate = "元に戻せません。";
#endif
        string consequences = "譜面と、ほかの曲で使っていない音源・表紙画像、ベストスコアが消えます。\n" + fate;
        if (ofSong.Count <= 1)
        {
            return NativeDialogs.ConfirmDelete(title,
                $"「{chosen.title}」[{chosen.Difficulty.JapaneseName} Lv{chosen.level}] を削除しますか？\n\n{consequences}")
                ? new List<SongChartData> { chosen }
                : null;
        }

        string difficulties = string.Join("、", ofSong.Select(chart => $"{chart.Difficulty.JapaneseName} Lv{chart.level}"));
        switch (NativeDialogs.AskDelete(title,
            $"「{chosen.title}」を削除しますか？\n読み込んだ難易度: {difficulties}\n\n{consequences}\n\n"
            + $"はい: {ofSong.Count} 難易度すべて削除\nいいえ: {chosen.Difficulty.JapaneseName} だけ削除\nキャンセル: 削除しない"))
        {
            case NativeDialogs.Answer.Yes:
                return ofSong;
            case NativeDialogs.Answer.No:
                return new List<SongChartData> { chosen };
            default:
                return null;
        }
    }

    /// <summary>
    /// Deletes the imported charts among <paramref name="charts"/>, their best scores, and the music and art
    /// that an import brought and no remaining chart uses. The caller reloads the library.
    /// </summary>
    public static void Delete(IReadOnlyList<SongChartData> charts)
    {
        Registry registry = Load();
        HashSet<string> media = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (SongChartData chart in charts)
            {
                if (!Contains(chart.id))
                {
                    continue;
                }

                DeleteChartFile(chart.id);
                registry.charts.RemoveAll(other => Same(other, chart.id));
                media.Add(chart.audio ?? string.Empty);
                media.Add(chart.jacket ?? string.Empty);

                // A build's imported chart can stand in for a bundled one, which comes back with its score.
                if (Resources.Load<TextAsset>($"{ChartLoader.ResourcesFolder}/{chart.id}") == null)
                {
                    ScoreTracker.DeleteBest(chart.id);
                }
            }

            List<SongChartData> remaining = ChartPackage.LibraryCharts();
            foreach (string value in media)
            {
                if (IndexOf(registry.media, value) < 0 || remaining.Any(chart => Same(chart.audio, value) || Same(chart.jacket, value)))
                {
                    continue;
                }

                DeleteMediaFile(value);
                registry.media.RemoveAll(other => Same(other, value));
            }
        }
        finally
        {
            // What was deleted before a failure stays recorded as gone.
            Save(registry);
        }
    }

    private static void DeleteChartFile(string id)
    {
#if UNITY_EDITOR
        Trash($"Assets/Resources/{ChartLoader.ResourcesFolder}/{id}.json");
#else
        File.Delete(ChartPath(id));
#endif
    }

    private static void DeleteMediaFile(string value)
    {
        AudioImport.Forget(value);
        ChartJacket.Forget(value);
#if UNITY_EDITOR
        // The registry only holds media values, so one of the two kinds matches.
        UnityEngine.Object asset = Resources.Load<AudioClip>(value);
        if (asset == null)
        {
            asset = Resources.Load<Texture2D>(value);
        }

        if (asset != null)
        {
            Trash(AssetDatabase.GetAssetPath(asset));
        }
#else
        string path = AudioImport.ResolveFilePath(value);
        if (path != null && File.Exists(path))
        {
            File.Delete(path);
        }
#endif
    }

#if UNITY_EDITOR
    private static void Trash(string assetPath)
    {
        if (!AssetDatabase.MoveAssetToTrash(assetPath))
        {
            throw new IOException($"{assetPath} を削除できませんでした。");
        }
    }
#endif

    private static string ChartPath(string id)
    {
        return Path.Combine(ChartLoader.UserChartsDirectory, id + ".json");
    }

    private static bool Same(string left, string right)
    {
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static int IndexOf(List<string> list, string value)
    {
        return list.FindIndex(other => Same(other, value));
    }

    private static void AddOnce(List<string> list, string value)
    {
        if (!string.IsNullOrEmpty(value) && IndexOf(list, value) < 0)
        {
            list.Add(value);
        }
    }

    private static Registry Load()
    {
        string json = PlayerPrefs.GetString(Key, string.Empty);
        return string.IsNullOrEmpty(json) ? new Registry() : JsonUtility.FromJson<Registry>(json) ?? new Registry();
    }

    private static void Edit(Action<Registry> change)
    {
        Registry registry = Load();
        change(registry);
        Save(registry);
    }

    private static void Save(Registry registry)
    {
        PlayerPrefs.SetString(Key, JsonUtility.ToJson(registry));
        PlayerPrefs.Save();
    }
}
