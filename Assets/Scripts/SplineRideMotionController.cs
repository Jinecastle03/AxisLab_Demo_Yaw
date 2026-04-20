using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

[ExecuteAlways]
public class SplineRideMotionController : MonoBehaviour
{
    public enum LaunchPhase
    {
        None,
        InitialBrakingToStop,
        InitialHolding,
        InitialReleased,
        BrakingToStop,
        Holding,
        Launching,
        Completed
    }

    [Header("References")]
    public SplineContainer splineContainer;
    public Transform riderRoot;
    public SplineRideSectionProfile sectionProfile;

    [Header("Playback")]
    public bool startOnPlay = false;
    public bool loop = false;

    [Header("Hybrid Speed")]
    [Min(0.1f)] public float baseSpeed = 24f;
    [Min(0f)] public float downhillSpeedGain = 72f;
    [Min(0f)] public float uphillSpeedLoss = 5f;
    [Min(0f)] public float curvatureSpeedLoss = 0.12f;
    [Min(0f)] public float targetSpeedSmoothing = 18f;
    [Min(0f)] public float accelerationLimit = 34f;
    [Min(0f)] public float brakingLimit = 46f;
    [Min(0.1f)] public float minSpeed = 12f;
    [Min(0.1f)] public float maxSpeed = 58f;
    [Min(0f)] public float previewHybridSpeed = 24f;

    [Header("Midcourse Launch")]
    public bool enableMidcourseLaunch = false;
    [Range(0f, 1f)] public float stopZoneStartT = 0.29f;
    [Range(0f, 1f)] public float stopZoneLockT = 0.34f;
    [Min(0f)] public float stopSpeedThreshold = 0.5f;
    [Min(0f)] public float holdDuration = 3.2f;
    [Min(0.1f)] public float launchTargetSpeed = 48f;
    [Min(0f)] public float launchAcceleration = 64f;
    [Min(0f)] public float launchSustainDuration = 9f;
    [Min(0f)] public float launchSpeedBlend = 1f;
    [Min(0f)] public float postLaunchCruiseBoost = 20f;
    [Range(0f, 1f)] public float postLaunchCurvaturePenaltyScale = 0.18f;

    [Header("Initial Drop Hold")]
    public bool enableInitialLift = false;
    [Min(0.1f)] public float initialLiftSpeed = 5.5f;
    [Min(0f)] public float initialLiftAcceleration = 4f;
    public bool enableInitialDropHold = false;
    [Range(0f, 1f)] public float initialHoldStartT = 0.12f;
    [Range(0f, 1f)] public float initialHoldLockT = 0.145f;
    [Min(0f)] public float initialHoldDuration = 3.2f;
    [Min(0f)] public float initialStopSpeedThreshold = 0.35f;
    [Min(0f)] public float postDropReleaseBoost = 8f;
    [Min(0f)] public float postDropReleaseDuration = 4f;

    [Header("Soft Stop")]
    [Min(0.0001f)] public float initialSoftStopRangeT = 0.012f;
    [Min(0.0001f)] public float midcourseSoftStopRangeT = 0.012f;
    [Min(0f)] public float stopApproachSpeed = 1.2f;
    [Min(0f)] public float stopSnapDistanceT = 0.00035f;
    [Min(0f)] public float stopDampingExponent = 1.75f;

    [Header("Launch Audio")]
    public AudioSource launchAudioSource;
    public AudioClip countdownBeepClip;
    public AudioClip launchClip;
    [Min(0f)] public float countdownBeepLeadTime = 3f;
    public AudioClip countOneClip;
    public AudioClip countTwoClip;
    public AudioClip countThreeClip;

    [Header("Pose")]
    public bool orientToTrack = true;
    public bool applyInEditMode = true;
    public bool wrapXrRigWithPoseParent = true;
    public Vector3 localPositionOffset;
    public Vector3 localRotationOffset;

    [Header("Motion Emphasis")]
    [Min(1f)] public float pitchSectionAngularVelocityMultiplier = 2.8f;

    [Header("Sampling")]
    [Min(0.0001f)] public float forwardLookAhead = 0.0025f;

    [Header("Preview")]
    [Range(0f, 1f)] public float previewNormalizedTime;

    [Header("Pose Timing")]
    public bool applyPoseInLateUpdate = true;

