using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// A chart's cover art (<c>jacket</c>): a Texture2D under a Resources folder, or in a build, for art that
/// came with an imported chart, a <c>file:</c> value like imported music (see <see cref="AudioImport"/>).
/// </summary>
public static class ChartJacket
{
    private const string Folder = "Jackets";

    // Read from files once: an imported file only changes by being deleted (see Forget).
    private static readonly Dictionary<string, Texture2D> fileArt = new Dictionary<string, Texture2D>();

    /// <summary>Drops the cached art of a value whose file is being deleted: a later file may take the same name.</summary>
    public static void Forget(string jacket)
    {
        fileArt.Remove(jacket ?? string.Empty);
    }

    /// <summary>The art of a chart's <c>jacket</c> value, null when there is none.</summary>
    public static Texture2D Load(string jacket)
    {
        if (string.IsNullOrWhiteSpace(jacket))
        {
            return null;
        }

        if (!AudioImport.IsFileAudio(jacket))
        {
            return Resources.Load<Texture2D>(jacket);
        }

        if (fileArt.TryGetValue(jacket, out Texture2D art) && art != null)
        {
            return art;
        }

        string path = AudioImport.ResolveFilePath(jacket);
        if (path == null || !File.Exists(path))
        {
            return null;
        }

        try
        {
            art = new Texture2D(2, 2, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            if (!art.LoadImage(File.ReadAllBytes(path), true))
            {
                UnityEngine.Object.Destroy(art);
                return null;
            }
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            Debug.LogWarning($"Cover art '{jacket}' could not be read: {exception.Message}");
            return null;
        }

        fileArt[jacket] = art;
        return art;
    }

    /// <summary>Copies an image into the project (editor) or the persistent folder (build) and returns the value for the chart's <c>jacket</c>.</summary>
    public static string Import(string sourcePath)
    {
        if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
        {
            return null;
        }

#if UNITY_EDITOR
        string fileName = AudioImport.CopyUnique(sourcePath, Path.Combine(Application.dataPath, "Resources", Folder), true);
        string assetPath = $"Assets/Resources/{Folder}/{fileName}";
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);

        // The default import rounds the size to powers of two, which would change the art's shape.
        if (AssetImporter.GetAtPath(assetPath) is TextureImporter importer && importer.npotScale != TextureImporterNPOTScale.None)
        {
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.SaveAndReimport();
        }

        return $"{Folder}/{Path.GetFileNameWithoutExtension(fileName)}";
#else
        string fileName = AudioImport.CopyUnique(sourcePath, Path.Combine(Application.persistentDataPath, Folder), false);
        return $"{AudioImport.FilePrefix}{Folder}/{fileName}";
#endif
    }
}
