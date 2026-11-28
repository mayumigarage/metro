using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// The song's "thumbnail": loops a short stretch of its music while it is in view on the song
/// select (and the selected-song sign), and for the chart editor's audition. Ask for it every
/// frame with <see cref="Request"/>; a different stretch fades the old one out, waits a moment
/// (so scrolling past songs stays quiet) and fades the new one in.
/// </summary>
public sealed class SongPreviewPlayer : MonoBehaviour
{
    /// <summary>Length of a preview whose chart does not set one.</summary>
    public const double DefaultDurationSeconds = 15d;

    // Where an unset preview starts, as a share of the clip.
    private const double AutoStartShare = 0.3d;
    private const float FadeInSeconds = 0.4f;
    private const float FadeOutSeconds = 0.2f;
    private const float LoopFadeSeconds = 1f;

    private struct Stretch : IEquatable<Stretch>
    {
        public string Audio;
        /// <summary>Seconds into the clip; negative = chosen from the clip's length.</summary>
        public double Start;
        public double Duration;

        public bool Equals(Stretch other)
        {
            return Audio == other.Audio && Math.Abs(Start - other.Start) < 0.0001d && Math.Abs(Duration - other.Duration) < 0.0001d;
        }
    }

    private AudioSource source;
    private Stretch wanted;
    private Stretch current;
    private float wantedAt;
    private float delay;
    private float volume = 1f;
    private float switchFade = 1f;
    private AudioClip clip;
    private Coroutine loading;

    /// <summary>Seconds into the clip where a preview of <paramref name="chart"/> begins, negative when the chart leaves it open.</summary>
    public static double GetClipStart(SongChartData chart)
    {
        return chart.previewStart > 0d ? Math.Max(0d, chart.previewStart - chart.audioOffset) : -1d;
    }

    /// <summary>Where an unset preview begins in a clip of <paramref name="clipLength"/> seconds.</summary>
    public static double GetAutoClipStart(double clipLength)
    {
        return Math.Max(0d, Math.Min(clipLength * AutoStartShare, clipLength - DefaultDurationSeconds));
    }

    /// <summary>
    /// Keeps the preview of <paramref name="chart"/> playing (null or a chart without music = silence).
    /// A new one starts <paramref name="startDelay"/> seconds after it was first asked for.
    /// </summary>
    public void Request(SongChartData chart, float musicVolume, float startDelay)
    {
        Stretch stretch = default;
        if (chart != null && !string.IsNullOrWhiteSpace(chart.audio))
        {
            stretch.Audio = chart.audio;
            stretch.Start = GetClipStart(chart);
            stretch.Duration = chart.previewDuration > 0d ? chart.previewDuration : DefaultDurationSeconds;
        }

        volume = Mathf.Clamp01(musicVolume);
        delay = startDelay;
        if (!stretch.Equals(wanted))
        {
            wanted = stretch;
            wantedAt = Time.unscaledTime;
        }
    }

    /// <summary>Stops at once, without a fade.</summary>
    public void Silence()
    {
        wanted = default;
        Drop();
    }

    private void Awake()
    {
        GameObject host = new GameObject("SongPreview");
        host.transform.SetParent(transform, false);
        source = host.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
    }

    private void Update()
    {
        if (!wanted.Equals(current))
        {
            switchFade -= Time.unscaledDeltaTime / FadeOutSeconds;
            if (switchFade > 0f && source.isPlaying)
            {
                source.volume = volume * switchFade * Envelope();
                return;
            }

            Drop();
            if (wanted.Audio != null && Time.unscaledTime >= wantedAt + delay)
            {
                current = wanted;
                loading = StartCoroutine(Load(current.Audio));
            }

            return;
        }

        // Asked for again while it was fading out.
        switchFade = Mathf.Min(1f, switchFade + Time.unscaledDeltaTime / FadeOutSeconds);
        if (clip == null)
        {
            return;
        }

        double start = ClipStart();
        if (!source.isPlaying || source.time >= ClipEnd() - 0.02d)
        {
            source.Stop();
            source.clip = clip;
            source.volume = 0f;
            source.time = (float)start;
            source.Play();
            return;
        }

        source.volume = volume * switchFade * Envelope();
    }

    private double ClipStart()
    {
        double start = current.Start < 0d ? GetAutoClipStart(clip.length) : current.Start;
        return start < clip.length - 0.1d ? start : 0d;
    }

    private double ClipEnd()
    {
        return Math.Min(clip.length, ClipStart() + current.Duration);
    }

    /// <summary>Fade in at the head of the stretch and out at its tail, so the loop does not click.</summary>
    private float Envelope()
    {
        if (clip == null)
        {
            return 0f;
        }

        float head = (float)(source.time - ClipStart()) / FadeInSeconds;
        float tail = (float)(ClipEnd() - source.time) / LoopFadeSeconds;
        return Mathf.Clamp01(Mathf.Min(head, tail));
    }

    private void Drop()
    {
        if (loading != null)
        {
            StopCoroutine(loading);
            loading = null;
        }

        if (source != null)
        {
            source.Stop();
            source.clip = null;
        }

        clip = null;
        current = default;
        switchFade = 1f;
    }

    private IEnumerator Load(string audio)
    {
        if (!AudioImport.IsFileAudio(audio))
        {
            ResourceRequest request = Resources.LoadAsync<AudioClip>(audio);
            yield return request;
            clip = request.asset as AudioClip;
        }
        else if (AudioImport.GetClip(audio) != null)
        {
            clip = AudioImport.GetClip(audio);
        }
        else
        {
            // Music imported in a build is a file.
            yield return AudioImport.LoadFile(audio, (loaded, error) =>
            {
                if (loaded != null)
                {
                    AudioImport.SetFileClip(audio, loaded);
                    clip = loaded;
                }
                else
                {
                    Debug.LogWarning(error, this);
                }
            });
        }

        loading = null;
    }
}