    [Header("Read Only")]
    [Range(0f, 1f)] public float currentNormalizedTime;
    public SplineRideSectionProfile.RideSection currentSection;
    [Range(0f, 1f)] public float currentSectionProgress;
    public float currentYawDegreesPerSecond;
    public float currentRollDegreesPerSecond;
    public float currentPitchDegreesPerSecond;
    public float currentWorldSpeed;
    public float currentTargetSpeed;
    public float approximateSplineLength;
    public LaunchPhase launchPhase;
    public float launchPhaseTimer;
    public int countdownBeepsRemaining;
    public int countdownPulseSerial;
    public int lastCountdownPulseNumber;

    private Vector3 previousPosition;
    private Vector3 previousFlatForward = Vector3.forward;
    
    // [버그 수정] 순수 스플라인 베이스 업 벡터를 분리하여 저장 (무한 회전 피드백 루프 차단)
    private Vector3 previousBaseUp = Vector3.up;
    private Vector3 lastSampledBaseUp = Vector3.up;

    private Quaternion previousRotation = Quaternion.identity;
    private bool hasPreviousPose;
    private float currentSpeed;
    private float nextCountdownBeepTime;
    private int initialCountdownBeeps;
    private float postDropReleaseTimer;
    private bool hasPendingPose;
    private float pendingPoseNormalizedTime;
    private float pendingPoseDeltaTime;
    private Transform runtimePoseRoot;
    private bool isRidePlaying;
    private bool runtimePlaybackInitialized;

    private void Update()
    {
        if (splineContainer == null)
            splineContainer = GetComponent<SplineContainer>();
        if (sectionProfile == null)
            sectionProfile = GetComponent<SplineRideSectionProfile>();
        if (riderRoot == null)
            riderRoot = transform;

        if (splineContainer == null || splineContainer.Spline == null || splineContainer.Spline.Count < 2)
            return;

        if (!Application.isPlaying)
        {
            if (!applyInEditMode) return;
            currentNormalizedTime = previewNormalizedTime;
            currentSpeed = previewHybridSpeed;
            currentTargetSpeed = previewHybridSpeed;
            currentWorldSpeed = previewHybridSpeed;
            launchPhase = LaunchPhase.None;
            postDropReleaseTimer = 0f;
            QueuePose(previewNormalizedTime, 0f);
            FlushQueuedPose();
            return;
        }

        InitializeRuntimePlaybackIfNeeded();

        if (!isRidePlaying)
            return;

        float normalizedDelta = GetHybridProgressDelta(Time.deltaTime);

        currentNormalizedTime += normalizedDelta;

        if (loop)
            currentNormalizedTime = Mathf.Repeat(currentNormalizedTime, 1f);
        else
            currentNormalizedTime = Mathf.Clamp01(currentNormalizedTime);

        QueuePose(currentNormalizedTime, Time.deltaTime);

        if (!applyPoseInLateUpdate)
            FlushQueuedPose();
    }

    public void SetNormalizedTime(float normalizedTime)
    {
        currentNormalizedTime = loop ? Mathf.Repeat(normalizedTime, 1f) : Mathf.Clamp01(normalizedTime);
        QueuePose(currentNormalizedTime, 0f);

        if (!Application.isPlaying || !applyPoseInLateUpdate)
            FlushQueuedPose();
    }

    public void PlayRide()
    {
        if (Application.isPlaying)
            InitializeRuntimePlaybackIfNeeded();

        isRidePlaying = true;
    }

    public void PauseRide()
    {
        isRidePlaying = false;
    }

    public void ResetRide()
    {
        if (Application.isPlaying)
        {
            ResetPlaybackState();
            QueuePose(0f, 0f);
            if (!applyPoseInLateUpdate)
                FlushQueuedPose();
            return;
        }

        previewNormalizedTime = 0f;
        currentNormalizedTime = 0f;
        currentSpeed = previewHybridSpeed;
        currentTargetSpeed = previewHybridSpeed;
        currentWorldSpeed = 0f;
        launchPhase = LaunchPhase.None;
        postDropReleaseTimer = 0f;
        QueuePose(0f, 0f);
        FlushQueuedPose();
    }

    private void LateUpdate()
    {
        if (!Application.isPlaying || !applyPoseInLateUpdate)
            return;

        FlushQueuedPose();
    }

