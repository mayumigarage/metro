using TMPro;
using UnityEngine;

/// <summary>
/// What differs in the browser build (unityroom, WebGL). It is the same project: these are
/// decided at run time, so the Editor and the Windows build behave as before.
/// </summary>
public static class PlatformSupport
{
    /// <summary>The font bundled for the browser, which has no OS fonts to borrow (OFL).</summary>
    private const string WebFontPath = "Fonts/BIZUDPGothic-Regular";

    private static Font webFont;
    private static TMP_FontAsset webTmpFont;

    public static bool IsWeb => Application.platform == RuntimePlatform.WebGLPlayer;

    /// <summary>The chart editor and chart import: both need the OS's file dialogs.</summary>
    public static bool ChartAuthoring => !IsWeb;

    /// <summary>A page cannot close itself.</summary>
    public static bool CanQuit => !IsWeb;

    /// <summary>The bundled font in the browser; null elsewhere (use the OS fonts).</summary>
    public static Font WebFont
    {
        get
        {
            if (!IsWeb)
            {
                return null;
            }

            if (webFont == null)
            {
                webFont = Resources.Load<Font>(WebFontPath);
                if (webFont == null)
                {
                    Debug.LogError($"Font 'Resources/{WebFontPath}' is missing: Japanese text will not show in the browser.");
                }
            }

            return webFont;
        }
    }

    /// <summary>
    /// In the browser, moves the TextMeshPro lettering under <paramref name="root"/> (whose
    /// fonts are borrowed from the OS) to the bundled font, keeping each text's glow and face colour.
    /// </summary>
    public static void UseWebFont(GameObject root)
    {
        Font font = WebFont;
        if (font == null)
        {
            return;
        }

        if (webTmpFont == null)
        {
            webTmpFont = TMP_FontAsset.CreateFontAsset(font);
        }

        foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
        {
            Material preset = text.fontSharedMaterial;
            text.font = webTmpFont;
            if (preset == null)
            {
                continue;
            }

            // The preset's look on the new font's atlas.
            Material atlas = webTmpFont.material;
            Material material = new Material(preset);
            material.SetTexture(ShaderUtilities.ID_MainTex, atlas.GetTexture(ShaderUtilities.ID_MainTex));
            material.SetFloat(ShaderUtilities.ID_TextureWidth, atlas.GetFloat(ShaderUtilities.ID_TextureWidth));
            material.SetFloat(ShaderUtilities.ID_TextureHeight, atlas.GetFloat(ShaderUtilities.ID_TextureHeight));
            material.SetFloat(ShaderUtilities.ID_GradientScale, atlas.GetFloat(ShaderUtilities.ID_GradientScale));
            text.fontSharedMaterial = material;
        }
    }
}
