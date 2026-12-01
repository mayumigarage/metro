using System;
using UnityEngine;

/// <summary>The game's sound effects. Each name is also its file name under Resources/Sfx.</summary>
public enum Sfx
{
    Cursor,
    Confirm,
    Back,
    Deny,
    DoorClose,
    DoorOpen,
    Soon,
    Count,
    Result
}

/// <summary>
/// Plays the menu and transition sounds (SFX VOLUME; the note tick is <see cref="NoteSoundPlayer"/>).
/// An AudioClip at Resources/Sfx/&lt;name&gt; (e.g. Resources/Sfx/Confirm.wav) is used when there is
/// one; otherwise a short tone is made here, so the game is not silent without any files.
/// </summary>
public static class SoundEffects
{
    private const int SampleRate = 44100;
    private const string Folder = "Sfx/";

    private static readonly int Total = Enum.GetValues(typeof(Sfx)).Length;
    private static readonly AudioClip[] clips = new AudioClip[Total];
    private static readonly int[] playedFrame = new int[Total];
    private static AudioSource source;

    public static void Play(Sfx sound)
    {
        int index = (int)sound;
        float volume = GameSettings.SfxVolumePercent / 100f;
        // The same sound asked for twice in a frame (a row and the screen it calls) plays once.
        if (!Application.isPlaying || volume <= 0f || playedFrame[index] == Time.frameCount)
        {
            return;
        }

        playedFrame[index] = Time.frameCount;
        if (source == null)
        {
            GameObject host = new GameObject("SoundEffects");
            UnityEngine.Object.DontDestroyOnLoad(host);
            source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
        }

        if (clips[index] == null)
        {
            AudioClip file = Resources.Load<AudioClip>(Folder + sound);
            clips[index] = file != null ? file : Synthesize(sound);
        }

        source.PlayOneShot(clips[index], volume);
    }

    // ---- Stand-in sounds ------------------------------------------------------------

    private static AudioClip Synthesize(Sfx sound)
    {
        switch (sound)
        {
            case Sfx.Cursor:
                return Create(sound, 0.05f, data => AddTone(data, 0f, 0.05f, 1320f, 0.22f));
            case Sfx.Confirm:
                return Create(sound, 0.2f, data =>
                {
                    AddTone(data, 0f, 0.08f, 880f, 0.3f);
                    AddTone(data, 0.06f, 0.14f, 1318.5f, 0.3f);
                });
            case Sfx.Back:
                return Create(sound, 0.18f, data =>
                {
                    AddTone(data, 0f, 0.08f, 880f, 0.25f);
                    AddTone(data, 0.06f, 0.12f, 587.3f, 0.25f);
                });
            case Sfx.Deny:
                return Create(sound, 0.2f, data =>
                {
                    AddTone(data, 0f, 0.08f, 180f, 0.4f);
                    AddTone(data, 0.1f, 0.1f, 180f, 0.4f);
                });
            case Sfx.DoorClose:
                return Create(sound, 0.55f, data =>
                {
                    AddHiss(data, 0f, 0.36f, 0.14f);
                    // The leaves meeting.
                    AddTone(data, 0.36f, 0.19f, 90f, 0.6f);
                });
            case Sfx.DoorOpen:
                return Create(sound, 0.36f, data => AddHiss(data, 0f, 0.36f, 0.14f));
            case Sfx.Soon:
                return Create(sound, 1.1f, data =>
                {
                    AddTone(data, 0f, 0.6f, 987.8f, 0.28f);
                    AddTone(data, 0.28f, 0.82f, 784f, 0.28f);
                });
            case Sfx.Count:
                return Create(sound, 0.12f, data => AddTone(data, 0f, 0.12f, 660f, 0.35f));
            default:
                return Create(sound, 0.9f, data =>
                {
                    AddTone(data, 0f, 0.25f, 523.3f, 0.25f);
                    AddTone(data, 0.12f, 0.25f, 659.3f, 0.25f);
                    AddTone(data, 0.24f, 0.25f, 784f, 0.25f);
                    AddTone(data, 0.36f, 0.54f, 1046.5f, 0.3f);
                });
        }
    }

    private static AudioClip Create(Sfx sound, float seconds, Action<float[]> fill)
    {
        float[] data = new float[Mathf.CeilToInt(seconds * SampleRate)];
        fill(data);
        AudioClip clip = AudioClip.Create(sound.ToString(), data.Length, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    /// <summary>A sine with a short attack, dying away over its length.</summary>
    private static void AddTone(float[] data, float start, float seconds, float frequency, float gain)
    {
        int first = Mathf.RoundToInt(start * SampleRate);
        int length = Mathf.RoundToInt(seconds * SampleRate);
        for (int i = 0; i < length && first + i < data.Length; i++)
        {
            float time = i / (float)SampleRate;
            float envelope = Mathf.Min(1f, time / 0.004f) * Mathf.Exp(-4f * time / seconds) * Mathf.Min(1f, (seconds - time) / 0.01f);
            data[first + i] += Mathf.Sin(2f * Mathf.PI * frequency * time) * envelope * gain;
        }
    }

    /// <summary>Soft filtered noise that swells and fades, for air and sliding doors.</summary>
    private static void AddHiss(float[] data, float start, float seconds, float gain)
    {
        System.Random random = new System.Random(1);
        int first = Mathf.RoundToInt(start * SampleRate);
        int length = Mathf.RoundToInt(seconds * SampleRate);
        float smooth = 0f;
        for (int i = 0; i < length && first + i < data.Length; i++)
        {
            smooth += ((float)random.NextDouble() * 2f - 1f - smooth) * 0.2f;
            data[first + i] += smooth * Mathf.Sin(Mathf.PI * i / length) * gain * 3f;
        }
    }
}
