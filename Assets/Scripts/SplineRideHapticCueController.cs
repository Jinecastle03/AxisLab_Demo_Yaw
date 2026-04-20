using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

[ExecuteAlways]
public class SplineRideHapticCueController : MonoBehaviour
{
    public enum CueMode
    {
        None,
        VestibularOpposeMatched,
        VisualMatched,
        VisualReinforceDouble
    }

    public enum CueAxis
    {
        Yaw,
        Roll,
        Pitch
    }

    [Serializable]
    public class CueZone
    {
        [Range(0f, 1f)] public float startT;
        [Range(0f, 1f)] public float endT = 0.2f;
        public CueMode mode = CueMode.VestibularOpposeMatched;
        [Min(0f)] public float intensityMultiplier = 1f;
    }

    [Header("References")]
    public SplineRideMotionController rideMotion;

    [Header("Cue Logic")]
    public CueMode defaultMode = CueMode.VestibularOpposeMatched;
    public List<CueZone> cueZones = new();
    [FormerlySerializedAs("turnEpisodeEnterYaw")]
    [Min(0f)] public float turnEpisodeEnterSpeed = 6f;
    [FormerlySerializedAs("turnEpisodeExitYaw")]
    [Min(0f)] public float turnEpisodeExitSpeed = 2f;
    [Min(0f)] public float turnEpisodeExitDelay = 0.55f;
    [FormerlySerializedAs("maxReferenceYawSpeed")]
    [Min(1f)] public float maxReferenceAngularSpeed = 120f;
    [Min(0f)] public float minimumEpisodeCueSpeed = 10f;
    [FormerlySerializedAs("visualYawFilterTime")]
    [Min(0.001f)] public float visualAxisFilterTime = 0.12f;
    [Min(0f)] public float axisSwitchBiasDegPerSec = 10f;

    [Header("Section Assist")]
    [Min(0f)] public float pitchSectionAxisBoostDegPerSec = 60f;
    [Min(1f)] public float pitchSectionCueSpeedMultiplier = 2.8f;
    [Range(0.1f, 1f)] public float pitchSectionGateThresholdScale = 0.22f;

    [Header("Axis Speed Multipliers")]
    [Min(0f)] public float yawCueSpeedMultiplier = 1f;
    [Min(0f)] public float rollCueSpeedMultiplier = 1f;
    [Min(0f)] public float pitchCueSpeedMultiplier = 1f;

    [Header("Dynamics")]
    [Min(0.001f)] public float attackTime = 0.045f;
    [Min(0.001f)] public float releaseTime = 0.14f;
    [Min(0f)] public float signFlipHoldTime = 0.1f;
    [Min(0f)] public float signFlipReleaseScale = 1.6f;

    [Header("Intensity")]
    [Min(0.01f)] public float intensityGamma = 1f;
    [Range(0f, 1f)] public float minimumEpisodeIntensity = 0.08f;

    [Header("Read Only")]
    public CueMode activeMode;
    public CueAxis activeAxis;
    [FormerlySerializedAs("visualYawDegreesPerSecond")]
    public float visualAxisDegreesPerSecond;
    [FormerlySerializedAs("filteredVisualYawDegreesPerSecond")]
    public float filteredVisualAxisDegreesPerSecond;
    public float visualYawDegreesPerSecond;
    public float visualRollDegreesPerSecond;
    public float visualPitchDegreesPerSecond;
    public float filteredVisualYawDegreesPerSecond;
    public float filteredVisualRollDegreesPerSecond;
    public float filteredVisualPitchDegreesPerSecond;
    public bool cueGateOpen;
    public float straightExitTimer;
    public bool signFlipHolding;
    public float cueDirectionSign;
    public float cueDegreesPerSecond;
    public float cueYawDegreesPerSecond;
    [Range(0f, 1f)] public float cueNormalizedIntensity;
    public string cueLabel;

    private float currentSignedCueSpeed;
    private float flipHoldTimer;
    private float pendingDirectionSign;
    private bool pendingDirectionValid;

    public void ApplyShowcaseDefaults()
    {
        defaultMode = CueMode.VisualMatched;
        turnEpisodeEnterSpeed = 4.5f;
        turnEpisodeExitSpeed = 1.35f;
        turnEpisodeExitDelay = 0.45f;
        yawCueSpeedMultiplier = 2f;
        rollCueSpeedMultiplier = 1f;
        pitchCueSpeedMultiplier = 2f;
        pitchSectionAxisBoostDegPerSec = 85f;
        pitchSectionCueSpeedMultiplier = 1f;
        pitchSectionGateThresholdScale = 0.14f;

        if (cueZones == null)
            cueZones = new List<CueZone>();

        for (int i = 0; i < cueZones.Count; i++)
        {
            CueZone zone = cueZones[i];
            if (zone == null)
                continue;

            zone.mode = CueMode.VisualMatched;
        }
    }

