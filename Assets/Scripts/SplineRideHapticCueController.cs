using System;
using System.Collections.Generic;
using UnityEngine;

[ExecuteAlways]
public class SplineRideHapticCueController : MonoBehaviour
{
    public enum CueMode
    {
        None,
        VestibularOpposeMatched,
        VisualReinforceDouble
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
    [Min(0f)] public float turnEpisodeEnterYaw = 8f;
    [Min(0f)] public float turnEpisodeExitYaw = 3f;
    [Min(0f)] public float turnEpisodeExitDelay = 0.35f;
    [Min(1f)] public float maxReferenceYawSpeed = 120f;
    [Min(0f)] public float minimumEpisodeCueSpeed = 12f;
    [Min(0.001f)] public float visualYawFilterTime = 0.08f;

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
    public float visualYawDegreesPerSecond;
    public float filteredVisualYawDegreesPerSecond;
    public bool cueGateOpen;
    public float straightExitTimer;
    public bool signFlipHolding;
    public float cueDirectionSign;
    public float cueYawDegreesPerSecond;
    [Range(0f, 1f)] public float cueNormalizedIntensity;
    public string cueLabel;

    private float currentSignedCueSpeed;
    private float flipHoldTimer;
    private float pendingDirectionSign;
    private bool pendingDirectionValid;

    private void Update()
    {
        if (rideMotion == null)
            return;

        float dt = Application.isPlaying ? Time.deltaTime : 0.016f;
        if (dt <= 0f)
            dt = 0.016f;

        visualYawDegreesPerSecond = rideMotion.currentYawDegreesPerSecond;
        float visualBlend = 1f - Mathf.Exp(-dt / Mathf.Max(0.001f, visualYawFilterTime));
        filteredVisualYawDegreesPerSecond = Mathf.Lerp(filteredVisualYawDegreesPerSecond, visualYawDegreesPerSecond, visualBlend);

        CueMode resolvedMode = ResolveMode(rideMotion.currentNormalizedTime, out float intensityMultiplier);
        activeMode = resolvedMode;

        float absFilteredYaw = Mathf.Abs(filteredVisualYawDegreesPerSecond);
        UpdateTurnEpisodeState(resolvedMode, absFilteredYaw, dt);

        float desiredDirectionSign = 0f;
        float desiredCueSpeed = 0f;
        cueLabel = "NH";

        if (cueGateOpen)
        {
            switch (resolvedMode)
            {
                case CueMode.VestibularOpposeMatched:
                    desiredDirectionSign = -ResolveStableSign(filteredVisualYawDegreesPerSecond, currentSignedCueSpeed);
                    desiredCueSpeed = Mathf.Max(minimumEpisodeCueSpeed, absFilteredYaw);
                    cueLabel = "VO-1";
                    break;

                case CueMode.VisualReinforceDouble:
                    desiredDirectionSign = ResolveStableSign(filteredVisualYawDegreesPerSecond, currentSignedCueSpeed);
                    desiredCueSpeed = Mathf.Max(minimumEpisodeCueSpeed, absFilteredYaw * 2f);
                    cueLabel = "VS-2";
                    break;
            }
        }

        desiredCueSpeed = Mathf.Clamp(desiredCueSpeed, 0f, maxReferenceYawSpeed);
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
                float releaseTarget = 0f;
                float scaledReleaseTime = releaseTime / Mathf.Max(0.01f, signFlipReleaseScale);
                currentSignedCueSpeed = DampSigned(currentSignedCueSpeed, releaseTarget, attackTime, scaledReleaseTime, dt);
                FinalizeReadOnly(intensityMultiplier);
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
        FinalizeReadOnly(intensityMultiplier);
    }

    private void FinalizeReadOnly(float intensityMultiplier)
    {
        cueYawDegreesPerSecond = Mathf.Abs(currentSignedCueSpeed);
        cueDirectionSign = cueYawDegreesPerSecond > 0.001f ? Mathf.Sign(currentSignedCueSpeed) : 0f;

        float targetIntensity = cueYawDegreesPerSecond <= 0.001f
            ? 0f
            : Mathf.InverseLerp(turnEpisodeExitYaw, maxReferenceYawSpeed, cueYawDegreesPerSecond);

        if (targetIntensity > 0f)
        {
            targetIntensity = Mathf.Pow(targetIntensity, intensityGamma);
            targetIntensity = Mathf.Max(minimumEpisodeIntensity, targetIntensity);
            targetIntensity *= intensityMultiplier;
        }

        cueNormalizedIntensity = Mathf.Clamp01(targetIntensity);
        if (cueDirectionSign == 0f)
            cueLabel = "NH";
    }

    private void UpdateTurnEpisodeState(CueMode resolvedMode, float absFilteredYaw, float dt)
    {
        if (resolvedMode == CueMode.None)
        {
            cueGateOpen = false;
            straightExitTimer = 0f;
            return;
        }

        if (!cueGateOpen)
        {
            if (absFilteredYaw >= turnEpisodeEnterYaw)
            {
                cueGateOpen = true;
                straightExitTimer = 0f;
            }
        }
        else
        {
            if (absFilteredYaw <= turnEpisodeExitYaw)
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

    private void OnValidate()
    {
        turnEpisodeEnterYaw = Mathf.Max(0f, turnEpisodeEnterYaw);
        turnEpisodeExitYaw = Mathf.Clamp(turnEpisodeExitYaw, 0f, turnEpisodeEnterYaw);
        turnEpisodeExitDelay = Mathf.Max(0f, turnEpisodeExitDelay);
        visualYawFilterTime = Mathf.Max(0.001f, visualYawFilterTime);
        attackTime = Mathf.Max(0.001f, attackTime);
        releaseTime = Mathf.Max(0.001f, releaseTime);
        signFlipHoldTime = Mathf.Max(0f, signFlipHoldTime);
        signFlipReleaseScale = Mathf.Max(0.01f, signFlipReleaseScale);
        minimumEpisodeCueSpeed = Mathf.Max(0f, minimumEpisodeCueSpeed);
        maxReferenceYawSpeed = Mathf.Max(1f, maxReferenceYawSpeed);
        intensityGamma = Mathf.Max(0.01f, intensityGamma);
    }
}
