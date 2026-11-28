using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Makes another difficulty of a chart (chart editor, 譜面 > 難易度違いを作る…), one grade step at a time from the
/// source, so the charts made from one source nest: a lower one only takes things away, a higher one only adds.
/// <list type="bullet">
/// <item>Down: the least important buttons go first (chords, then off-beat notes in dense places), lasers keep fewer
///   points, diagonals become straight flicks from Rapid down, and Local has no flick on top of a bar.</item>
/// <item>Up: buttons are added on free spots of the beat grid between the existing notes (on the music's onsets when
///   it was analysed), some as chords, and some of the added ones are flicks. Existing notes and lasers stay.</item>
/// </list>
/// The same input gives the same chart.
/// </summary>
public static class ChartDifficultyMaker
{
    private const double Eps = 1e-4;

    /// <summary>A copy of <paramref name="source"/> at grade <paramref name="difficulty"/>; the source is not touched.</summary>
    /// <param name="strength">1 (little change) – 10 (a lot), per grade step.</param>
    /// <param name="audio">Onset analysis of the song for added notes; null = the beat grid alone.</param>
    public static SongChartData Make(SongChartData source, int difficulty, int level, int strength, ChartAudioAnalysis audio)
    {
        SongChartData chart = JsonUtility.FromJson<SongChartData>(JsonUtility.ToJson(source));
        chart.notes ??= new TapNoteData[0];
        chart.lasers ??= new LaserNoteData[0];
        chart.guides ??= new double[0];
        chart.id = null;

        int target = Mathf.Clamp(difficulty, 0, SongDifficulty.All.Length - 1);
        int from = source.Difficulty.Index;
        float amount = (Mathf.Clamp(strength, 1, 10) - 1) / 9f;
        int direction = Math.Sign(target - from);
        for (int grade = from + direction; direction != 0 && grade != target + direction; grade += direction)
        {
            if (direction < 0)
            {
                Thin(chart, grade, Mathf.Lerp(0.85f, 0.5f, amount));
            }
            else
            {
                Thicken(chart, grade, Mathf.Lerp(0.12f, 0.65f, amount), audio);
            }
        }

        chart.difficulty = target;
        chart.level = Mathf.Clamp(level, 1, 20);
        return chart;
    }

    private static double BeatSeconds(SongChartData chart) => 60d / Math.Max(1f, chart.bpm);

    private static double BeatOf(SongChartData chart, double time) => (time - chart.offset) / BeatSeconds(chart);

    /// <summary>How strong a place in a 4/4 measure is: measure start, half measure, beat, half beat, other.</summary>
    private static double MetricWeight(double beat)
    {
        bool On(double step) => Math.Abs(beat - Math.Round(beat / step) * step) < 0.02d;
        return On(4d) ? 4d : On(2d) ? 3d : On(1d) ? 2d : On(0.5d) ? 1d : 0d;
    }

    // ------------------------------------------------------------------ down

    private static void Thin(SongChartData chart, int grade, float keep)
    {
        List<TapNoteData> notes = chart.notes.OrderBy(note => note.time).ThenBy(note => note.lane).ToList();
        int wanted = notes.Count == 0 ? 0 : Math.Max(1, Mathf.RoundToInt(notes.Count * keep));
        double beatSeconds = BeatSeconds(chart);
        while (notes.Count > wanted)
        {
            int worst = 0;
            double worstScore = double.MaxValue;
            for (int index = 0; index < notes.Count; index++)
            {
                TapNoteData note = notes[index];
                double before = index > 0 ? (note.time - notes[index - 1].time) / beatSeconds : 4d;
                double after = index + 1 < notes.Count ? (notes[index + 1].time - note.time) / beatSeconds : 4d;
                // A note with another at the same time (a chord) goes before a note that stands alone.
                bool chord = before < 0.02d || after < 0.02d;
                // The room around a note counts too, so removals spread out and lonely notes stay.
                double score = chord
                    ? -4d + MetricWeight(BeatOf(chart, note.time)) * 0.5d
                    : MetricWeight(BeatOf(chart, note.time)) + Math.Min(4d, before + after);
                score += note.IsHold ? 1d : 0d;
                if (score < worstScore - Eps)
                {
                    worst = index;
                    worstScore = score;
                }
            }

            notes.RemoveAt(worst);
        }

        if (grade <= 1)
        {
            int diagonal = 0;
            foreach (TapNoteData note in notes)
            {
                if (note.HasDirection && note.direction >= NoteDirection.UpLeft)
                {
                    // Alternately the vertical and the horizontal half of the diagonal.
                    bool vertical = diagonal++ % 2 == 0;
                    bool up = note.direction == NoteDirection.UpLeft || note.direction == NoteDirection.UpRight;
                    bool left = note.direction == NoteDirection.UpLeft || note.direction == NoteDirection.DownLeft;
                    note.direction = vertical
                        ? up ? NoteDirection.Up : NoteDirection.Down
                        : left ? NoteDirection.Left : NoteDirection.Right;
                }
            }
        }

        if (grade <= 0)
        {
            // A bar with a direction is two things at once: keep the bar.
            foreach (TapNoteData note in notes)
            {
                if (note.HasDirection && !note.flickOnly)
                {
                    note.direction = NoteDirection.None;
                    note.stick = null;
                }
            }
        }

        chart.notes = notes.ToArray();
        ThinLasers(chart, grade);
    }