    private void Update()
    {
        if (rideMotion == null)
            return;

        float dt = Application.isPlaying ? Time.deltaTime : 0.016f;
        if (dt <= 0f)
            dt = 0.016f;

        UpdateFilteredAxisSpeeds(dt);

        CueAxis resolvedAxis = ResolveAxis();
        activeAxis = resolvedAxis;
        visualAxisDegreesPerSecond = GetVisualAxisSpeed(resolvedAxis);
        filteredVisualAxisDegreesPerSecond = GetFilteredAxisSpeed(resolvedAxis);

        CueMode resolvedMode = ResolveMode(rideMotion.currentNormalizedTime, out float intensityMultiplier);
        activeMode = resolvedMode;

        float absFilteredSpeed = Mathf.Abs(filteredVisualAxisDegreesPerSecond);
        UpdateTurnEpisodeState(resolvedMode, absFilteredSpeed, dt);

        float desiredDirectionSign = 0f;
        float desiredCueSpeed = 0f;
        cueLabel = GetAxisLabel(resolvedAxis) + "-NH";

        if (cueGateOpen)
        {
            float cueSpeedMultiplier = GetCueSpeedMultiplier(resolvedAxis);

            switch (resolvedMode)
            {
                case CueMode.VestibularOpposeMatched:
                    desiredDirectionSign = -ResolveStableSign(filteredVisualAxisDegreesPerSecond, currentSignedCueSpeed);
                    desiredCueSpeed = Mathf.Max(minimumEpisodeCueSpeed, absFilteredSpeed * cueSpeedMultiplier);
                    cueLabel = GetAxisLabel(resolvedAxis) + "-VO";
                    break;

                case CueMode.VisualMatched:
                    desiredDirectionSign = ResolveStableSign(filteredVisualAxisDegreesPerSecond, currentSignedCueSpeed);
                    desiredCueSpeed = Mathf.Max(minimumEpisodeCueSpeed, absFilteredSpeed * cueSpeedMultiplier);
                    cueLabel = GetAxisLabel(resolvedAxis) + "-VM";
                    break;

                case CueMode.VisualReinforceDouble:
                    desiredDirectionSign = ResolveStableSign(filteredVisualAxisDegreesPerSecond, currentSignedCueSpeed);
                    desiredCueSpeed = Mathf.Max(minimumEpisodeCueSpeed, absFilteredSpeed * cueSpeedMultiplier * 2f);
                    cueLabel = GetAxisLabel(resolvedAxis) + "-VR";
                    break;
            }
        }

        desiredCueSpeed = Mathf.Clamp(desiredCueSpeed, 0f, maxReferenceAngularSpeed);
        float currentDirectionSign = Mathf.Abs(currentSignedCueSpeed) > 0.001f ? Mathf.Sign(currentSignedCueSpeed) : 0f;
        bool wantsDirectionFlip =
            desiredCueSpeed > 0.001f &&
            currentDirectionSign != 0f &&
            desiredDirectionSign != 0f &&
            desiredDirectionSign != currentDirectionSign;

        float targetSignedCueSpeed;
        if (wantsDirectionFlip)
        {
            signFlipHolding = true;
            pendingDirectionSign = desiredDirectionSign;
            pendingDirectionValid = true;
            flipHoldTimer += dt;

            if (flipHoldTimer < signFlipHoldTime)
            {
                float scaledReleaseTime = releaseTime / Mathf.Max(0.01f, signFlipReleaseScale);
                currentSignedCueSpeed = DampSigned(currentSignedCueSpeed, 0f, attackTime, scaledReleaseTime, dt);
                FinalizeReadOnly(intensityMultiplier, resolvedAxis);
                return;
            }

            flipHoldTimer = 0f;
            signFlipHolding = false;
        }
        else
        {
            signFlipHolding = false;
            flipHoldTimer = 0f;
        }

        if (pendingDirectionValid && desiredCueSpeed > 0.001f && desiredDirectionSign == 0f)
            desiredDirectionSign = pendingDirectionSign;

        if (!cueGateOpen)
        {
            targetSignedCueSpeed = 0f;
            pendingDirectionValid = false;
        }
        else
        {
            pendingDirectionValid = false;
            targetSignedCueSpeed = desiredDirectionSign * desiredCueSpeed;
        }

        currentSignedCueSpeed = DampSigned(currentSignedCueSpeed, targetSignedCueSpeed, attackTime, releaseTime, dt);
        FinalizeReadOnly(intensityMultiplier, resolvedAxis);
    }

