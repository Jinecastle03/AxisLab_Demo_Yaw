using System;
using Bhaptics.SDK2;
using UnityEngine;

[ExecuteAlways]
public class SplineRideBhapticsVestRenderer : MonoBehaviour
{
    private const int VestMotorCount = 32;

    [Serializable]
    public struct Pair
    {
        public int a;
        public int b;

        public Pair(int a, int b)
        {
            this.a = a;
            this.b = b;
        }
    }

    [Header("References")]
    public SplineRideHapticCueController cueController;

    [Header("Output")]
    public bool sendToBhaptics = true;
    public bool stopOnDisable = true;
    [Min(0.01f)] public float renderRate = 30f;
    [Min(10)] public int durationMillis = 60;

    [Header("Yaw Path")]
    public int[] yawLoopPath = { 4, 5, 6, 7, 23, 22, 21, 20 };

    [Header("Roll Path")]
    public int[] rollMainFront = { 12, 13, 14, 15, 11, 7, 3, 2, 1, 0, 4, 8 };
    public int[] rollSubFront = { 9, 10, 6, 5 };
    [Min(1e-4f)] public float rollSigmaMain = 0.9f;
    [Min(1e-4f)] public float rollSigmaSub = 0.75f;
    [Min(0)] public int rollNeighborCountMain = 2;
    [Min(0)] public int rollNeighborCountSub = 1;
    [Range(0f, 1f)] public float rollMainScale = 1f;
    [Range(0f, 1f)] public float rollSubScale = 0.9f;

    [Header("Pitch Path")]
    public Pair[] pitchFrontPairs =
    {
        new Pair(12, 15),
        new Pair(8, 11),
        new Pair(4, 7),
        new Pair(0, 3)
    };

    public Pair[] pitchBackPairs =
    {
        new Pair(16, 19),
        new Pair(20, 23),
        new Pair(24, 27),
        new Pair(28, 31)
    };

    [Header("Carrier Speed")]
    [Min(0f)] public float carrierSpeedFloor = 18f;
    [Min(0f)] public float carrierSpeedScale = 1f;

    [Header("Spatial Spread")]
    [Min(1e-4f)] public float sigmaFrontBack = 0.7f;
    [Min(1e-4f)] public float sigmaSeam = 0.9f;
    [Min(1e-4f)] public float seamWidthIdx = 1f;
    [Min(0)] public int neighborCount = 2;

    [Header("Intensity Mapping")]
    [Range(0f, 1f)] public float maxVestIntensity01 = 0.35f;
    [Range(0f, 0.4f)] public float cutoff01 = 0.03f;
    [Range(0f, 0.5f)] public float perceptualThreshold01 = 0.05f;
    [Range(0f, 0.2f)] public float minOn01 = 0.06f;
    [Min(0.01f)] public float intensityGamma = 0.9f;

    [Header("Read Only")]
    public float signedCarrierSpeed;
    public float phasePosition;
    public float renderIntensity01;
    public bool bhapticsInitialized;
    public bool vestConnected;
    public int connectedVestCount;
    public int activeMotorCount;
    public int maxMotorValue;
    public int lastRequestId;
    public SplineRideHapticCueController.CueAxis activeRenderedAxis;

    [Header("Countdown Pulse")]
    public bool enableCountdownPulse = true;
    [Range(1, 100)] public int countdownPulseIntensity = 85;
    [Min(10)] public int countdownPulseDurationMillis = 140;
    public int[] countdownPulseMotors =
    {
        0, 1, 2, 3,
        4, 5, 6, 7,
        20, 21, 22, 23
    };

    private readonly float[] raw01 = new float[VestMotorCount];
    private readonly int[] motorValuesInt = new int[VestMotorCount];
    private float renderTimer;
    private int lastCountdownPulseSerial;
    private SplineRideHapticCueController.CueAxis previousAxis;
    private bool hasRenderedAxis;

