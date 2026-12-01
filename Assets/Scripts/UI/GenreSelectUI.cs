using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Genre (folder) select, laid out like a transfer sign: a full-screen board with the
/// station name "Genre" and a row of line badges, each with its English name below
/// (this screen is English only). A badge's number is how many songs (stations) the genre has. Left /
/// right choose, confirm rides the chosen line into the song select. The row of tabs under the
/// heading (Q / E, LB / RB, or a click) picks how the library is sorted into folders: genre,
/// date added, artist or title initial, or all songs in one (<see cref="SongLibraryOrder"/>).
/// </summary>
public sealed class GenreSelectUI : MonoBehaviour
{
    private static string Footer => "← →  選択        Q / E  分け方        ENTER / A  決定        ESC / B  タイトルへ"
        + (PlatformSupport.ChartAuthoring ? "        I  読み込み" : string.Empty);
    private const float BadgeDiameter = 250f;
    private const float BadgeSpacing = 380f;
    private const float RowWidth = 1680f;
    private const float BadgeY = -130f;
    private const float TitleY = 290f;
    private const float GroupingRowY = 132f;
    private const float SelectedScale = 1.12f;
    private const float IntroSeconds = 0.45f;

    private sealed class Folder
    {
        public SongGenre Genre;
        public LineBadge Badge;
        public Text Name;
        public float X;
        public int SongCount;
        public float Scale = 1f;
        public float ShakeUntil;
    }

    private readonly List<Folder> folders = new List<Folder>();
    private GameFlow flow;
    private ChartLoader charts;
    private RectTransform root;
    private Text title;
    private SignTabRow groupingRow;
    private SongGrouping builtGrouping = (SongGrouping)(-1);
    private float spacing = BadgeSpacing;
    private float foldersBuiltAt;
    private Text message;
    private int selected;
    private float shownAt;
    private float messageUntil;
    private bool importRequested;
    private int ignoreInputUntilFrame;

    public CanvasGroup Group { get; private set; }
    public SongGenre Selected => folders[selected].Genre;

    /// <summary>The selected folder's badge (where the flight into the song select starts).</summary>
    public LineBadge SelectedBadge => folders[selected].Badge;

    public void Build(GameFlow gameFlow, ChartLoader chartLoader)
    {
        flow = gameFlow;
        charts = chartLoader;
        root = (RectTransform)transform;
        Group = gameObject.AddComponent<CanvasGroup>();
        Vector2 centre = new Vector2(0.5f, 0.5f);

        RoundedRectGraphic face = SignKit.CreateBoard(root, "Board", 26f, 10f);
        face.raycastTarget = true;

        title = SignKit.CreateText(root, "Title", "ジャンル", 140, TextAnchor.MiddleCenter, SignKit.Ink, true);
        UiKit.Place(title, centre, new Vector2(0f, TitleY), new Vector2(1400f, 190f));

        // How the library is sorted into folders.
        groupingRow = SignTabRow.Create(root, "Grouping", "分け方", SongLibraryOrder.GroupingNames, 26, 50f);
        groupingRow.Rect.anchorMin = centre;
        groupingRow.Rect.anchorMax = centre;
        groupingRow.Rect.pivot = centre;
        groupingRow.Rect.anchoredPosition = new Vector2(0f, GroupingRowY);
        groupingRow.Clicked = index =>
        {
            if (CanAct)
            {
                SetGrouping((SongGrouping)index);
            }
        };
        groupingRow.Stepped = StepGrouping;

        // Station code box in the corner, like the exit numbers on the sign.
        RoundedRectGraphic codeBox = SignKit.CreateRoundedRect(root, "CodeBox", SignKit.Ink, 12f, 6f);
        UiKit.Place(codeBox, new Vector2(1f, 1f), new Vector2(-64f, -58f), new Vector2(156f, 96f));
        Text code = SignKit.CreateText(codeBox.rectTransform, "Code", "M01", 54, TextAnchor.MiddleCenter, SignKit.Ink, true);
        UiKit.Stretch(code);
        code.rectTransform.anchoredPosition = new Vector2(0f, 54 * SignKit.CapRaise);

        message = SignKit.CreateText(root, "Message", string.Empty, 30, TextAnchor.MiddleCenter, SignKit.MetroRed, true);
        UiKit.Place(message, centre, new Vector2(0f, -430f), new Vector2(1400f, 44f));

        Text footer = SignKit.CreateText(root, "Footer", Footer, 24, TextAnchor.MiddleCenter, SignKit.InkDim, true);
        UiKit.Place(footer, new Vector2(0.5f, 0f), new Vector2(0f, 60f), new Vector2(1600f, 34f));

        if (PlatformSupport.ChartAuthoring)
        {
            BuildImportButton(root);
        }
    }