    private void UpdateFilteredAxisSpeeds(float dt)
    {
        visualYawDegreesPerSecond = rideMotion.currentYawDegreesPerSecond;
        visualRollDegreesPerSecond = rideMotion.currentRollDegreesPerSecond;
        visualPitchDegreesPerSecond = rideMotion.currentPitchDegreesPerSecond;

        float visualBlend = 1f - Mathf.Exp(-dt / Mathf.Max(0.001f, visualAxisFilterTime));
        filteredVisualYawDegreesPerSecond = Mathf.Lerp(filteredVisualYawDegreesPerSecond, visualYawDegreesPerSecond, visualBlend);
        filteredVisualRollDegreesPerSecond = Mathf.Lerp(filteredVisualRollDegreesPerSecond, visualRollDegreesPerSecond, visualBlend);
        filteredVisualPitchDegreesPerSecond = Mathf.Lerp(filteredVisualPitchDegreesPerSecond, visualPitchDegreesPerSecond, visualBlend);
    }

    private CueAxis ResolveAxis()
    {
        float yawAbs = Mathf.Abs(filteredVisualYawDegreesPerSecond);
        float rollAbs = Mathf.Abs(filteredVisualRollDegreesPerSecond);
        float pitchAbs = Mathf.Abs(filteredVisualPitchDegreesPerSecond);
        if (IsPitchSectionActive())
            pitchAbs += pitchSectionAxisBoostDegPerSec;

        CueAxis bestAxis = activeAxis;
        float bestMagnitude = GetSelectionMagnitude(bestAxis);

        if (bestMagnitude <= 0.001f)
        {
            bestAxis = CueAxis.Yaw;
            bestMagnitude = yawAbs;
        }

        TryPromoteAxis(CueAxis.Yaw, yawAbs, ref bestAxis, ref bestMagnitude);
        TryPromoteAxis(CueAxis.Roll, rollAbs, ref bestAxis, ref bestMagnitude);
        TryPromoteAxis(CueAxis.Pitch, pitchAbs, ref bestAxis, ref bestMagnitude);

        return bestAxis;
    }

    private void TryPromoteAxis(CueAxis candidateAxis, float candidateMagnitude, ref CueAxis bestAxis, ref float bestMagnitude)
    {
        bool isCurrentAxis = candidateAxis == bestAxis;
        float threshold = isCurrentAxis ? bestMagnitude : bestMagnitude + axisSwitchBiasDegPerSec;
        if (candidateMagnitude > threshold)
        {
            bestAxis = candidateAxis;
            bestMagnitude = candidateMagnitude;
        }
    }

    private float GetFilteredAxisMagnitude(CueAxis axis)
    {
        return Mathf.Abs(GetFilteredAxisSpeed(axis));
    }

    private float GetCueSpeedMultiplier(CueAxis axis)
    {
        float axisMultiplier = axis switch
        {
            CueAxis.Roll => rollCueSpeedMultiplier,
            CueAxis.Pitch => pitchCueSpeedMultiplier,
            _ => yawCueSpeedMultiplier
        };

        if (axis == CueAxis.Pitch && IsPitchSectionActive())
            axisMultiplier *= pitchSectionCueSpeedMultiplier;

        return Mathf.Max(0f, axisMultiplier);
    }

    private float GetSelectionMagnitude(CueAxis axis)
    {
        float magnitude = GetFilteredAxisMagnitude(axis);
        if (axis == CueAxis.Pitch && IsPitchSectionActive())
            magnitude += pitchSectionAxisBoostDegPerSec;

        return magnitude;
    }

    private float GetVisualAxisSpeed(CueAxis axis)
    {
        return axis switch
        {
            CueAxis.Roll => visualRollDegreesPerSecond,
            CueAxis.Pitch => visualPitchDegreesPerSecond,
            _ => visualYawDegreesPerSecond
        };
    }

    private float GetFilteredAxisSpeed(CueAxis axis)
    {
        return axis switch
        {
            CueAxis.Roll => filteredVisualRollDegreesPerSecond,
            CueAxis.Pitch => filteredVisualPitchDegreesPerSecond,
            _ => filteredVisualYawDegreesPerSecond
        };
    }

    private void FinalizeReadOnly(float intensityMultiplier, CueAxis axis)
    {
        cueDegreesPerSecond = Mathf.Abs(currentSignedCueSpeed);
        cueYawDegreesPerSecond = cueDegreesPerSecond;
        cueDirectionSign = cueDegreesPerSecond > 0.001f ? Mathf.Sign(currentSignedCueSpeed) : 0f;

        float targetIntensity = cueDegreesPerSecond <= 0.001f
            ? 0f
            : Mathf.InverseLerp(turnEpisodeExitSpeed, maxReferenceAngularSpeed, cueDegreesPerSecond);

        if (targetIntensity > 0f)
        {
            targetIntensity = Mathf.Pow(targetIntensity, intensityGamma);
            targetIntensity = Mathf.Max(minimumEpisodeIntensity, targetIntensity);
            targetIntensity *= intensityMultiplier;
        }

        cueNormalizedIntensity = Mathf.Clamp01(targetIntensity);
        if (cueDirectionSign == 0f)
            cueLabel = GetAxisLabel(axis) + "-NH";
    }