    private void Update()
    {
        if (cueController == null)
            return;

        float dt = Application.isPlaying ? Time.deltaTime : 0.016f;
        if (dt <= 0f)
            dt = 0.016f;

        UpdateBhapticsState();
        HandleCountdownPulse();

        float interval = 1f / Mathf.Max(1f, renderRate);
        renderTimer += dt;

        SplineRideHapticCueController.CueAxis axis = cueController.activeAxis;
        activeRenderedAxis = axis;
        float cueMagnitude = cueController.cueDegreesPerSecond > 0f
            ? cueController.cueDegreesPerSecond
            : cueController.cueYawDegreesPerSecond;
        float cueDirection = cueController.cueDirectionSign;
        renderIntensity01 = ShapeIntensity(cueController.cueNormalizedIntensity);

        if (!hasRenderedAxis || axis != previousAxis)
        {
            phasePosition = 0f;
            previousAxis = axis;
            hasRenderedAxis = true;
        }

        if (cueMagnitude <= 0.001f || cueDirection == 0f || renderIntensity01 <= 0.001f)
        {
            signedCarrierSpeed = 0f;

            if (renderTimer >= interval)
            {
                renderTimer = 0f;
                ClearMotors();
                PushMotors();
            }
            return;
        }

        float carrierSpeed = Mathf.Max(carrierSpeedFloor, cueMagnitude * carrierSpeedScale);
        signedCarrierSpeed = carrierSpeed * cueDirection;

        int axisPathLength = Mathf.Max(1, GetPathLength(axis));
        float loopsPerSecond = signedCarrierSpeed / 360f;
        float stepsPerSecond = loopsPerSecond * axisPathLength;
        phasePosition = Mathf.Repeat(phasePosition + stepsPerSecond * dt, axisPathLength);

        if (renderTimer < interval)
            return;

        renderTimer = 0f;
        BuildMotorFrame(axis, phasePosition, renderIntensity01);
        PushMotors();
    }

    private int GetPathLength(SplineRideHapticCueController.CueAxis axis)
    {
        return axis switch
        {
            SplineRideHapticCueController.CueAxis.Roll => Mathf.Max(1, rollMainFront?.Length ?? 0),
            SplineRideHapticCueController.CueAxis.Pitch => Mathf.Max(1, (pitchFrontPairs?.Length ?? 0) + (pitchBackPairs?.Length ?? 0)),
            _ => Mathf.Max(1, yawLoopPath?.Length ?? 0)
        };
    }

    private float ShapeIntensity(float normalizedIntensity)
    {
        if (normalizedIntensity <= 0f)
            return 0f;

        float shaped = Mathf.Pow(Mathf.Clamp01(normalizedIntensity), intensityGamma) * maxVestIntensity01;
        return Mathf.Clamp01(shaped);
    }

    private void BuildMotorFrame(SplineRideHapticCueController.CueAxis axis, float centerIdx, float amplitude01)
    {
        Array.Clear(raw01, 0, raw01.Length);
        Array.Clear(motorValuesInt, 0, motorValuesInt.Length);
        activeMotorCount = 0;
        maxMotorValue = 0;

        switch (axis)
        {
            case SplineRideHapticCueController.CueAxis.Roll:
                BuildRollFrame(centerIdx, amplitude01);
                break;

            case SplineRideHapticCueController.CueAxis.Pitch:
                BuildPitchFrame(centerIdx, amplitude01);
                break;

            default:
                BuildYawFrame(centerIdx, amplitude01);
                break;
        }

        for (int i = 0; i < VestMotorCount; i++)
        {
            float value = raw01[i];
            if (value < perceptualThreshold01)
                value = 0f;
            else if (value < minOn01)
                value = minOn01;

            motorValuesInt[i] = Mathf.Clamp(Mathf.RoundToInt(value * 100f), 0, 100);
            if (motorValuesInt[i] > 0)
            {
                activeMotorCount++;
                maxMotorValue = Mathf.Max(maxMotorValue, motorValuesInt[i]);
            }
        }
    }

    private void BuildYawFrame(float centerIdx, float amplitude01)
    {
        if (yawLoopPath == null || yawLoopPath.Length <= 0)
            return;

        int n = yawLoopPath.Length;

        float seamA = n * 0.5f - 0.5f;
        float seamB = n - 0.5f;

        for (int k = -neighborCount; k <= neighborCount; k++)
        {
            int idx = Mod(Mathf.RoundToInt(centerIdx + k), n);
            float distance = WrapDist(centerIdx, idx, n);
            float seamWeight = SeamWeight(centerIdx, seamA, seamB, n, seamWidthIdx);
            float sigma = Mathf.Lerp(sigmaFrontBack, sigmaSeam, seamWeight);
            float value = amplitude01 * Mathf.Exp(-(distance * distance) / (2f * sigma * sigma));
            if (value < cutoff01)
                continue;

            int motor = yawLoopPath[idx];
            if (motor < 0 || motor >= VestMotorCount)
                continue;

            raw01[motor] = Mathf.Max(raw01[motor], value);
        }
    }

