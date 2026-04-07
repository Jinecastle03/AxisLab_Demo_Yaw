using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

public static class SplineRideSamplingUtility
{
    public struct SamplingSettings
    {
        public int samplesPerCurve;
        public bool closedSpline;
        public bool autoBanking;
        public float bankStrength;
        public float maxBankAngle;
        public float bankingSmoothing;
    }

    public struct FrameSample
    {
        public Vector3 position;
        public Vector3 forward;
        public Vector3 right;
        public Vector3 up;
        public float t;
        public float distance;
        public float curvature;
        public float bankAngle;
    }

    public static List<FrameSample> BuildFrames(SplineContainer splineContainer, SamplingSettings settings)
    {
        List<FrameSample> samples = new();
        if (splineContainer == null || splineContainer.Spline == null)
            return samples;

        Spline spline = splineContainer.Spline;
        if (spline.Count < 2)
            return samples;

        int curveCount = Mathf.Max(1, spline.Count - 1);
        int sampleCount = curveCount * Mathf.Max(1, settings.samplesPerCurve) + 1;
        bool isClosed = settings.closedSpline || spline.Closed;
        if (isClosed)
            sampleCount = curveCount * Mathf.Max(1, settings.samplesPerCurve);

        samples = new List<FrameSample>(sampleCount);

        Vector3 previousPosition = Vector3.zero;
        Vector3 previousForward = splineContainer.transform.forward;
        float accumulatedDistance = 0f;

        for (int i = 0; i < sampleCount; i++)
        {
            float denominator = isClosed ? sampleCount : sampleCount - 1;
            float t = denominator <= 0f ? 0f : i / denominator;

            FrameSample sample = EvaluateFrame(splineContainer, t, 0.001f, previousForward);

            float stepDistance = i > 0 ? Vector3.Distance(previousPosition, sample.position) : 0f;
            if (i > 0)
                accumulatedDistance += stepDistance;

            float signedTurn = 0f;
            Vector3 flatPrev = Vector3.ProjectOnPlane(previousForward, Vector3.up).normalized;
            Vector3 flatCurrent = Vector3.ProjectOnPlane(sample.forward, Vector3.up).normalized;
            if (flatPrev.sqrMagnitude > 1e-5f && flatCurrent.sqrMagnitude > 1e-5f)
                signedTurn = Vector3.SignedAngle(flatPrev, flatCurrent, Vector3.up);

            float curvature = stepDistance > 1e-4f ? signedTurn / stepDistance : 0f;
            float bankAngle = 0f;

            if (settings.autoBanking)
            {
                bankAngle = Mathf.Clamp(curvature * settings.bankStrength, -settings.maxBankAngle, settings.maxBankAngle);
                if (samples.Count > 0)
                    bankAngle = Mathf.Lerp(samples[^1].bankAngle, bankAngle, 1f - settings.bankingSmoothing);
            }

            if (Mathf.Abs(bankAngle) > 0.001f)
            {
                Quaternion bankRotation = Quaternion.AngleAxis(bankAngle, sample.forward);
                sample.right = bankRotation * sample.right;
                sample.up = bankRotation * sample.up;
            }

            sample.t = t;
            sample.distance = accumulatedDistance;
            sample.curvature = curvature;
            sample.bankAngle = bankAngle;

            samples.Add(sample);
            previousPosition = sample.position;
            previousForward = sample.forward;
        }

        return samples;
    }

    public static FrameSample EvaluateFrame(SplineContainer splineContainer, float t, Vector3 fallbackForward)
    {
        return EvaluateFrame(splineContainer, t, 0.001f, fallbackForward);
    }

    public static FrameSample EvaluateFrame(SplineContainer splineContainer, float t, float lookAheadT, Vector3 fallbackForward)
    {
        FrameSample sample = new();
        if (splineContainer == null || splineContainer.Spline == null)
            return sample;

        Spline spline = splineContainer.Spline;
        Vector3 position = splineContainer.transform.TransformPoint(spline.EvaluatePosition(t));

        float dt = Mathf.Max(0.0001f, lookAheadT);
        bool isClosed = spline.Closed;
        float t0 = isClosed ? Mathf.Repeat(t - dt + 1f, 1f) : Mathf.Clamp01(t - dt);
        float t1 = isClosed ? Mathf.Repeat(t + dt, 1f) : Mathf.Clamp01(t + dt);

        Vector3 p0 = splineContainer.transform.TransformPoint(spline.EvaluatePosition(t0));
        Vector3 p1 = splineContainer.transform.TransformPoint(spline.EvaluatePosition(t1));

        Vector3 forward = (p1 - p0).normalized;
        if (forward.sqrMagnitude < 1e-5f)
            forward = fallbackForward.sqrMagnitude > 1e-5f ? fallbackForward.normalized : Vector3.forward;

        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        if (right.sqrMagnitude < 1e-5f)
            right = Vector3.right;

        Vector3 up = Vector3.Cross(forward, right).normalized;

        sample.position = position;
        sample.forward = forward;
        sample.right = right;
        sample.up = up;
        sample.t = t;

        return sample;
    }
}