    private void UpdateTurnEpisodeState(CueMode resolvedMode, float absFilteredSpeed, float dt)
    {
        if (resolvedMode == CueMode.None)
        {
            cueGateOpen = false;
            straightExitTimer = 0f;
            return;
        }

        float enterThreshold = turnEpisodeEnterSpeed;
        float exitThreshold = turnEpisodeExitSpeed;
        if (IsPitchSectionActive())
        {
            enterThreshold *= pitchSectionGateThresholdScale;
            exitThreshold *= pitchSectionGateThresholdScale;
        }

        if (!cueGateOpen)
        {
            if (absFilteredSpeed >= enterThreshold)
            {
                cueGateOpen = true;
                straightExitTimer = 0f;
            }
        }
        else if (absFilteredSpeed <= exitThreshold)
        {
            straightExitTimer += dt;
            if (straightExitTimer >= turnEpisodeExitDelay)
            {
                cueGateOpen = false;
                straightExitTimer = 0f;
            }
        }
        else
        {
            straightExitTimer = 0f;
        }
    }

    private CueMode ResolveMode(float normalizedTime, out float intensityMultiplier)
    {
        intensityMultiplier = 1f;

        for (int i = 0; i < cueZones.Count; i++)
        {
            CueZone zone = cueZones[i];
            if (normalizedTime < zone.startT || normalizedTime > zone.endT)
                continue;

            intensityMultiplier = zone.intensityMultiplier;
            return zone.mode;
        }

        return defaultMode;
    }

    private static float DampSigned(float current, float target, float attack, float release, float dt)
    {
        float currentAbs = Mathf.Abs(current);
        float targetAbs = Mathf.Abs(target);
        float tau = targetAbs > currentAbs ? attack : release;
        float blend = 1f - Mathf.Exp(-dt / Mathf.Max(0.001f, tau));
        return Mathf.Lerp(current, target, blend);
    }

    private static float ResolveStableSign(float signedValue, float fallbackSignedValue)
    {
        if (Mathf.Abs(signedValue) > 0.001f)
            return Mathf.Sign(signedValue);

        if (Mathf.Abs(fallbackSignedValue) > 0.001f)
            return Mathf.Sign(fallbackSignedValue);

        return 0f;
    }

    private static string GetAxisLabel(CueAxis axis)
    {
        return axis switch
        {
            CueAxis.Roll => "R",
            CueAxis.Pitch => "P",
            _ => "Y"
        };
    }

    private bool IsPitchSectionActive()
    {
        return rideMotion != null && rideMotion.currentSection == SplineRideSectionProfile.RideSection.Pitch;
    }

    private void OnValidate()
    {
        turnEpisodeEnterSpeed = Mathf.Max(0f, turnEpisodeEnterSpeed);
        turnEpisodeExitSpeed = Mathf.Clamp(turnEpisodeExitSpeed, 0f, turnEpisodeEnterSpeed);
        turnEpisodeExitDelay = Mathf.Max(0f, turnEpisodeExitDelay);
        visualAxisFilterTime = Mathf.Max(0.001f, visualAxisFilterTime);
        axisSwitchBiasDegPerSec = Mathf.Max(0f, axisSwitchBiasDegPerSec);
        pitchSectionAxisBoostDegPerSec = Mathf.Max(0f, pitchSectionAxisBoostDegPerSec);
        yawCueSpeedMultiplier = Mathf.Max(0f, yawCueSpeedMultiplier);
        rollCueSpeedMultiplier = Mathf.Max(0f, rollCueSpeedMultiplier);
        pitchCueSpeedMultiplier = Mathf.Max(0f, pitchCueSpeedMultiplier);
        pitchSectionCueSpeedMultiplier = Mathf.Max(1f, pitchSectionCueSpeedMultiplier);
        pitchSectionGateThresholdScale = Mathf.Clamp(pitchSectionGateThresholdScale, 0.1f, 1f);
        attackTime = Mathf.Max(0.001f, attackTime);
        releaseTime = Mathf.Max(0.001f, releaseTime);
        signFlipHoldTime = Mathf.Max(0f, signFlipHoldTime);
        signFlipReleaseScale = Mathf.Max(0.01f, signFlipReleaseScale);
        minimumEpisodeCueSpeed = Mathf.Max(0f, minimumEpisodeCueSpeed);
        maxReferenceAngularSpeed = Mathf.Max(1f, maxReferenceAngularSpeed);
        intensityGamma = Mathf.Max(0.01f, intensityGamma);
    }
}