    private void InitializeRuntimePlaybackIfNeeded()
    {
        if (runtimePlaybackInitialized)
            return;

        runtimePlaybackInitialized = true;
        ResetPlaybackState();
        QueuePose(0f, 0f);
        if (!applyPoseInLateUpdate)
            FlushQueuedPose();
        isRidePlaying = startOnPlay;
    }

    public SplineRideSamplingUtility.FrameSample EvaluateCurrentFrame()
    {
        return EvaluateFrame(currentNormalizedTime);
    }

    public SplineRideSamplingUtility.FrameSample EvaluateFrame(float normalizedTime)
    {
        Vector3 fallback = hasPreviousPose && previousFlatForward.sqrMagnitude > 1e-5f
            ? previousFlatForward
            : transform.forward;
            
        // [버그 수정] 이전 프레임의 왜곡된 회전값이 아닌, 순수 스플라인 기준의 업 벡터를 시드로 사용
        Vector3 fallbackUp = hasPreviousPose && previousBaseUp.sqrMagnitude > 1e-5f
            ? previousBaseUp
            : transform.up;

        SplineRideSamplingUtility.FrameSample frame = SplineRideSamplingUtility.EvaluateFrame(
            splineContainer,
            normalizedTime,
            forwardLookAhead,
            fallback,
            fallbackUp);

        // 회전 (Roll)이 적용되기 전의 순수 업 벡터를 저장
        lastSampledBaseUp = frame.up;

        return ApplySectionTrackRoll(frame, normalizedTime);
    }

    private float GetHybridProgressDelta(float deltaTime)
    {
        EnsureApproximateSplineLength();
        if (approximateSplineLength <= 0.001f)
            return 0f;

        SplineRideSamplingUtility.FrameSample frame = EvaluateFrame(currentNormalizedTime);
        float slope = -frame.forward.y;
        float downhillComponent = Mathf.Max(0f, slope) * downhillSpeedGain;
        float uphillComponent = Mathf.Max(0f, -slope) * uphillSpeedLoss;
        float curvaturePenaltyScale = IsHighSpeedLaunchSection() ? postLaunchCurvaturePenaltyScale : 1f;
        float curvaturePenalty = Mathf.Abs(frame.curvature) * curvatureSpeedLoss * curvaturePenaltyScale;

        float rawTargetSpeed = baseSpeed + downhillComponent - uphillComponent - curvaturePenalty;
        if (launchPhase == LaunchPhase.InitialReleased && postDropReleaseTimer > 0f)
            rawTargetSpeed += postDropReleaseBoost;
        if (IsHighSpeedLaunchSection())
            rawTargetSpeed += postLaunchCruiseBoost;
        rawTargetSpeed = Mathf.Clamp(rawTargetSpeed, minSpeed, maxSpeed);
        rawTargetSpeed = ApplyInitialLiftState(rawTargetSpeed);

        float initialMaxAllowedDelta;
        rawTargetSpeed = ApplyInitialDropHoldState(rawTargetSpeed, deltaTime, out initialMaxAllowedDelta);

        float midcourseMaxAllowedDelta;
        rawTargetSpeed = ApplyMidcourseLaunchState(rawTargetSpeed, deltaTime, out midcourseMaxAllowedDelta);

        float maxAllowedDelta = Mathf.Min(initialMaxAllowedDelta, midcourseMaxAllowedDelta);

        float targetBlend = 1f - Mathf.Exp(-targetSpeedSmoothing * deltaTime);
        currentTargetSpeed = Mathf.Lerp(currentTargetSpeed <= 0f ? rawTargetSpeed : currentTargetSpeed, rawTargetSpeed, targetBlend);

        float moveRate = currentTargetSpeed > currentSpeed ? accelerationLimit : brakingLimit;
        if (IsInitialLiftSection())
            moveRate = initialLiftAcceleration;
        if (launchPhase == LaunchPhase.Launching)
            moveRate = Mathf.Max(moveRate, launchAcceleration);

        currentSpeed = Mathf.MoveTowards(currentSpeed, currentTargetSpeed, moveRate * deltaTime);
        float minimumAllowedSpeed = IsInitialSlowZone() ? 0f : minSpeed;
        currentSpeed = Mathf.Clamp(currentSpeed, minimumAllowedSpeed, maxSpeed);

        float normalizedDelta = currentSpeed / approximateSplineLength * deltaTime;
        if (float.IsFinite(maxAllowedDelta))
            normalizedDelta = Mathf.Min(normalizedDelta, Mathf.Max(0f, maxAllowedDelta));

        return normalizedDelta;
    }

