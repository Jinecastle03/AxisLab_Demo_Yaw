using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Splines;

#if UNITY_EDITOR
using UnityEditor;
#endif

[ExecuteAlways]
public class SplineRideCoursePreset : MonoBehaviour
{
    public enum CoursePreset
    {
        ThreeActShowcase60s
    }

    [Serializable]
    private struct BrokenTangentSetup
    {
        public int index;
        public float inScale;
        public float outScale;

        public BrokenTangentSetup(int index, float inScale, float outScale)
        {
            this.index = index;
            this.inScale = inScale;
            this.outScale = outScale;
        }
    }

    [Header("References")]
    public SplineContainer splineContainer;

    [Header("Preset")]
    public CoursePreset preset = CoursePreset.ThreeActShowcase60s;
    public bool applyOnValidate;

    [Header("Transform")]
    public Vector3 localOffset;
    [Min(0.1f)] public float horizontalScale = 0.4f;
    [Min(0.1f)] public float verticalScale = 1f;

    [Header("Shape")]
    [Range(0f, 1f)] public float autoSmoothTension = 0.05f;

    private void Reset()
    {
        splineContainer = GetComponent<SplineContainer>();
    }

    private void OnValidate()
    {
        if (applyOnValidate && !Application.isPlaying)
            ApplyPreset();
    }

    [ContextMenu("Apply Preset")]
    public void ApplyPreset()
    {
        if (splineContainer == null)
            splineContainer = GetComponent<SplineContainer>();

        if (splineContainer == null)
        {
            Debug.LogWarning("SplineRideCoursePreset requires a SplineContainer.");
            return;
        }

        switch (preset)
        {
            case CoursePreset.ThreeActShowcase60s:
                ApplyThreeActShowcase60s();
                break;
        }
    }

    private void ApplyThreeActShowcase60s()
    {
        List<Vector3> controlPoints = BuildThreeActShowcasePoints();
        ApplyCourse(controlPoints, Array.Empty<BrokenTangentSetup>());

        SplineRideSectionProfile profile = GetComponent<SplineRideSectionProfile>();
        if (profile != null)
        {
            profile.ApplyRollPitchShowcaseDefaults();

            if (profile.rollZones != null && profile.rollZones.Count > 0)
                profile.rollZones[0].totalRollDegrees = 1080f;
        }

        SplineRideHapticCueController hapticCueController = GetComponent<SplineRideHapticCueController>();
        if (hapticCueController != null)
            hapticCueController.ApplyShowcaseDefaults();
    }

    private List<Vector3> BuildThreeActShowcasePoints()
    {
        List<Vector3> points = new();

        Vector3[] yawEntry =
        {
            new(-320f, 10f, 0f),
            new(-304f, 11f, -14f),
            new(-272f, 12f, -34f)
        };

        const float yawLoopRadius = 42f;
        float[] yawLoopCentersX =
        {
            -224f,
            -76f,
            72f
        };

        Vector3[] yawExit =
        {
            new(136f, 18f, -30f),
            new(216f, 20f, 20f),
            new(304f, 18f, -18f),
            new(382f, 16f, 8f)
        };

        Vector3[] rollSection =
        {
            new(456f, 18f, 18f),
            new(540f, 20f, 34f),
            new(626f, 22f, -24f),
            new(714f, 20f, 20f),
            new(802f, 16f, -18f),
            new(886f, 12f, 10f),
            new(948f, 10f, 0f)
        };

        AppendPoints(points, yawEntry);

        for (int i = 0; i < yawLoopCentersX.Length; i++)
        {
            float baseY = 12f + i * 1.5f;
            Vector3 loopStart = new(yawLoopCentersX[i], baseY, -yawLoopRadius);

            if (i > 0)
            {
                float previousBaseY = 12f + (i - 1) * 1.5f;
                Vector3 previousLoopExit = new(yawLoopCentersX[i - 1], previousBaseY, -yawLoopRadius);
                AddPoint(points, Vector3.Lerp(previousLoopExit, loopStart, 0.5f) + new Vector3(0f, 0.8f, 0f));
            }

            AddPoint(points, loopStart);
            AppendHorizontalYawLoop(points, yawLoopCentersX[i], baseY, 0f, yawLoopRadius, 24);
        }

        AppendPoints(points, yawExit);
        AppendPoints(points, rollSection);

        const float loopBottomY = 10f;
        const float loopWorldRadiusX = 16f;
        const float loopWorldRadiusY = 9.5f;
        const float pitchLoopGapWorld = 4f;
        const int pitchLoopCount = 3;

        float loopRadiusX = loopWorldRadiusX / Mathf.Max(0.001f, horizontalScale);
        float loopRadiusY = loopWorldRadiusY / Mathf.Max(0.001f, verticalScale);
        float pitchLoopSpacingX = (loopWorldRadiusX * 2f + pitchLoopGapWorld) / Mathf.Max(0.001f, horizontalScale);
        const float constantZ = 0f;
        const float firstPitchLoopCenterX = 1038f;

        Vector3[] pitchEntry =
        {
            new(976f, loopBottomY, constantZ),
            new(1012f, loopBottomY, constantZ),
            new(firstPitchLoopCenterX, loopBottomY, constantZ)
        };

        AppendPoints(points, pitchEntry);

        // Keep the pitch element in a strict 2D plane so the track frame does not twist.
        for (int i = 0; i < pitchLoopCount; i++)
        {
            float loopCenterX = firstPitchLoopCenterX + pitchLoopSpacingX * i;
            AppendVerticalLoop(points, loopCenterX, loopBottomY + loopRadiusY, constantZ, loopRadiusX, loopRadiusY, 28);

            if (i >= pitchLoopCount - 1)
                continue;

            float nextLoopCenterX = firstPitchLoopCenterX + pitchLoopSpacingX * (i + 1);
            AddPoint(points, new Vector3(Mathf.Lerp(loopCenterX, nextLoopCenterX, 0.5f), loopBottomY, constantZ));
            AddPoint(points, new Vector3(nextLoopCenterX, loopBottomY, constantZ));
        }

        float finalPitchLoopCenterX = firstPitchLoopCenterX + pitchLoopSpacingX * (pitchLoopCount - 1);

        Vector3[] exitSection =
        {
            new(finalPitchLoopCenterX + 72f, loopBottomY, constantZ),
            new(finalPitchLoopCenterX + 184f, loopBottomY, constantZ),
            new(finalPitchLoopCenterX + 288f, loopBottomY, constantZ),
            new(1688f, loopBottomY, constantZ)
        };

        AppendPoints(points, exitSection);
        return points;
    }