    private static void ThinLasers(SongChartData chart, int grade)
    {
        double minGap = BeatSeconds(chart) * (grade >= 2 ? 0.5d : grade == 1 ? 1d : 2d);
        List<LaserNoteData> lasers = chart.lasers.Where(laser => laser.points != null && laser.points.Length >= 2)
            .OrderBy(laser => laser.StartTime).ToList();
        foreach (LaserNoteData laser in lasers)
        {
            List<LaserPointData> kept = new List<LaserPointData> { laser.points[0] };
            List<LaserPointData> skipped = new List<LaserPointData>();
            for (int index = 1; index < laser.points.Length; index++)
            {
                LaserPointData point = laser.points[index];
                LaserPointData last = kept[kept.Count - 1];
                bool end = index == laser.points.Length - 1;
                if (!end && (point.time - last.time < minGap - Eps || laser.EndTime - point.time < minGap - Eps))
                {
                    skipped.Add(point);
                    continue;
                }

                // A zigzag sampled every other point would stand still: move to the farthest place passed instead.
                if (Distance(point, last) < 0.15f && skipped.Count > 0)
                {
                    LaserPointData far = skipped.OrderByDescending(other => Distance(other, last)).First();
                    if (Distance(far, last) >= 0.15f)
                    {
                        point = new LaserPointData { time = point.time, x = far.x, y = far.y };
                    }
                }

                kept.Add(point);
                skipped.Clear();
            }

            laser.points = kept.ToArray();
        }

        // Local and Rapid follow one stick at a time.
        if (grade <= 1)
        {
            double busyUntil = double.NegativeInfinity;
            lasers.RemoveAll(laser =>
            {
                if (laser.StartTime < busyUntil - Eps)
                {
                    return true;
                }

                busyUntil = laser.EndTime;
                return false;
            });
        }

        chart.lasers = lasers.ToArray();
    }

    private static float Distance(LaserPointData a, LaserPointData b) => Vector2.Distance(new Vector2(a.x, a.y), new Vector2(b.x, b.y));

    // ------------------------------------------------------------------ up

    private struct Slot
    {
        public double Beat;
        public bool Chord;
        public double Score;
    }

