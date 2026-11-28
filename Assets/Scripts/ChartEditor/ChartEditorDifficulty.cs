using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using MetroEd;

/// <summary>
/// 譜面 > 難易度違いを作る…: shows which grades the open song has, and writes the missing ones as new chart
/// files made from the open chart (<see cref="ChartDifficultyMaker"/>). Existing files are never overwritten.
/// </summary>
public sealed partial class ChartEditorScreen
{
    private static readonly string[] DifficultyFileSuffixes = { "local", "rapid", "express", "limited" };

    [NonSerialized] private Dialog difficultyDialog;
    private int difficultyStrength = 5;
    [NonSerialized] private readonly bool[] difficultyMake = new bool[4];
    [NonSerialized] private readonly int[] difficultyLevels = new int[4];
    /// <summary>The open song's other chart of each grade, if there is one.</summary>
    [NonSerialized] private SongChartData[] difficultyExisting = new SongChartData[4];
    [NonSerialized] private string difficultyKey;

    private void OpenDifficultyDialog()
    {
        for (int grade = 0; grade < difficultyMake.Length; grade++)
        {
            difficultyMake[grade] = false;
            difficultyLevels[grade] = Mathf.Clamp(Chart.level + (grade - Chart.Difficulty.Index) * 3, 1, 20);
        }

        difficultyKey = null;
        difficultyDialog.Open = true;
    }

    /// <summary>Changes when the song, its grade or its file does, so the list of existing charts is read again.</summary>
    private string DifficultyKey() => $"{chartPath}\n{Chart.title}\n{Chart.artist}\n{Chart.Genre.Id}\n{Chart.difficulty}";