    private float ApplyInitialLiftState(float rawTargetSpeed)
    {
        if (!IsInitialLiftSection())
            return rawTargetSpeed;

        return Mathf.Min(rawTargetSpeed, initialLiftSpeed);
    }

    private float ApplySoftStopProfile(
        float rawTargetSpeed,
        float distanceToLock,
        float softRangeT,
        out float maxAllowedDelta)
    {
        maxAllowedDelta = float.PositiveInfinity;

        if (distanceToLock <= 0f)
        {
            maxAllowedDelta = 0f;
            return 0f;
        }

        maxAllowedDelta = distanceToLock;

        if (distanceToLock >= softRangeT)
            return rawTargetSpeed;

        float normalized = Mathf.Clamp01(distanceToLock / Mathf.Max(softRangeT, 0.0001f));
        float eased = Mathf.Pow(normalized, stopDampingExponent);
        float shapedApproachSpeed = Mathf.Lerp(0f, stopApproachSpeed, eased);
        return Mathf.Max(rawTargetSpeed, shapedApproachSpeed);
    }

    private float ApplyInitialDropHoldState(float rawTargetSpeed, float deltaTime, out float maxAllowedDelta)
    {
        maxAllowedDelta = float.PositiveInfinity;

        if (!enableInitialDropHold)
            return rawTargetSpeed;

        if (launchPhase == LaunchPhase.InitialReleased)
        {
            postDropReleaseTimer = Mathf.Max(0f, postDropReleaseTimer - deltaTime);
            return rawTargetSpeed;
        }

        if (launchPhase == LaunchPhase.None && currentNormalizedTime >= initialHoldStartT)
        {
            launchPhase = LaunchPhase.InitialBrakingToStop;
            launchPhaseTimer = 0f;
            countdownBeepsRemaining = 3;
            initialCountdownBeeps = 3;
            nextCountdownBeepTime = initialHoldDuration;
            lastCountdownPulseNumber = 0;
        }

        float distanceToLock = initialHoldLockT - currentNormalizedTime;

        switch (launchPhase)
        {
            case LaunchPhase.InitialBrakingToStop:
            {
                rawTargetSpeed = ApplySoftStopProfile(
                    rawTargetSpeed: 0f,
                    distanceToLock: distanceToLock,
                    softRangeT: initialSoftStopRangeT,
                    maxAllowedDelta: out maxAllowedDelta);

                if (distanceToLock <= stopSnapDistanceT && currentSpeed <= initialStopSpeedThreshold)
                {
                    currentNormalizedTime = initialHoldLockT;
                    currentSpeed = 0f;
                    currentTargetSpeed = 0f;
                    launchPhase = LaunchPhase.InitialHolding;
                    launchPhaseTimer = initialHoldDuration;
                    countdownBeepsRemaining = 3;
                    initialCountdownBeeps = 3;
                    nextCountdownBeepTime = initialHoldDuration;
                    lastCountdownPulseNumber = 0;
                }

                break;
            }

            case LaunchPhase.InitialHolding:
            {
                currentNormalizedTime = initialHoldLockT;
                currentSpeed = 0f;
                currentTargetSpeed = 0f;
                rawTargetSpeed = 0f;
                maxAllowedDelta = 0f;

                launchPhaseTimer = Mathf.Max(0f, launchPhaseTimer - deltaTime);
                HandleCountdownAudio();

                if (launchPhaseTimer <= 0f)
                {
                    launchPhase = LaunchPhase.InitialReleased;
                    launchPhaseTimer = 0f;
                    postDropReleaseTimer = postDropReleaseDuration;
                    if (launchAudioSource != null && launchClip != null)
                        launchAudioSource.PlayOneShot(launchClip);
                }

                break;
            }
        }

        return rawTargetSpeed;
    }

