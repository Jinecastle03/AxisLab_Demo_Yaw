using System;
using System.Collections.Generic;
using UnityEngine;

[ExecuteAlways]
public class SplineRideSectionProfile : MonoBehaviour
{
    public enum RideSection
    {
        None,
        Yaw,
        Roll,
        Pitch,
        Exit
    }

    [Serializable]
    public class SectionRange
    {
        public RideSection section = RideSection.Yaw;
        [Range(0f, 1f)] public float startT;
        [Range(0f, 1f)] public float endT = 0.2f;
    }

    [Serializable]
    public class RollZone
    {
        [Range(0f, 1f)] public float startT = 0.2f;
        [Range(0f, 1f)] public float endT = 0.44f;
        public float totalRollDegrees = 1080f;
        public AnimationCurve easing = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    }

    [Header("Sections")]
    public List<SectionRange> sections = new();

    [Header("Track Orientation")]
    public List<RollZone> rollZones = new();

    public void ApplyRollPitchShowcaseDefaults()
    {
        sections = new List<SectionRange>
        {
            new() { section = RideSection.Yaw, startT = 0f, endT = 0.32f },
            new() { section = RideSection.Roll, startT = 0.32f, endT = 0.60f },
            new() { section = RideSection.Pitch, startT = 0.60f, endT = 0.92f },
            new() { section = RideSection.Exit, startT = 0.92f, endT = 1f }
        };

        rollZones = new List<RollZone>
        {
            new()
            {
                startT = 0.32f,
                endT = 0.60f,
                totalRollDegrees = 1260f,
                easing = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f)
            }
        };
    }

    public RideSection GetSection(float normalizedTime)
    {
        GetSectionProgress(normalizedTime, out RideSection section);
        return section;
    }

    public float GetSectionProgress(float normalizedTime, out RideSection resolvedSection)
    {
        float t = Mathf.Clamp01(normalizedTime);

        for (int i = 0; i < sections.Count; i++)
        {
            SectionRange range = sections[i];
            float start = Mathf.Clamp01(range.startT);
            float end = Mathf.Clamp(range.endT, start, 1f);
            if (t < start || t > end)
                continue;

            resolvedSection = range.section;
            float span = Mathf.Max(0.0001f, end - start);
            return Mathf.InverseLerp(start, end, t);
        }

        resolvedSection = RideSection.None;
        return 0f;
    }

    public float EvaluateTrackRollDegrees(float normalizedTime)
    {
        float t = Mathf.Clamp01(normalizedTime);
        float totalDegrees = 0f;

        for (int i = 0; i < rollZones.Count; i++)
        {
            RollZone zone = rollZones[i];
            float start = Mathf.Clamp01(zone.startT);
            float end = Mathf.Clamp(zone.endT, start, 1f);
            if (t <= start)
                continue;

            float zoneT = end <= start
                ? 1f
                : Mathf.Clamp01((t - start) / (end - start));

            float shaped = zone.easing != null ? zone.easing.Evaluate(zoneT) : zoneT;
            totalDegrees += zone.totalRollDegrees * Mathf.Clamp01(shaped);
        }

        return totalDegrees;
    }

    private void Reset()
    {
        ApplyRollPitchShowcaseDefaults();
    }

    private void OnValidate()
    {
        for (int i = 0; i < sections.Count; i++)
        {
            SectionRange range = sections[i];
            range.startT = Mathf.Clamp01(range.startT);
            range.endT = Mathf.Clamp(range.endT, range.startT, 1f);
        }

        for (int i = 0; i < rollZones.Count; i++)
        {
            RollZone zone = rollZones[i];
            zone.startT = Mathf.Clamp01(zone.startT);
            zone.endT = Mathf.Clamp(zone.endT, zone.startT, 1f);
            if (zone.easing == null)
                zone.easing = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        }
    }
}