    private void BuildRollFrame(float centerIdx, float amplitude01)
    {
        if (rollMainFront == null || rollMainFront.Length == 0)
            return;

        ApplyGaussianOnPath(rollMainFront, centerIdx, rollSigmaMain, rollNeighborCountMain, amplitude01 * rollMainScale);

        if (rollSubFront != null && rollSubFront.Length > 0)
        {
            float subCenter = centerIdx * rollSubFront.Length / Mathf.Max(1f, rollMainFront.Length);
            ApplyGaussianOnPath(rollSubFront, subCenter, rollSigmaSub, rollNeighborCountSub, amplitude01 * rollSubScale);
        }
    }

    private void BuildPitchFrame(float centerIdx, float amplitude01)
    {
        int nFront = pitchFrontPairs?.Length ?? 0;
        int nBack = pitchBackPairs?.Length ?? 0;
        int n = nFront + nBack;
        if (n <= 0)
            return;

        float seamA = nFront - 0.5f;
        float seamB = n - 0.5f;

        for (int k = -neighborCount; k <= neighborCount; k++)
        {
            int idx = Mod(Mathf.RoundToInt(centerIdx + k), n);
            float distance = WrapDist(centerIdx, idx, n);
            float seamWeight = SeamWeight(centerIdx, seamA, seamB, n, seamWidthIdx);
            float sigma = Mathf.Lerp(sigmaFrontBack, sigmaSeam, seamWeight);
            float value = amplitude01 * Mathf.Exp(-(distance * distance) / (2f * sigma * sigma));
            if (value < cutoff01)
                continue;

            ApplyPitchPair(idx, nFront, value);
        }
    }

    private void ApplyGaussianOnPath(int[] path, float center, float sigmaSteps, int localNeighborCount, float amplitude01)
    {
        int n = path.Length;
        if (n <= 0)
            return;

        float wrappedCenter = Repeat(center, n);
        float inv2Sig2 = 1f / (2f * sigmaSteps * sigmaSteps);
        int centerIdx = Mathf.FloorToInt(wrappedCenter);

        for (int k = -localNeighborCount; k <= localNeighborCount; k++)
        {
            int idx = Mod(centerIdx + k, n);
            int motor = path[idx];
            if (motor < 0 || motor >= VestMotorCount)
                continue;

            float distance = ShortestCyclicDistance(wrappedCenter, idx, n);
            float value = amplitude01 * Mathf.Exp(-(distance * distance) * inv2Sig2);
            if (value < cutoff01)
                continue;

            raw01[motor] = Mathf.Max(raw01[motor], value);
        }
    }

    private void ApplyPitchPair(int idx, int nFront, float value)
    {
        if (idx < nFront)
        {
            if (pitchFrontPairs == null || idx < 0 || idx >= pitchFrontPairs.Length)
                return;

            Pair frontPair = pitchFrontPairs[idx];
            if (frontPair.a >= 0 && frontPair.a < VestMotorCount)
                raw01[frontPair.a] = Mathf.Max(raw01[frontPair.a], value);
            if (frontPair.b >= 0 && frontPair.b < VestMotorCount)
                raw01[frontPair.b] = Mathf.Max(raw01[frontPair.b], value);
            return;
        }

        int backIndex = idx - nFront;
        if (pitchBackPairs == null || backIndex < 0 || backIndex >= pitchBackPairs.Length)
            return;

        Pair pair = pitchBackPairs[backIndex];
        if (pair.a >= 0 && pair.a < VestMotorCount)
            raw01[pair.a] = Mathf.Max(raw01[pair.a], value);
        if (pair.b >= 0 && pair.b < VestMotorCount)
            raw01[pair.b] = Mathf.Max(raw01[pair.b], value);
    }

