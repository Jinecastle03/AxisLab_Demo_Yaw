using System;
using Bhaptics.SDK2;
using UnityEngine;

[ExecuteAlways]
public class SplineRideBhapticsVestRenderer : MonoBehaviour
{
    private const int VestMotorCount = 32;

    [Header("References")]
    public SplineRideHapticCueController cueController;

    [Header("Output")]
    public bool sendToBhaptics = true;
    public bool stopOnDisable = true;
    [Min(0.01f)] public float renderRate = 30f;
    [Min(10)] public int durationMillis = 60;

    [Header("Vest Path")]
    public int[] loopPath = { 4, 5, 6, 7, 23, 22, 21, 20 };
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

    private readonly float[] raw01 = new float[VestMotorCount];
    private readonly int[] motorValuesInt = new int[VestMotorCount];
    private float renderTimer;
    private int lastCountdownPulseSerial;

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

    private void Update()
    {
        if (cueController == null || loopPath == null || loopPath.Length == 0)
            return;

        float dt = Application.isPlaying ? Time.deltaTime : 0.016f;
        if (dt <= 0f)
            dt = 0.016f;

        UpdateBhapticsState();
        HandleCountdownPulse();

        float interval = 1f / Mathf.Max(1f, renderRate);
        renderTimer += dt;

        float cueMagnitude = cueController.cueYawDegreesPerSecond;
        float cueDirection = cueController.cueDirectionSign;
        renderIntensity01 = ShapeIntensity(cueController.cueNormalizedIntensity);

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

        float loopsPerSecond = signedCarrierSpeed / 360f;
        float stepsPerSecond = loopsPerSecond * loopPath.Length;
        phasePosition = Mathf.Repeat(phasePosition + stepsPerSecond * dt, loopPath.Length);

        if (renderTimer < interval)
            return;

        renderTimer = 0f;
        BuildMotorFrame(phasePosition, renderIntensity01);
        PushMotors();
    }

    private float ShapeIntensity(float normalizedIntensity)
    {
        if (normalizedIntensity <= 0f)
            return 0f;

        float shaped = Mathf.Pow(Mathf.Clamp01(normalizedIntensity), intensityGamma) * maxVestIntensity01;
        return Mathf.Clamp01(shaped);
    }

    private void BuildMotorFrame(float centerIdx, float amplitude01)
    {
        Array.Clear(raw01, 0, raw01.Length);
        Array.Clear(motorValuesInt, 0, motorValuesInt.Length);
        activeMotorCount = 0;
        maxMotorValue = 0;

        int n = loopPath.Length;
        float seamA = 3.5f;
        float seamB = n - 0.5f;

        for (int k = -neighborCount; k <= neighborCount; k++)
        {
            float x = centerIdx + k;
            int idx = Mod(Mathf.RoundToInt(x), n);

            float d = WrapDist(centerIdx, idx, n);
            float seamWeight = SeamWeight(centerIdx, seamA, seamB, n, seamWidthIdx);
            float sigma = Mathf.Lerp(sigmaFrontBack, sigmaSeam, seamWeight);

            float gaussian = Mathf.Exp(-(d * d) / (2f * sigma * sigma));
            float value = amplitude01 * gaussian;
            if (value < cutoff01)
                continue;

            int motor = loopPath[idx];
            if (motor < 0 || motor >= VestMotorCount)
                continue;

            raw01[motor] = Mathf.Max(raw01[motor], value);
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
        carrierSpeedFloor = Mathf.Max(0f, carrierSpeedFloor);
        carrierSpeedScale = Mathf.Max(0f, carrierSpeedScale);
        intensityGamma = Mathf.Max(0.01f, intensityGamma);
    }
}