    private void ApplyCourse(IReadOnlyList<Vector3> controlPoints, IReadOnlyList<BrokenTangentSetup> brokenTangents)
    {
        Spline spline = splineContainer.Spline;
        spline.Clear();
        spline.Closed = false;

        for (int i = 0; i < controlPoints.Count; i++)
        {
            float3 localPoint = ToScaledPoint(controlPoints[i]);
            spline.Add(new BezierKnot(localPoint), TangentMode.AutoSmooth, autoSmoothTension);
        }

        for (int i = 0; i < spline.Count; i++)
            spline.SetAutoSmoothTension(i, autoSmoothTension);

        foreach (BrokenTangentSetup setup in brokenTangents)
            ApplyBrokenTangents(spline, setup);

#if UNITY_EDITOR
        EditorUtility.SetDirty(splineContainer);
#endif
    }

    private static void AppendPoints(List<Vector3> destination, IReadOnlyList<Vector3> source)
    {
        for (int i = 0; i < source.Count; i++)
            AddPoint(destination, source[i]);
    }

    private static void AppendHorizontalYawLoop(
        List<Vector3> destination,
        float centerX,
        float baseY,
        float centerZ,
        float radius,
        int steps)
    {
        int sampleCount = Mathf.Max(10, steps);

        for (int i = 1; i <= sampleCount; i++)
        {
            float t = i / (float)sampleCount;
            float angle = Mathf.Lerp(-90f, 270f, t) * Mathf.Deg2Rad;

            Vector3 point = new(
                centerX + Mathf.Cos(angle) * radius,
                baseY,
                centerZ + Mathf.Sin(angle) * radius);

            AddPoint(destination, point);
        }
    }

    private static void AppendVerticalLoop(
        List<Vector3> destination,
        float centerX,
        float centerY,
        float z,
        float radiusX,
        float radiusY,
        int steps)
    {
        int sampleCount = Mathf.Max(8, steps);

        for (int i = 1; i <= sampleCount; i++)
        {
            float t = i / (float)sampleCount;
            float angle = Mathf.Lerp(-90f, 270f, t) * Mathf.Deg2Rad;

            Vector3 point = new(
                centerX + Mathf.Cos(angle) * radiusX,
                centerY + Mathf.Sin(angle) * radiusY,
                z);

            AddPoint(destination, point);
        }
    }

    private static void AddPoint(List<Vector3> destination, Vector3 point)
    {
        if (destination.Count > 0 && Vector3.Distance(destination[^1], point) < 0.01f)
            return;

        destination.Add(point);
    }

    private float3 ToScaledPoint(Vector3 point)
    {
        return new float3(
            point.x * horizontalScale + localOffset.x,
            point.y * verticalScale + localOffset.y,
            point.z * horizontalScale + localOffset.z);
    }

    private static void ApplyBrokenTangents(Spline spline, BrokenTangentSetup setup)
    {
        if (setup.index <= 0 || setup.index >= spline.Count - 1)
            return;

        float3 previous = spline[setup.index - 1].Position;
        float3 current = spline[setup.index].Position;
        float3 next = spline[setup.index + 1].Position;

        BezierKnot knot = spline[setup.index];
        knot.TangentIn = (previous - current) * setup.inScale;
        knot.TangentOut = (next - current) * setup.outScale;
        spline[setup.index] = knot;
        spline.SetTangentMode(setup.index, TangentMode.Broken);
    }
}