    /// <summary>The "+ IMPORT" plate in the bottom right corner: add another player's chart.</summary>
    private void BuildImportButton(RectTransform root)
    {
        RectTransform button = UiKit.CreateRect(root, "Import");
        UiKit.Place(button, new Vector2(1f, 0f), new Vector2(-64f, 52f), new Vector2(210f, 72f));

        RoundedRectGraphic plate = SignKit.CreateRoundedRect(button, "Plate", SignKit.Face, 12f);
        UiKit.Stretch(plate);
        RoundedRectGraphic border = SignKit.CreateRoundedRect(button, "Border", SignKit.Ink, 12f, 5f);
        UiKit.Stretch(border);
        SignKit.AddRelay(plate).Clicked = eventData =>
        {
            if (eventData.button == UnityEngine.EventSystems.PointerEventData.InputButton.Left)
            {
                // Opened from Update: the file dialog blocks, and must not do so inside the click event.
                importRequested = true;
            }
        };

        Text label = SignKit.CreateText(button, "Label", "+ 読み込む", 34, TextAnchor.MiddleCenter, SignKit.Ink, true);
        UiKit.Stretch(label);
        label.rectTransform.anchoredPosition = new Vector2(0f, 34 * SignKit.CapRaise);
    }

    public void Show(SongGenre genre)
    {
        gameObject.SetActive(true);
        Group.alpha = 1f;
        shownAt = Time.unscaledTime;
        messageUntil = 0f;
        BuildFolders(true);
        int index = folders.FindIndex(folder => folder.Genre == genre);
        selected = index >= 0 ? index : Mathf.Clamp(selected, 0, folders.Count - 1);
        RefreshCounts();
        if (index < 0)
        {
            SelectFirstWithSongs();
        }
    }

    private bool CanAct => !flow.IsBusy && flow.CurrentState == GameFlow.State.GenreSelect;

    /// <summary>Makes a badge and a name for every folder of the current grouping (again, when it changed).</summary>
    private void BuildFolders(bool snapRow)
    {
        SongGrouping grouping = SongLibraryOrder.Grouping;
        groupingRow.Select((int)grouping, snapRow);
        title.text = SongLibraryOrder.GroupingTitles[(int)grouping];
        if (grouping == builtGrouping)
        {
            return;
        }

        builtGrouping = grouping;
        foreach (Folder old in folders)
        {
            Destroy(old.Badge.gameObject);
            Destroy(old.Name.gameObject);
        }

        folders.Clear();
        foldersBuiltAt = Time.unscaledTime;
        SongGenre[] genres = SongLibraryOrder.Folders(grouping);

        // Up to four folders keep the full size; more are packed into the same width.
        spacing = Mathf.Min(BadgeSpacing, RowWidth / Mathf.Max(1, genres.Length));
        float size = spacing / BadgeSpacing;
        Vector2 centre = new Vector2(0.5f, 0.5f);
        int insertAt = message.rectTransform.GetSiblingIndex();
        for (int index = 0; index < genres.Length; index++)
        {
            SongGenre genre = genres[index];
            Folder folder = new Folder { Genre = genre, X = (index - (genres.Length - 1) * 0.5f) * spacing };

            folder.Badge = LineBadge.Create(root, $"Badge_{genre.Id}", genre.Color, BadgeDiameter * size);
            folder.Badge.Rect.anchoredPosition = new Vector2(folder.X, BadgeY);
            folder.Badge.Rect.SetSiblingIndex(insertAt++);
            int folderIndex = index;
            UiPointerRelay relay = SignKit.AddRelay(folder.Badge.Face);
            relay.Entered = () =>
            {
                if (!flow.IsBusy)
                {
                    Select(folderIndex);
                }
            };
            relay.Clicked = eventData =>
            {
                if (!flow.IsBusy)
                {
                    Select(folderIndex);
                    Decide();
                }
            };

            int nameSize = Mathf.RoundToInt(54f * Mathf.Lerp(1f, size, 0.7f));
            folder.Name = SignKit.CreateText(root, $"Name_{genre.Id}", genre.ShortName, nameSize, TextAnchor.MiddleCenter, SignKit.Ink, true);
            UiKit.Place(folder.Name, centre, new Vector2(folder.X, BadgeY - BadgeDiameter * 0.5f * size - 85f), new Vector2(spacing, 70f));
            folder.Name.rectTransform.SetSiblingIndex(insertAt++);
            folders.Add(folder);
        }
    }

    private void SelectFirstWithSongs()
    {
        int first = folders.FindIndex(folder => folder.SongCount > 0);
        selected = first >= 0 ? first : 0;
    }

    private void StepGrouping(int direction)
    {
        if (!CanAct)
        {
            return;
        }

        int count = SongLibraryOrder.GroupingNames.Length;
        SetGrouping((SongGrouping)(((int)SongLibraryOrder.Grouping + direction + count) % count));
    }