    private void FindDifficulties()
    {
        difficultyKey = DifficultyKey();
        difficultyExisting = new SongChartData[4];
        foreach (SongChartData other in ChartPackage.LibraryCharts())
        {
            if (!string.Equals(other.id, ChartName, StringComparison.OrdinalIgnoreCase)
                && string.Equals((other.title ?? string.Empty).Trim(), (Chart.title ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
                && string.Equals((other.artist ?? string.Empty).Trim(), (Chart.artist ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
                && other.Genre == Chart.Genre)
            {
                difficultyExisting[other.Difficulty.Index] = other;
            }
        }
    }

    private void DrawDifficultyDialog()
    {
        // Only at layout, so the controls do not change between layout and repaint.
        if (Event.current.type == EventType.Layout && difficultyKey != DifficultyKey())
        {
            FindDifficulties();
        }

        GUIStyle note = new GUIStyle(EditorStyles.wordWrappedMiniLabel);
        GUILayout.Label("開いている譜面をもとに、下の難易度はノーツを減らし、上の難易度は増やした譜面を新しいファイルに作ります。元の譜面と、すでにある譜面は変わりません。", note);
        GUILayout.Space(8f);

        int current = Chart.Difficulty.Index;
        for (int grade = 0; grade < SongDifficulty.All.Length; grade++)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(SongDifficulty.All[grade].Name, GUILayout.Width(110f));
            SongChartData existing = difficultyExisting[grade];
            if (grade == current)
            {
                GUILayout.Label($"この譜面（Lv {Chart.level}）", EditorStyles.miniBoldLabel);
            }
            else if (existing != null)
            {
                GUILayout.Label($"あり: {existing.id}（Lv {existing.level}）", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                string path = Path.Combine(ChartsDirectory, existing.id + ".json");
                using (new EditorGUI.DisabledScope(!File.Exists(path)))
                {
                    if (GUILayout.Button("開く", EditorStyles.miniButton, GUILayout.Width(48f)))
                    {
                        Defer(() =>
                        {
                            if (ConfirmDiscard())
                            {
                                Load(path);
                                OpenDifficultyDialog();
                            }
                        });
                    }
                }
            }
            else
            {
                difficultyMake[grade] = EditorGUILayout.ToggleLeft(grade < current ? "作る（減らす）" : "作る（増やす）", difficultyMake[grade]);
                GUILayout.Label("Lv", GUILayout.Width(20f));
                difficultyLevels[grade] = Mathf.Clamp(EditorGUILayout.IntField(difficultyLevels[grade], GUILayout.Width(40f)), 1, 20);
            }

            GUILayout.EndHorizontal();
        }

        GUILayout.Space(8f);
        difficultyStrength = EditorGUILayout.IntSlider("増減の強さ", difficultyStrength, 1, 10);
        GUILayout.Space(4f);

        bool saved = !string.IsNullOrEmpty(chartPath) && !dirty;
        bool any = Enumerable.Range(0, 4).Any(grade => difficultyMake[grade] && grade != current && difficultyExisting[grade] == null);
        GUILayout.Label(saved ? "作った譜面は下書きです。「開く」で確認して手直ししてください。" : "先にこの譜面を保存してください。", note);
        GUILayout.Space(8f);
        GUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("閉じる", GUILayout.Width(80f)))
        {
            Defer(() => difficultyDialog.Open = false);
        }

        using (new EditorGUI.DisabledScope(!saved || !any))
        {
            if (GUILayout.Button("作成", GUILayout.Width(80f)))
            {
                Defer(CreateDifficulties);
            }
        }

        GUILayout.EndHorizontal();
    }

    private void CreateDifficulties()
    {
        Normalize();
        FindDifficulties();
        GetAudioClip();
        ChartAudioAnalysis analysis = AnalyzeAudio();
        List<string> made = new List<string>();
        try
        {
            Directory.CreateDirectory(ChartsDirectory);
            for (int grade = 0; grade < SongDifficulty.All.Length; grade++)
            {
                if (!difficultyMake[grade] || grade == Chart.Difficulty.Index || difficultyExisting[grade] != null)
                {
                    continue;
                }

                SongChartData chart = ChartDifficultyMaker.Make(Chart, grade, difficultyLevels[grade], difficultyStrength, analysis);
                string path = DifficultyChartPath(grade);
                string id = Path.GetFileNameWithoutExtension(path);
                ImportedCharts.Forget(id);
                File.WriteAllText(path, ChartJsonWriter.Write(chart), new UTF8Encoding(false));
#if UNITY_EDITOR
                UnityEditor.AssetDatabase.ImportAsset("Assets/Resources/Charts/" + Path.GetFileName(path), UnityEditor.ImportAssetOptions.ForceSynchronousImport);
#endif
                difficultyMake[grade] = false;
                made.Add($"{SongDifficulty.All[grade].Name} {chart.notes.Length}ノーツ");
            }
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            Debug.LogError($"Difficulty chart could not be saved: {exception.Message}");
            Notify("保存できませんでした");
        }

        RefreshChartList();
        difficultyKey = null;
        if (made.Count > 0)
        {
            Notify($"作成しました: {string.Join(" / ", made)}（元は {Chart.notes.Length}ノーツ）");
        }
    }

    /// <summary>A free file named after the open one with the grade's name: elevate_local → elevate_express.</summary>
    private string DifficultyChartPath(int grade)
    {
        string name = ChartName;
        foreach (string suffix in DifficultyFileSuffixes)
        {
            if (name.EndsWith("_" + suffix, StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(0, name.Length - suffix.Length - 1);
                break;
            }
        }

        name += "_" + DifficultyFileSuffixes[grade];
        HashSet<string> taken = new HashSet<string>(
            Resources.LoadAll<TextAsset>(ChartLoader.ResourcesFolder).Select(asset => asset.name), StringComparer.OrdinalIgnoreCase);
        string candidate = name;
        for (int number = 2; taken.Contains(candidate) || File.Exists(Path.Combine(ChartsDirectory, candidate + ".json")); number++)
        {
            candidate = name + "_" + number;
        }

        return Path.Combine(ChartsDirectory, candidate + ".json");
    }
}
