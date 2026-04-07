using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

public static class SplineLugeProfileUtility
{
    public struct TrackProfileSettings
    {
        public float laneWidth;
        public float floorThickness;
        public float wallHeight;
        public float wallThickness;
        public float wallFlareDegrees;
        public float cornerRound;
        public float topLipWidth;
        public bool autoBanking;
        public float bankStrength;
        public float maxBankAngle;
        public float bankingSmoothing;
        public bool boostOuterWallOnCurves;
        public float outerWallBoost;
        public float wallBoostSensitivity;
    }

    public struct SectionFrame
    {
        public Vector3 center;
        public Vector3 forward;
        public Vector3 right;
        public Vector3 up;
        public float t;
        public float distance;
        public float signedCurvature;
        public float bankAngle;
        public float leftWallHeight;
        public float rightWallHeight;
    }

    public struct TrackProfileSample
    {
        public SectionFrame frame;
        public Vector3 leftOuterBottom;
        public Vector3 leftInnerBottom;
        public Vector3 leftRoundBase;
        public Vector3 leftRoundMid;
        public Vector3 leftWallBase;
        public Vector3 leftWallTopInner;
        public Vector3 leftWallTopOuter;
        public Vector3 leftLip;
        public Vector3 center;
        public Vector3 rightLip;
        public Vector3 rightWallTopOuter;
        public Vector3 rightWallTopInner;
        public Vector3 rightWallBase;
        public Vector3 rightRoundMid;
        public Vector3 rightRoundBase;
        public Vector3 rightInnerBottom;
        public Vector3 rightOuterBottom;
    }

    public static List<TrackProfileSample> BuildTrackSamples(
        SplineContainer splineContainer,
        int samplesPerCurve,
        bool closedSpline,
        TrackProfileSettings settings)
    {
        List<SectionFrame> sections = BuildSections(splineContainer, samplesPerCurve, closedSpline, settings);
        List<TrackProfileSample> result = new(sections.Count);

        foreach (SectionFrame section in sections)
            result.Add(BuildSample(section, settings));

        return result;
    }

    public static List<SectionFrame> BuildSections(
        SplineContainer splineContainer,
        int samplesPerCurve,
        bool closedSpline,
        TrackProfileSettings settings)
    {
        List<SectionFrame> sections = new();
        if (splineContainer == null || splineContainer.Spline == null)
            return sections;

        Spline spline = splineContainer.Spline;
        int curveCount = Mathf.Max(1, spline.Count - 1);
        int totalSamples = curveCount * Mathf.Max(1, samplesPerCurve) + 1;
        if (closedSpline || spline.Closed)
            totalSamples = curveCount * Mathf.Max(1, samplesPerCurve);

        sections = new List<SectionFrame>(totalSamples);

        Vector3 previousPos = Vector3.zero;
        Vector3 previousForward = Vector3.forward;
        float accumulatedDistance = 0f;

        for (int i = 0; i < totalSamples; i++)
        {
            float denominator = (closedSpline || spline.Closed) ? totalSamples : totalSamples - 1;
            float t = denominator <= 0f ? 0f : i / denominator;

            Vector3 worldPos = splineContainer.transform.TransformPoint(spline.EvaluatePosition(t));

            float dt = 0.001f;
            float t0 = (!closedSpline && !spline.Closed) ? Mathf.Clamp01(t - dt) : Mathf.Repeat(t - dt + 1f, 1f);
            float t1 = (!closedSpline && !spline.Closed) ? Mathf.Clamp01(t + dt) : Mathf.Repeat(t + dt, 1f);

            Vector3 wp0 = splineContainer.transform.TransformPoint(spline.EvaluatePosition(t0));
            Vector3 wp1 = splineContainer.transform.TransformPoint(spline.EvaluatePosition(t1));

            Vector3 forward = (wp1 - wp0).normalized;
            if (forward.sqrMagnitude < 1e-5f)
                forward = previousForward;

            Vector3 flatPrev = Vector3.ProjectOnPlane(previousForward, Vector3.up).normalized;
            Vector3 flatCurr = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
            float signedAngle = 0f;
            if (flatPrev.sqrMagnitude > 1e-5f && flatCurr.sqrMagnitude > 1e-5f)
                signedAngle = Vector3.SignedAngle(flatPrev, flatCurr, Vector3.up);

            float stepDist = (i > 0) ? Vector3.Distance(previousPos, worldPos) : 0f;
            if (i > 0)
                accumulatedDistance += stepDist;

            float curvature = (stepDist > 1e-4f) ? signedAngle / stepDist : 0f;

            float bank = 0f;
            if (settings.autoBanking)
                bank = Mathf.Clamp(curvature * settings.bankStrength, -settings.maxBankAngle, settings.maxBankAngle);

            if (sections.Count > 0)
                bank = Mathf.Lerp(sections[^1].bankAngle, bank, 1f - settings.bankingSmoothing);

            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            if (right.sqrMagnitude < 1e-5f)
                right = Vector3.right;

            Vector3 up = Vector3.Cross(forward, right).normalized;

            if (Mathf.Abs(bank) > 0.001f)
            {
                Quaternion bankRotation = Quaternion.AngleAxis(bank, forward);
                right = bankRotation * right;
                up = bankRotation * up;
            }

            float leftHeight = settings.wallHeight;
            float rightHeight = settings.wallHeight;

            if (settings.boostOuterWallOnCurves)
            {
                float boost = Mathf.Clamp01(Mathf.Abs(curvature) * settings.wallBoostSensitivity) * settings.outerWallBoost;

                if (curvature > 0f) rightHeight += boost;
                else if (curvature < 0f) leftHeight += boost;
            }

            sections.Add(new SectionFrame
            {
                center = worldPos,
                forward = forward,
                right = right,
                up = up,
                t = t,
                distance = accumulatedDistance,
                signedCurvature = curvature,
                bankAngle = bank,
                leftWallHeight = leftHeight,
                rightWallHeight = rightHeight
            });

            previousPos = worldPos;
            previousForward = forward;
        }

        return sections;
    }