    /// <summary>Sorts the library into the folders of <paramref name="grouping"/>; the first folder with songs is chosen.</summary>
    private void SetGrouping(SongGrouping grouping)
    {
        if (grouping == SongLibraryOrder.Grouping)
        {
            return;
        }

        SoundEffects.Play(Sfx.Cursor);
        SongLibraryOrder.Grouping = grouping;
        messageUntil = 0f;
        BuildFolders(false);
        RefreshCounts();
        SelectFirstWithSongs();
    }

    private void RefreshCounts()
    {
        foreach (Folder folder in folders)
        {
            folder.SongCount = charts.GetSongCount(folder.Genre);
            bool empty = folder.SongCount == 0;
            folder.Badge.SetCode(folder.Genre.Letter, SongGenre.FormatStation(folder.SongCount));
            folder.Badge.SetLineColor(empty ? SignKit.Disabled : folder.Genre.Color);
            folder.Badge.SetTextColor(empty ? SignKit.InkDim : SignKit.Ink);
            folder.Name.color = empty ? SignKit.InkDim : SignKit.Ink;
            folder.Scale = 1f;
        }
    }

    public void Hide()
    {
        gameObject.SetActive(false);
    }

    private void Update()
    {
        float now = Time.unscaledTime;
        float age = now - shownAt;
        float popAge = now - Mathf.Max(shownAt, foldersBuiltAt);
        message.enabled = now < messageUntil;
        groupingRow.Tick();

        for (int index = 0; index < folders.Count; index++)
        {
            Folder folder = folders[index];
            bool isSelected = index == selected;
            folder.Scale = Mathf.Lerp(folder.Scale, isSelected ? SelectedScale : 1f, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 18f));

            // The badges pop in one after another.
            float pop = Ease.OutBack((popAge - index * 0.06f) / IntroSeconds);
            float shake = now < folder.ShakeUntil ? Mathf.Sin(now * 60f) * 10f * (folder.ShakeUntil - now) / 0.35f : 0f;
            folder.Badge.Rect.anchoredPosition = new Vector2(folder.X + shake, BadgeY);
            folder.Badge.Rect.localScale = Vector3.one * folder.Scale * Mathf.Lerp(0.6f, 1f, pop);
            folder.Badge.Group.alpha = Mathf.Clamp01(pop * 2f);

            float pulse = 0.5f + 0.5f * Mathf.Sin(now * 4f);
            folder.Badge.SetHalo(isSelected && folder.SongCount > 0 ? 0.35f + 0.35f * pulse : 0f);
        }

        if (flow.IsBusy || age < 0.15f || flow.CurrentState != GameFlow.State.GenreSelect)
        {
            importRequested = false;
            return;
        }

        // The key that closed the import's dialogs must not act on the screen too.
        if (Time.frameCount < ignoreInputUntilFrame)
        {
            return;
        }

        if (PlatformSupport.ChartAuthoring && (importRequested || (Keyboard.current != null && Keyboard.current.iKey.wasPressedThisFrame)))
        {
            importRequested = false;
            flow.ImportCharts();
            ignoreInputUntilFrame = Time.frameCount + 3;
            return;
        }

        if (MenuInput.PagePrevious)
        {
            StepGrouping(-1);
        }

        if (MenuInput.PageNext)
        {
            StepGrouping(1);
        }

        if (MenuInput.Left)
        {
            Select((selected + folders.Count - 1) % folders.Count);
        }

        if (MenuInput.Right)
        {
            Select((selected + 1) % folders.Count);
        }

        if (MenuInput.Confirm)
        {
            MenuInput.Consume();
            Decide();
        }
        else if (MenuInput.Cancel)
        {
            MenuInput.Consume();
            flow.BackToTitle();
        }
    }

    private void Select(int index)
    {
        index = Mathf.Clamp(index, 0, folders.Count - 1);
        if (index != selected)
        {
            SoundEffects.Play(Sfx.Cursor);
        }

        selected = index;
    }

    private void Decide()
    {
        Folder folder = folders[selected];
        if (folder.SongCount == 0)
        {
            SoundEffects.Play(Sfx.Deny);
            folder.ShakeUntil = Time.unscaledTime + 0.35f;
            message.text = SongLibraryOrder.Grouping == SongGrouping.Genre
                ? $"「{folder.Genre.ShortName}」の曲はまだありません（譜面に \"genre\": \"{folder.Genre.Id}\" を指定）"
                : $"「{folder.Genre.ShortName}」の曲はありません";
            messageUntil = Time.unscaledTime + 2.2f;
            return;
        }

        flow.OpenGenre(folder.Genre);
    }
}
