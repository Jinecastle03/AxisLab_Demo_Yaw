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

    [System.Serializable]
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
        Vector3[] controlPoints =
        {
            new(-320f,  8.0f,  -24.0f),
            new(-230f, 14.0f,  -24.0f),
            new(-140f, 23.0f,  -24.0f),
            new( -40f, 36.0f,  -24.0f),
            new(  48f, 48.0f,  -24.0f),
            new( 118f, 55.0f,  -24.0f),
            new( 154f, 55.5f,  -24.0f),
            new( 194f, 34.0f,   -8.0f),
            new( 220f, 15.0f,  -78.0f),
            new( 314f,  8.0f, -176.0f),
            new( 448f,  6.0f, -156.0f),
            new( 548f,  4.2f,  -16.0f),
            new( 492f,  3.1f,  146.0f),
            new( 350f,  2.6f,  194.0f),
            new( 242f,  2.2f,   92.0f),
            new( 254f,  2.0f,  -14.0f),

            new( 388f,  1.9f,   42.0f),
            new( 526f,  1.8f,  -36.0f),
            new( 668f,  1.8f,   48.0f),
            new( 808f,  1.8f,  -16.0f),

            new( 920f,  1.7f,  128.0f),
            new(1074f,  1.6f,  218.0f),
            new(1232f,  1.5f,  112.0f),
            new(1254f,  1.4f,  -52.0f),
            new(1128f,  1.3f, -164.0f),
            new( 956f,  1.3f, -118.0f),
            new( 850f,  1.2f,   16.0f),

            new( 988f,  1.2f,   70.0f),
            new(1170f,  1.2f, -114.0f),
            new(1362f,  1.2f,  162.0f),
            new(1572f,  1.2f,  -88.0f),
            new(1776f,  1.2f,  110.0f)
        };

        BrokenTangentSetup[] brokenTangents =
        {
            new(5, 0.10f, 0.12f),
            new(6, 0.08f, 0.42f),
            new(8, 0.18f, 0.34f),
            new(9, 0.14f, 0.18f),
            new(10, 0.14f, 0.18f),
            new(11, 0.14f, 0.18f),
            new(12, 0.14f, 0.18f),
            new(14, 0.42f, 0.46f),
            new(15, 0.18f, 0.48f),
            new(16, 0.16f, 0.42f),
            new(17, 0.18f, 0.18f),
            new(18, 0.18f, 0.38f),
            new(19, 0.18f, 0.20f),
            new(20, 0.20f, 0.34f),
            new(21, 0.14f, 0.18f),
            new(22, 0.14f, 0.18f),
            new(23, 0.14f, 0.18f),
            new(24, 0.14f, 0.18f),
            new(26, 0.42f, 0.48f),
            new(27, 0.16f, 0.62f),
            new(28, 0.20f, 0.14f),
            new(29, 0.14f, 0.40f),
            new(30, 0.26f, 0.14f),
            new(31, 0.14f, 0.34f)
        };

        ApplyCourse(controlPoints, brokenTangents);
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