    private void PushMotors()
    {
        if (!sendToBhaptics || !Application.isPlaying)
            return;

        lastRequestId = BhapticsLibrary.PlayMotors((int)PositionType.Vest, motorValuesInt, durationMillis);
    }

    private void ClearMotors()
    {
        Array.Clear(raw01, 0, raw01.Length);
        Array.Clear(motorValuesInt, 0, motorValuesInt.Length);
        activeMotorCount = 0;
        maxMotorValue = 0;
    }

    private void OnDisable()
    {
        if (!stopOnDisable)
            return;

        ClearMotors();
        PushMotors();
    }

    private float SeamWeight(float centerIdx, float seamA, float seamB, int n, float width)
    {
        float da = WrapAbs(centerIdx - seamA, n);
        float db = WrapAbs(centerIdx - seamB, n);
        float d = Mathf.Min(da, db);
        return Mathf.Clamp01(1f - (d / Mathf.Max(1e-4f, width)));
    }

    private static float WrapAbs(float x, int n)
    {
        x = Mathf.Abs(x);
        return Mathf.Min(x, n - x);
    }

    private static float WrapDist(float a, float b, int n)
    {
        float d = Mathf.Abs(a - b);
        return Mathf.Min(d, n - d);
    }

    private static int Mod(int x, int m)
    {
        int r = x % m;
        return r < 0 ? r + m : r;
    }

    private static float Repeat(float x, float length)
    {
        x %= length;
        if (x < 0f)
            x += length;

        return x;
    }

    private static float ShortestCyclicDistance(float a, float b, float length)
    {
        float delta = a - b;
        delta = (delta + length * 0.5f) % length;
        if (delta < 0f)
            delta += length;

        return delta - length * 0.5f;
    }

    private void UpdateBhapticsState()
    {
        bhapticsInitialized = BhapticsSDK2.IsInitialized;
        connectedVestCount = BhapticsLibrary.GetConnectedDevices(PositionType.Vest).Count;
        vestConnected = connectedVestCount > 0;
    }

    private void HandleCountdownPulse()
    {
        if (!enableCountdownPulse || cueController == null || cueController.rideMotion == null)
            return;

        int pulseSerial = cueController.rideMotion.countdownPulseSerial;
        if (pulseSerial == 0 || pulseSerial == lastCountdownPulseSerial)
            return;

        lastCountdownPulseSerial = pulseSerial;
        FireCountdownPulse();
    }

    private void FireCountdownPulse()
    {
        Array.Clear(motorValuesInt, 0, motorValuesInt.Length);
        activeMotorCount = 0;
        maxMotorValue = 0;

        if (countdownPulseMotors != null)
        {
            for (int i = 0; i < countdownPulseMotors.Length; i++)
            {
                int motor = countdownPulseMotors[i];
                if (motor < 0 || motor >= VestMotorCount)
                    continue;

                motorValuesInt[motor] = countdownPulseIntensity;
                activeMotorCount++;
                maxMotorValue = Mathf.Max(maxMotorValue, countdownPulseIntensity);
            }
        }

        lastRequestId = BhapticsLibrary.PlayMotors((int)PositionType.Vest, motorValuesInt, countdownPulseDurationMillis);
    }

    private void OnValidate()
    {
        renderRate = Mathf.Max(1f, renderRate);
        durationMillis = Mathf.Max(10, durationMillis);
        sigmaFrontBack = Mathf.Max(1e-4f, sigmaFrontBack);
        sigmaSeam = Mathf.Max(1e-4f, sigmaSeam);
        seamWidthIdx = Mathf.Max(1e-4f, seamWidthIdx);
        neighborCount = Mathf.Max(0, neighborCount);
        rollSigmaMain = Mathf.Max(1e-4f, rollSigmaMain);
        rollSigmaSub = Mathf.Max(1e-4f, rollSigmaSub);
        rollNeighborCountMain = Mathf.Max(0, rollNeighborCountMain);
        rollNeighborCountSub = Mathf.Max(0, rollNeighborCountSub);
        carrierSpeedFloor = Mathf.Max(0f, carrierSpeedFloor);
        carrierSpeedScale = Mathf.Max(0f, carrierSpeedScale);
        intensityGamma = Mathf.Max(0.01f, intensityGamma);
    }
}