    private float ApplyMidcourseLaunchState(float rawTargetSpeed, float deltaTime, out float maxAllowedDelta)
    {
        maxAllowedDelta = float.PositiveInfinity;

        if (enableInitialDropHold && launchPhase != LaunchPhase.InitialReleased && launchPhase != LaunchPhase.Completed &&
            launchPhase != LaunchPhase.BrakingToStop && launchPhase != LaunchPhase.Holding && launchPhase != LaunchPhase.Launching)
            return rawTargetSpeed;

        if (!enableMidcourseLaunch)
        {
            if (launchPhase == LaunchPhase.Completed)
                launchPhase = LaunchPhase.InitialReleased;
            return rawTargetSpeed;
        }

        if (launchPhase == LaunchPhase.Completed || launchPhase == LaunchPhase.InitialBrakingToStop || launchPhase == LaunchPhase.InitialHolding)
            return rawTargetSpeed;

        float distanceToLock = stopZoneLockT - currentNormalizedTime;

        if ((launchPhase == LaunchPhase.None || launchPhase == LaunchPhase.InitialReleased) && currentNormalizedTime >= stopZoneStartT)
        {
            launchPhase = LaunchPhase.BrakingToStop;
            launchPhaseTimer = 0f;
            countdownBeepsRemaining = Mathf.CeilToInt(countdownBeepLeadTime);
            initialCountdownBeeps = countdownBeepsRemaining;
            nextCountdownBeepTime = holdDuration;
        }

        switch (launchPhase)
        {
            case LaunchPhase.BrakingToStop:
            {
                rawTargetSpeed = ApplySoftStopProfile(
                    rawTargetSpeed: 0f,
                    distanceToLock: distanceToLock,
                    softRangeT: midcourseSoftStopRangeT,
                    maxAllowedDelta: out maxAllowedDelta);

                if (distanceToLock <= stopSnapDistanceT && currentSpeed <= stopSpeedThreshold)
                {
                    currentNormalizedTime = stopZoneLockT;
                    currentSpeed = 0f;
                    currentTargetSpeed = 0f;
                    launchPhase = LaunchPhase.Holding;
                    launchPhaseTimer = holdDuration;
                    countdownBeepsRemaining = Mathf.CeilToInt(countdownBeepLeadTime);
                    initialCountdownBeeps = countdownBeepsRemaining;
                    nextCountdownBeepTime = holdDuration;
                }

                break;
            }

            case LaunchPhase.Holding:
            {
                currentNormalizedTime = stopZoneLockT;
                currentSpeed = 0f;
                currentTargetSpeed = 0f;
                rawTargetSpeed = 0f;
                maxAllowedDelta = 0f;

                launchPhaseTimer = Mathf.Max(0f, launchPhaseTimer - deltaTime);
                HandleCountdownAudio();

                if (launchPhaseTimer <= 0f)
                {
                    launchPhase = LaunchPhase.Launching;
                    launchPhaseTimer = 0f;
                    if (launchAudioSource != null && launchClip != null)
                        launchAudioSource.PlayOneShot(launchClip);
                }

                break;
            }

            case LaunchPhase.Launching:
            {
                launchPhaseTimer += deltaTime;
                float launchTarget = Mathf.Clamp(launchTargetSpeed, minSpeed, maxSpeed);
                rawTargetSpeed = Mathf.Lerp(rawTargetSpeed, Mathf.Max(rawTargetSpeed, launchTarget), launchSpeedBlend);

                if (launchPhaseTimer >= launchSustainDuration)
                {
                    launchPhase = LaunchPhase.Completed;
                    launchPhaseTimer = 0f;
                }

                break;
            }
        }

        return rawTargetSpeed;
    }

    private bool IsHighSpeedLaunchSection()
    {
        if (!enableMidcourseLaunch)
            return false;

        return launchPhase == LaunchPhase.Launching || launchPhase == LaunchPhase.Completed;
    }

    private bool IsInitialLiftSection()
    {
        return enableInitialLift && enableInitialDropHold && launchPhase == LaunchPhase.None && currentNormalizedTime < initialHoldStartT;
    }

    private bool IsInitialSlowZone()
    {
        return IsInitialLiftSection()
            || launchPhase == LaunchPhase.InitialBrakingToStop
            || launchPhase == LaunchPhase.InitialHolding
            || launchPhase == LaunchPhase.BrakingToStop
            || launchPhase == LaunchPhase.Holding;
    }