    private static void Thicken(SongChartData chart, int grade, float share, ChartAudioAnalysis audio)
    {
        if (chart.notes.Length == 0)
        {
            return;
        }

        System.Random random = new System.Random(1000 + grade);
        double beatSeconds = BeatSeconds(chart);
        List<TapNoteData> notes = chart.notes.OrderBy(note => note.time).ToList();
        int wanted = Math.Max(1, Mathf.RoundToInt(notes.Count * share));
        double step = grade >= 3 ? 0.25d : 0.5d;
        double[] beats = notes.Select(note => BeatOf(chart, note.time)).ToArray();

        // Free grid spots between the first and the last note, and chances for a second button on a strong beat.
        List<Slot> slots = new List<Slot>();
        int next = 0;
        for (double beat = Math.Ceiling(beats[0] / step) * step; beat <= beats[beats.Length - 1] + Eps; beat += step)
        {
            while (next < beats.Length && beats[next] < beat - 0.02d)
            {
                next++;
            }

            bool taken = next < beats.Length && beats[next] <= beat + 0.02d;
            double previous = next > 0 ? beats[next - 1] : beat;
            double following = next < beats.Length ? beats[next] : beat;
            // A rest of two measures or more is a break in the song: leave it.
            if (!taken && following - previous >= 8d - Eps)
            {
                continue;
            }

            double score = MetricWeight(beat) * 0.15d + random.NextDouble() * 0.2d;
            if (audio != null)
            {
                float onset = audio.Onset(chart.offset + beat * beatSeconds - chart.audioOffset, Math.Min(0.06d, step * beatSeconds * 0.45d));
                if (!taken && onset < 0.15f)
                {
                    continue;
                }

                score += onset;
            }

            if (taken)
            {
                if (grade < 1 || MetricWeight(beat) < 2d)
                {
                    continue;
                }

                score -= grade >= 3 ? 0.15d : 0.4d;
            }

            slots.Add(new Slot { Beat = beat, Chord = taken, Score = score });
        }

        int added = 0;
        double[] lastFlick = { double.NegativeInfinity, double.NegativeInfinity };
        foreach (Slot slot in slots.OrderByDescending(item => item.Score))
        {
            if (added >= wanted)
            {
                break;
            }

            double time = Math.Round((chart.offset + slot.Beat * beatSeconds) * 10000d) / 10000d;
            int lane = PickLane(chart, notes, time, random);
            if (lane < 0)
            {
                continue;
            }

            TapNoteData note = new TapNoteData { lane = lane, time = time };
            int stick = lane % 2;
            if (!slot.Chord && grade >= 1 && random.NextDouble() < 0.08d + 0.04d * grade
                && CanFlick(chart, notes, stick, time) && Math.Abs(time - lastFlick[stick]) >= beatSeconds)
            {
                note.direction = (NoteDirection)(1 + random.Next(grade >= 2 ? 8 : 4));
                note.flickOnly = true;
                lastFlick[stick] = time;
            }

            notes.Add(note);
            added++;
        }

        chart.notes = notes.OrderBy(note => note.time).ThenBy(note => note.lane).ToArray();
    }

    /// <summary>
    /// A lane a new button at <paramref name="time"/> can be played in, or -1: the hand is not holding, the lane
    /// is not repeated within half a beat, notes closer than that use the other hand, and a hand takes one button at a time.
    /// </summary>
    private static int PickLane(SongChartData chart, List<TapNoteData> notes, double time, System.Random random)
    {
        double half = BeatSeconds(chart) * 0.5d;
        bool[] hand = { true, true };
        bool[] lane = { true, true, true, true };
        TapNoteData previous = null;
        foreach (TapNoteData note in notes)
        {
            int side = note.lane & 1;
            double gap = Math.Abs(note.time - time);
            if (note.IsHold && time > note.time - half + Eps && time < note.EndTime + half - Eps)
            {
                hand[side] = false;
            }

            if (gap < 0.002d || (gap < half - 0.002d && !note.IsFlickOnly))
            {
                hand[side] = false;
            }

            if (gap < half - 0.002d)
            {
                lane[note.lane & 3] = false;
            }

            if (note.time < time && (previous == null || note.time > previous.time))
            {
                previous = note;
            }
        }

        List<int> free = Enumerable.Range(0, 4).Where(candidate => lane[candidate] && hand[candidate & 1]).ToList();
        if (free.Count == 0)
        {
            return -1;
        }

        // Prefer the hand that did not play last.
        if (previous != null)
        {
            List<int> other = free.Where(candidate => (candidate & 1) != (previous.lane & 1)).ToList();
            if (other.Count > 0)
            {
                free = other;
            }
        }

        return free[random.Next(free.Count)];
    }

    /// <summary>No flick on a stick that is following a laser or flicking within a beat.</summary>
    private static bool CanFlick(SongChartData chart, List<TapNoteData> notes, int stick, double time)
    {
        double beat = BeatSeconds(chart);
        bool laser = chart.lasers.Any(item => item.side == stick && item.points.Length > 1
            && time >= item.StartTime - beat && time <= item.EndTime + beat);
        return !laser && !notes.Any(note => (note.HasDirection || note.IsSpin) && note.GetStickSide(note.lane) == stick
            && Math.Abs(note.time - time) < beat - Eps);
    }
}
