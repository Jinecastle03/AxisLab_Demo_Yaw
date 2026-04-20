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
        List<Vector3> controlPoints = BuildThreeActShowcasePoints();
        ApplyCourse(controlPoints, Array.Empty<BrokenTangentSetup>());

        SplineRideSectionProfile profile = GetComponent<SplineRideSectionProfile>();
        if (profile != null)
        {
            profile.ApplyRollPitchShowcaseDefaults();
            
            // 트랙 뒤집힘 방지용 (정확히 3바퀴 세팅 유지)
            if (profile.rollZones != null && profile.rollZones.Count > 0)
            {
                profile.rollZones[0].totalRollDegrees = 1130f;
            }
        }
    }

    private List<Vector3> BuildThreeActShowcasePoints()
    {
        List<Vector3> points = new();

        Vector3[] yawEntry =
        {
            new(-320f, 10f, 0f),
            new(-308f, 11f, -2f),
            new(-294f, 12f, 4f)
        };

        const float yawLoopRadiusX = 30f;
        const float yawLoopRadiusZ = 48f;
        const float yawLoopGapX = 56f;
        const float yawLoopRiseY = 4f;
        float[] yawLoopCentersX =
        {
            -238f,
            -106f,
            26f
        };

        Vector3[] yawExit =
        {
            new(112f, 18f, -10f),
            new(198f, 20f, 18f),
            new(292f, 18f, -16f),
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
            new(948f, 10f, 0f) // Yaw, Roll 구간이 Z=0에서 깔끔하게 끝납니다.
        };

        AppendPoints(points, yawEntry);

        for (int i = 0; i < yawLoopCentersX.Length; i++)
        {
            float baseY = 12f + i * 1.6f;
            float entryX = yawLoopCentersX[i] - yawLoopRadiusX - yawLoopGapX * 0.5f;

            if (i > 0)
            {
                float previousExitX = yawLoopCentersX[i - 1] - yawLoopRadiusX + yawLoopGapX * 0.5f;
                AddPoint(points, new Vector3(Mathf.Lerp(previousExitX, entryX, 0.45f), baseY + 1.2f, 0f));
            }

            AddPoint(points, new Vector3(entryX, baseY, 0f));
            AppendHorizontalYawLoop(
                points,
                yawLoopCentersX[i],
                baseY,
                0f,
                yawLoopRadiusX,
                yawLoopRadiusZ,
                18,
                yawLoopGapX,
                yawLoopRiseY);
        }

        AppendPoints(points, yawExit);
        AppendPoints(points, rollSection);

        const float loopBottomY = 10f;
        const float loopWorldRadiusX = 6.5f;
        const float loopWorldRadiusY = 2.2f;
        const float loopWorldGap = 1.5f;
        
        float loopRadiusX = loopWorldRadiusX / Mathf.Max(0.001f, horizontalScale);
        float loopRadiusY = loopWorldRadiusY / Mathf.Max(0.001f, verticalScale);
        float loopSpacingX = (loopWorldRadiusX * 2f + loopWorldGap) / Mathf.Max(0.001f, horizontalScale);
        
        // [핵심 변경] Z축으로 비틀지 않고, 진입/진출 시 X축을 벌려주어(Teardrop 모양) 겹침을 방지합니다.
        const float loopGapX = 4.5f; 
        
        float[] loopCentersX =
        {
            994f,
            994f + loopSpacingX,
            994f + loopSpacingX * 2f,
            994f + loopSpacingX * 3f,
            994f + loopSpacingX * 4f,
            994f + loopSpacingX * 5f
        };

        // Z값을 완전히 고정합니다 (순수 2D 평면 보장 -> Twist 현상 0%)
        float constantZ = 0f;

        for (int i = 0; i < loopCentersX.Length; i++)
        {
            float entryX = loopCentersX[i] - loopGapX * 0.5f;

            if (i == 0)
            {
                AddPoint(points, new Vector3(Mathf.Lerp(948f, entryX, 0.4f), loopBottomY, constantZ));
                AddPoint(points, new Vector3(Mathf.Lerp(948f, entryX, 0.8f), loopBottomY, constantZ));
                AddPoint(points, new Vector3(entryX, loopBottomY, constantZ));
            }
            else
            {
                float prevExitX = loopCentersX[i - 1] + loopGapX * 0.5f;
                float connectorX = Mathf.Lerp(prevExitX, entryX, 0.5f);
                AddPoint(points, new Vector3(connectorX, loopBottomY + 0.1f, constantZ));
                AddPoint(points, new Vector3(entryX, loopBottomY, constantZ));
            }

            // X축 드리프트가 적용된 완벽한 2D 수직 루프 생성
            AppendVerticalLoop(points, loopCentersX[i], loopBottomY + loopRadiusY, constantZ, loopRadiusX, loopRadiusY, 20, loopGapX);
        }

        Vector3[] exitSection =
        {
            new(1208f, 12f, constantZ),         
            new(1300f, 16f, constantZ - 10f),   
            new(1414f, 18f, 36f),
            new(1544f, 14f, -18f),
            new(1688f, 10f, 0f)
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

    // [핵심 변경] Z축 이동을 제거하고, 대신 열린 간격(openGapX)만큼 X축으로 부드럽게 밀어줍니다.
    private static void AppendHorizontalYawLoop(
        List<Vector3> destination,
        float centerX,
        float baseY,
        float centerZ,
        float radiusX,
        float radiusZ,
        int steps,
        float openGapX,
        float riseY)
    {
        int sampleCount = Mathf.Max(10, steps);

        for (int i = 1; i <= sampleCount; i++)
        {
            float t = i / (float)sampleCount;
            float angle = Mathf.Lerp(180f, -180f, t) * Mathf.Deg2Rad;
            float driftX = Mathf.Lerp(-openGapX * 0.5f, openGapX * 0.5f, t);

            Vector3 point = new(
                centerX + driftX + Mathf.Cos(angle) * radiusX,
                baseY + riseY * t,
                centerZ + Mathf.Sin(angle) * radiusZ);

            AddPoint(destination, point);
        }
    }

    private static void AppendVerticalLoop(
        List<Vector3> destination,
        float centerX,
        float centerY,
        float z,           // Z는 고정됩니다.
        float radiusX,
        float radiusY,
        int steps,
        float openGapX)    // 진입과 진출 사이의 X축 간격
    {
        int sampleCount = Mathf.Max(8, steps);
        
        for (int i = 1; i <= sampleCount; i++) 
        {
            float t = i / (float)sampleCount;
            float angle = Mathf.Lerp(-90f, 270f, t) * Mathf.Deg2Rad;
            
            // 시간에 따라 -openGapX/2 에서 +openGapX/2 로 X좌표 이동
            float driftX = Mathf.Lerp(-openGapX * 0.5f, openGapX * 0.5f, t);

            Vector3 point = new(
                centerX + driftX + Mathf.Cos(angle) * radiusX,
                centerY + Mathf.Sin(angle) * radiusY,
                z); // 순수 2D (Twist 원천 차단)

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