    private void HandleCountdownAudio()
    {
        if (launchAudioSource == null || countdownBeepsRemaining <= 0)
            return;

        while (countdownBeepsRemaining > 0 && launchPhaseTimer <= nextCountdownBeepTime)
        {
            int clipOrder = initialCountdownBeeps - countdownBeepsRemaining + 1;
            AudioClip clipToPlay = clipOrder switch
            {
                1 => countOneClip != null ? countOneClip : countdownBeepClip,
                2 => countTwoClip != null ? countTwoClip : countdownBeepClip,
                3 => countThreeClip != null ? countThreeClip : countdownBeepClip,
                _ => countdownBeepClip
            };

            if (clipToPlay != null)
                launchAudioSource.PlayOneShot(clipToPlay);

            lastCountdownPulseNumber = clipOrder;
            countdownPulseSerial++;
            countdownBeepsRemaining--;
            nextCountdownBeepTime -= 1f;
        }
    }

    private void EnsureApproximateSplineLength()
    {
        if (approximateSplineLength > 0.001f)
            return;

        approximateSplineLength = CalculateApproximateSplineLength();
    }

    private float CalculateApproximateSplineLength()
    {
        if (splineContainer == null || splineContainer.Spline == null || splineContainer.Spline.Count < 2)
            return 0f;

        List<SplineRideSamplingUtility.FrameSample> frames = SplineRideSamplingUtility.BuildFrames(
            splineContainer,
            new SplineRideSamplingUtility.SamplingSettings
            {
                samplesPerCurve = Mathf.Max(12, Mathf.CeilToInt(1f / Mathf.Max(forwardLookAhead, 0.0005f))),
                closedSpline = loop,
                autoBanking = false,
                bankStrength = 0f,
                maxBankAngle = 0f,
                bankingSmoothing = 0f
            });

        if (frames.Count == 0)
            return 0f;

        return frames[^1].distance > 0f ? frames[^1].distance : 0f;
    }

    private void ResetPlaybackState()
    {
        isRidePlaying = false;
        currentNormalizedTime = 0f;
        currentSection = SplineRideSectionProfile.RideSection.None;
        currentSectionProgress = 0f;
        currentYawDegreesPerSecond = 0f;
        currentRollDegreesPerSecond = 0f;
        currentPitchDegreesPerSecond = 0f;
        currentWorldSpeed = 0f;
        currentTargetSpeed = previewHybridSpeed;
        currentSpeed = previewHybridSpeed;
        approximateSplineLength = 0f;
        launchPhase = LaunchPhase.None;
        launchPhaseTimer = 0f;
        countdownBeepsRemaining = 0;
        countdownPulseSerial = 0;
        lastCountdownPulseNumber = 0;
        nextCountdownBeepTime = 0f;
        initialCountdownBeeps = 0;
        postDropReleaseTimer = 0f;
        previousPosition = Vector3.zero;
        previousFlatForward = Vector3.forward;
        previousBaseUp = Vector3.up;
        lastSampledBaseUp = Vector3.up;
        previousRotation = Quaternion.identity;
        hasPreviousPose = false;
        hasPendingPose = false;
        pendingPoseNormalizedTime = 0f;
        pendingPoseDeltaTime = 0f;

        if (launchAudioSource != null)
            launchAudioSource.Stop();
    }