    public static TrackProfileSample BuildSample(SectionFrame section, TrackProfileSettings settings)
    {
        float half = settings.laneWidth * 0.5f;

        Quaternion flareLeft = Quaternion.AngleAxis(-settings.wallFlareDegrees, section.forward);
        Quaternion flareRight = Quaternion.AngleAxis(settings.wallFlareDegrees, section.forward);

        Vector3 leftWallDirection = (flareLeft * section.up).normalized;
        Vector3 rightWallDirection = (flareRight * section.up).normalized;

        Vector3 floorBottomCenter = section.center - section.up * settings.floorThickness;

        Vector3 leftOuterBottom = floorBottomCenter - section.right * (half + settings.wallThickness);
        Vector3 leftInnerBottom = floorBottomCenter - section.right * half;
        Vector3 leftRoundBase = section.center - section.right * half;
        Vector3 leftWallBase = leftRoundBase + section.right * settings.cornerRound * 0.55f;
        Vector3 leftRoundMid = Vector3.Lerp(leftRoundBase, leftWallBase, 0.5f) + section.up * (settings.cornerRound * 0.25f);
        Vector3 leftWallTopInner = leftWallBase + leftWallDirection * section.leftWallHeight;
        Vector3 leftWallTopOuter = leftWallTopInner - section.right * settings.wallThickness;
        Vector3 leftLip = leftWallTopOuter - section.right * settings.topLipWidth;

        Vector3 rightOuterBottom = floorBottomCenter + section.right * (half + settings.wallThickness);
        Vector3 rightInnerBottom = floorBottomCenter + section.right * half;
        Vector3 rightRoundBase = section.center + section.right * half;
        Vector3 rightWallBase = rightRoundBase - section.right * settings.cornerRound * 0.55f;
        Vector3 rightRoundMid = Vector3.Lerp(rightRoundBase, rightWallBase, 0.5f) + section.up * (settings.cornerRound * 0.25f);
        Vector3 rightWallTopInner = rightWallBase + rightWallDirection * section.rightWallHeight;
        Vector3 rightWallTopOuter = rightWallTopInner + section.right * settings.wallThickness;
        Vector3 rightLip = rightWallTopOuter + section.right * settings.topLipWidth;

        return new TrackProfileSample
        {
            frame = section,
            leftOuterBottom = leftOuterBottom,
            leftInnerBottom = leftInnerBottom,
            leftRoundBase = leftRoundBase,
            leftRoundMid = leftRoundMid,
            leftWallBase = leftWallBase,
            leftWallTopInner = leftWallTopInner,
            leftWallTopOuter = leftWallTopOuter,
            leftLip = leftLip,
            center = section.center,
            rightLip = rightLip,
            rightWallTopOuter = rightWallTopOuter,
            rightWallTopInner = rightWallTopInner,
            rightWallBase = rightWallBase,
            rightRoundMid = rightRoundMid,
            rightRoundBase = rightRoundBase,
            rightInnerBottom = rightInnerBottom,
            rightOuterBottom = rightOuterBottom
        };
    }
}
