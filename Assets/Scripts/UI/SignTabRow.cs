using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// A row of pill tabs on a sign with a filled ink cursor that glides to the chosen one, a
/// small caption in front and a chevron at each end (lit, like the song select's difficulty
/// row). Used for the genre select's folder grouping and the song select's sort key.
/// The row's rect is as wide as its contents; its children hang off its left edge, so the
/// caller may put the pivot anywhere.
/// </summary>
public sealed class SignTabRow
{
    private const float Pad = 20f;
    private const float Gap = 10f;
    private const float ArrowSpace = 34f;
    private const float CursorSmoothRate = 18f;
    private const float PunchSeconds = 0.28f;

    private sealed class Tab
    {
        public RoundedRectGraphic Frame;
        public Text Label;
        public float X;
        public float Width;
    }

    private readonly List<Tab> tabs = new List<Tab>();
    private RoundedRectGraphic cursor;
    private ChevronGraphic arrowLeft;
    private ChevronGraphic arrowRight;
    private float height;
    private int selected;
    private float cursorX;
    private float cursorWidth;
    private float punchAt = -10f;

    public RectTransform Rect { get; private set; }

    /// <summary>Raised with the tab's index when a tab is clicked.</summary>
    public Action<int> Clicked;

    /// <summary>Raised with -1 / +1 when an end chevron is clicked.</summary>
    public Action<int> Stepped;

    public int Selected => selected;

    public static SignTabRow Create(Transform parent, string name, string caption, string[] names, int fontSize, float height)
    {
        SignTabRow row = new SignTabRow();
        row.Build(parent, name, caption, names, fontSize, height);
        return row;
    }

    private void Build(Transform parent, string name, string caption, string[] names, int fontSize, float rowHeight)
    {
        height = rowHeight;
        Rect = UiKit.CreateRect(parent, name);
        Vector2 left = new Vector2(0f, 0.5f);
        float x = 0f;

        if (!string.IsNullOrEmpty(caption))
        {
            Text captionText = SignKit.CreateText(Rect, "Caption", caption, Mathf.RoundToInt(fontSize * 0.8f), TextAnchor.MiddleLeft, SignKit.InkDim, true);
            float captionWidth = Mathf.Ceil(captionText.preferredWidth);
            UiKit.Place(captionText, left, new Vector2(x, captionText.fontSize * SignKit.CapRaise), new Vector2(captionWidth + 8f, height));
            x += captionWidth + 18f;
        }

        arrowLeft = SignKit.CreateChevron(Rect, "ArrowLeft", SignKit.Ink, 5f);
        PlaceCentred(arrowLeft.rectTransform, x + 8f, new Vector2(15f, 26f));
        arrowLeft.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 180f);
        SignKit.AddRelay(arrowLeft).Clicked = eventData => Stepped?.Invoke(-1);
        x += ArrowSpace;

        for (int index = 0; index < names.Length; index++)
        {
            Tab tab = new Tab();
            tab.Label = SignKit.CreateText(Rect, $"Label_{index}", names[index], fontSize, TextAnchor.MiddleCenter, SignKit.InkSoft, true);
            tab.Width = Pad * 2f + Mathf.Ceil(tab.Label.preferredWidth);
            tab.X = x + tab.Width * 0.5f;
            x += tab.Width + Gap;

            tab.Frame = SignKit.CreateRoundedRect(Rect, $"Tab_{index}", SignKit.InkDim, height * 0.5f, 3f);
            PlaceCentred(tab.Frame.rectTransform, tab.X, new Vector2(tab.Width, height));
            int tabIndex = index;
            SignKit.AddRelay(tab.Frame).Clicked = eventData => Clicked?.Invoke(tabIndex);

            PlaceCentred(tab.Label.rectTransform, tab.X, new Vector2(tab.Width, height));
            tab.Label.rectTransform.anchoredPosition += new Vector2(0f, fontSize * SignKit.CapRaise);
            tabs.Add(tab);
        }

        // Frames at the back, the cursor over them, the labels on top.
        cursor = SignKit.CreateRoundedRect(Rect, "Cursor", SignKit.Ink, height * 0.5f);
        PlaceCentred(cursor.rectTransform, tabs[0].X, new Vector2(tabs[0].Width, height));
        cursor.raycastTarget = false;
        cursor.rectTransform.SetSiblingIndex(tabs[0].Label.rectTransform.GetSiblingIndex());
        foreach (Tab tab in tabs)
        {
            tab.Frame.rectTransform.SetSiblingIndex(0);
        }

        x += ArrowSpace - Gap;
        arrowRight = SignKit.CreateChevron(Rect, "ArrowRight", SignKit.Ink, 5f);
        PlaceCentred(arrowRight.rectTransform, x - 8f, new Vector2(15f, 26f));
        SignKit.AddRelay(arrowRight).Clicked = eventData => Stepped?.Invoke(1);

        Rect.sizeDelta = new Vector2(x, height + 16f);
        Select(0, true);
    }

    private static void PlaceCentred(RectTransform rect, float x, Vector2 size)
    {
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = new Vector2(x, 0f);
    }

    /// <summary>Chooses tab <paramref name="index"/>; <paramref name="snap"/> puts the cursor there at once.</summary>
    public void Select(int index, bool snap)
    {
        index = Mathf.Clamp(index, 0, tabs.Count - 1);
        if (index != selected && !snap)
        {
            punchAt = Time.unscaledTime;
        }

        selected = index;
        if (snap)
        {
            cursorX = tabs[index].X;
            cursorWidth = tabs[index].Width;
            punchAt = -10f;
        }

        Tick();
    }

    /// <summary>Animates the cursor; call every frame.</summary>
    public void Tick()
    {
        Tab target = tabs[selected];
        float follow = 1f - Mathf.Exp(-Time.unscaledDeltaTime * CursorSmoothRate);
        cursorX = Mathf.Lerp(cursorX, target.X, follow);
        cursorWidth = Mathf.Lerp(cursorWidth, target.Width, follow);
        cursor.rectTransform.anchoredPosition = new Vector2(cursorX, 0f);
        cursor.rectTransform.sizeDelta = new Vector2(cursorWidth, height);
        cursor.color = SignKit.Ink;

        float punch = Mathf.Sin(Mathf.Clamp01((Time.unscaledTime - punchAt) / PunchSeconds) * Mathf.PI);
        cursor.rectTransform.localScale = new Vector3(1f + 0.08f * punch, 1f - 0.12f * punch, 1f);

        foreach (Tab tab in tabs)
        {
            float cover = Mathf.Clamp01(1f - Mathf.Abs(cursorX - tab.X) / (tab.Width * 0.6f));
            tab.Label.color = Color.Lerp(SignKit.InkSoft, SignKit.OnInk, cover);
            tab.Frame.color = SignKit.InkDim;
        }

        arrowLeft.color = SignKit.Ink;
        arrowRight.color = SignKit.Ink;
    }
}