    private void ApplyPose(float normalizedTime, float deltaTime)
    {
        if (riderRoot == null)
            riderRoot = transform;

        Transform poseTarget = GetPoseTarget();
        SplineRideSamplingUtility.FrameSample frame = EvaluateFrame(normalizedTime);
        ResolveSectionState(normalizedTime);
        Vector3 worldPosition = frame.position
            + frame.right * localPositionOffset.x
            + frame.up * localPositionOffset.y
            + frame.forward * localPositionOffset.z;

        poseTarget.position = worldPosition;

        if (orientToTrack)
        {
            Quaternion trackRotation = Quaternion.LookRotation(frame.forward, frame.up);
            poseTarget.rotation = trackRotation * Quaternion.Euler(localRotationOffset);
        }

        Quaternion currentRotation = orientToTrack
            ? poseTarget.rotation
            : Quaternion.LookRotation(frame.forward, frame.up) * Quaternion.Euler(localRotationOffset);

        Vector3 flatForward = Vector3.ProjectOnPlane(frame.forward, Vector3.up).normalized;

        if (Application.isPlaying && deltaTime > 0f && hasPreviousPose)
        {
            float measuredSpeed = Vector3.Distance(previousPosition, worldPosition) / deltaTime;
            currentWorldSpeed = currentSpeed > 0f ? currentSpeed : measuredSpeed;

            if (flatForward.sqrMagnitude > 1e-5f && previousFlatForward.sqrMagnitude > 1e-5f)
                currentYawDegreesPerSecond = Vector3.SignedAngle(previousFlatForward, flatForward, Vector3.up) / deltaTime;
            else
                currentYawDegreesPerSecond = 0f;

            Vector3 angularVelocity = GetAngularVelocityDegrees(previousRotation, currentRotation, deltaTime);
            currentRollDegreesPerSecond = Vector3.Dot(angularVelocity, frame.forward);
            currentPitchDegreesPerSecond = Vector3.Dot(angularVelocity, frame.right);

            if (currentSection == SplineRideSectionProfile.RideSection.Pitch)
                currentPitchDegreesPerSecond *= pitchSectionAngularVelocityMultiplier;
        }
        else
        {
            currentWorldSpeed = 0f;
            currentYawDegreesPerSecond = 0f;
            currentRollDegreesPerSecond = 0f;
            currentPitchDegreesPerSecond = 0f;
        }

        previousPosition = worldPosition;
        previousFlatForward = flatForward.sqrMagnitude > 1e-5f ? flatForward : previousFlatForward;
        
        // [버그 수정] 다음 프레임을 위해 저장할 때, 회전이 누적되지 않은 순수 스플라인 방향(lastSampledBaseUp)을 저장
        previousBaseUp = lastSampledBaseUp.sqrMagnitude > 1e-5f ? lastSampledBaseUp : previousBaseUp;
        
        previousRotation = currentRotation;
        hasPreviousPose = true;
    }

    private Transform GetPoseTarget()
    {
        if (riderRoot == null)
            riderRoot = transform;

        if (!wrapXrRigWithPoseParent || !Application.isPlaying || !ShouldWrapRiderRoot(riderRoot))
            return riderRoot;

        if (runtimePoseRoot == null)
            runtimePoseRoot = CreateRuntimePoseRoot(riderRoot);

        return runtimePoseRoot != null ? runtimePoseRoot : riderRoot;
    }

    private static bool ShouldWrapRiderRoot(Transform target)
    {
        if (target == null)
            return false;

        if (target.name.IndexOf("OVRCameraRig", System.StringComparison.OrdinalIgnoreCase) >= 0)
            return true;

        if (target.Find("TrackingSpace") != null)
            return true;

        if (target.Find("TrackingSpace/CenterEyeAnchor") != null)
            return true;

        Component[] components = target.GetComponents<Component>();
        for (int i = 0; i < components.Length; i++)
        {
            Component component = components[i];
            if (component == null)
                continue;

            string typeName = component.GetType().Name;
            if (typeName.IndexOf("OVRCameraRig", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                typeName.IndexOf("XROrigin", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }

        return false;
    }

    private static Transform CreateRuntimePoseRoot(Transform target)
    {
        Transform originalParent = target.parent;
        GameObject wrapperObject = new(target.name + "_RidePoseRoot");
        Transform wrapper = wrapperObject.transform;

        wrapper.SetParent(originalParent, false);
        wrapper.localPosition = target.localPosition;
        wrapper.localRotation = target.localRotation;
        wrapper.localScale = target.localScale;

        target.SetParent(wrapper, false);
        target.localPosition = Vector3.zero;
        target.localRotation = Quaternion.identity;
        target.localScale = Vector3.one;

        return wrapper;
    }

    private void QueuePose(float normalizedTime, float deltaTime)
    {
        pendingPoseNormalizedTime = normalizedTime;
        pendingPoseDeltaTime = deltaTime;
        hasPendingPose = true;
    }

    private void FlushQueuedPose()
    {
        if (!hasPendingPose)
            return;

        hasPendingPose = false;
        ApplyPose(pendingPoseNormalizedTime, pendingPoseDeltaTime);
    }

    private SplineRideSamplingUtility.FrameSample ApplySectionTrackRoll(
        SplineRideSamplingUtility.FrameSample frame,
        float normalizedTime)
    {
        if (sectionProfile == null)
            return frame;

        float rollDegrees = sectionProfile.EvaluateTrackRollDegrees(normalizedTime);
        if (Mathf.Abs(rollDegrees) <= 0.001f)
            return frame;

        Quaternion rollRotation = Quaternion.AngleAxis(rollDegrees, frame.forward);
        frame.right = rollRotation * frame.right;
        frame.up = rollRotation * frame.up;
        frame.bankAngle += rollDegrees;
        return frame;
    }

    private void ResolveSectionState(float normalizedTime)
    {
        if (sectionProfile == null)
        {
            currentSection = SplineRideSectionProfile.RideSection.None;
            currentSectionProgress = 0f;
            return;
        }

        currentSectionProgress = sectionProfile.GetSectionProgress(normalizedTime, out SplineRideSectionProfile.RideSection section);
        currentSection = section;
    }

    private static Vector3 GetAngularVelocityDegrees(Quaternion previous, Quaternion current, float deltaTime)
    {
        if (deltaTime <= 0f)
            return Vector3.zero;

        Quaternion delta = current * Quaternion.Inverse(previous);
        if (delta.w < 0f)
        {
            delta.x = -delta.x;
            delta.y = -delta.y;
            delta.z = -delta.z;
            delta.w = -delta.w;
        }

        delta.ToAngleAxis(out float angleDegrees, out Vector3 axis);
        if (!float.IsFinite(angleDegrees) || axis.sqrMagnitude < 1e-6f)
            return Vector3.zero;

        if (angleDegrees > 180f)
            angleDegrees -= 360f;

        return axis.normalized * (angleDegrees / deltaTime);
    }

    private void OnValidate()
    {
        currentNormalizedTime = Mathf.Clamp01(currentNormalizedTime);
        previewNormalizedTime = Mathf.Clamp01(previewNormalizedTime);
        approximateSplineLength = 0f;
        stopZoneStartT = Mathf.Clamp01(stopZoneStartT);
        stopZoneLockT = Mathf.Clamp(stopZoneLockT, stopZoneStartT, 1f);
        initialHoldStartT = Mathf.Clamp01(initialHoldStartT);
        initialHoldLockT = Mathf.Clamp(initialHoldLockT, initialHoldStartT, 1f);
        initialLiftSpeed = Mathf.Max(0.1f, initialLiftSpeed);
        initialLiftAcceleration = Mathf.Max(0f, initialLiftAcceleration);
        initialHoldDuration = Mathf.Max(0f, initialHoldDuration);
        initialStopSpeedThreshold = Mathf.Max(0f, initialStopSpeedThreshold);
        postDropReleaseBoost = Mathf.Max(0f, postDropReleaseBoost);
        postDropReleaseDuration = Mathf.Max(0f, postDropReleaseDuration);
        initialSoftStopRangeT = Mathf.Max(0.0001f, initialSoftStopRangeT);
        midcourseSoftStopRangeT = Mathf.Max(0.0001f, midcourseSoftStopRangeT);
        stopApproachSpeed = Mathf.Max(0f, stopApproachSpeed);
        stopSnapDistanceT = Mathf.Max(0f, stopSnapDistanceT);
        stopDampingExponent = Mathf.Max(0.01f, stopDampingExponent);
        stopSpeedThreshold = Mathf.Max(0f, stopSpeedThreshold);
        holdDuration = Mathf.Max(0f, holdDuration);
        launchTargetSpeed = Mathf.Max(0.1f, launchTargetSpeed);
        launchAcceleration = Mathf.Max(0f, launchAcceleration);
        launchSustainDuration = Mathf.Max(0f, launchSustainDuration);
        launchSpeedBlend = Mathf.Clamp01(launchSpeedBlend);
        postLaunchCruiseBoost = Mathf.Max(0f, postLaunchCruiseBoost);
        postLaunchCurvaturePenaltyScale = Mathf.Clamp01(postLaunchCurvaturePenaltyScale);
        countdownBeepLeadTime = Mathf.Max(0f, countdownBeepLeadTime);
        pitchSectionAngularVelocityMultiplier = Mathf.Max(1f, pitchSectionAngularVelocityMultiplier);

        if (!Application.isPlaying && applyInEditMode && enabled)
        {
            QueuePose(previewNormalizedTime, 0f);
            FlushQueuedPose();
        }
    }

    private void Reset()
    {
        splineContainer = GetComponent<SplineContainer>();
        sectionProfile = GetComponent<SplineRideSectionProfile>();
        riderRoot = transform;
    }

    private void OnDisable()
    {
        hasPendingPose = false;
        isRidePlaying = false;
        runtimePlaybackInitialized = false;
    }
}
