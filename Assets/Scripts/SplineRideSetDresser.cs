using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

[ExecuteAlways]
public class SplineRideSetDresser : MonoBehaviour
{
    [Header("References")]
    public SplineContainer splineContainer;
    public Transform generatedRoot;

    [Header("Sampling")]
    [Min(8)] public int samplesPerCurve = 32;
    public bool closedSpline = false;
    public bool autoBanking = true;
    [Min(0f)] public float bankStrength = 120f;
    [Range(0f, 35f)] public float maxBankAngle = 14f;
    [Range(0f, 0.99f)] public float bankingSmoothing = 0.35f;
    public bool rebuildOnValidate = true;

    [Header("Track Reference")]
    [Min(0.5f)] public float trackWidth = 3.2f;
    [Min(0f)] public float edgeMargin = 1.1f;

    [Header("Portal Frames")]
    public bool generatePortals = true;
    [Min(4f)] public float portalSpacing = 22f;
    [Min(0f)] public float portalStartOffset = 6f;
    [Min(0f)] public float portalClearance = 2.8f;
    public Vector2 portalHeightRange = new(2.8f, 4.2f);
    [Min(0.05f)] public float portalBeamThickness = 0.28f;
    [Range(0.1f, 1f)] public float portalCrownWidthRatio = 0.4f;
    [Min(0f)] public float maxPortalSlopeAbs = 0.18f;
    [Min(0f)] public float maxPortalCurvature = 4f;
    public bool portalUseWorldUp = true;
    [Min(0f)] public float portalLightExclusionDistance = 4f;
    [Min(0f)] public float portalSupportExclusionDistance = 8f;

    [Header("Side Lights")]
    public bool generateSideLights = true;
    [Min(4f)] public float lightSpacing = 14f;
    [Min(0f)] public float lightStartOffset = 2f;
    [Min(0.05f)] public float lightSphereSize = 0.22f;
    [Min(0f)] public float lightLateralOffset = 3f;
    [Min(0f)] public float lightVerticalOffset = 1.05f;
    public bool alternateLightSides = true;
    public bool placeLightsOnBothSides = false;

    [Header("Supports")]
    public bool generateSupports = true;
    [Min(6f)] public float supportSpacing = 26f;
    [Min(0f)] public float supportStartOffset = 10f;
    [Min(0.05f)] public float supportRadius = 0.16f;
    [Min(0.5f)] public float fallbackSupportLength = 8f;
    public bool raycastSupports = true;
    public LayerMask supportGroundMask = ~0;
    [Min(0f)] public float supportTopInset = 0.2f;
    [Min(0f)] public float minSupportHeight = 2.5f;
    [Min(0f)] public float maxSupportSlopeAbs = 0.45f;
    [Min(0f)] public float supportLateralOffset = 3.2f;
    public bool alternateSupportSides = true;

    [Header("Materials")]
    public Material structureMaterial;
    public Material lightMaterial;

    [ContextMenu("Rebuild Ride Set Dressing")]
    public void RebuildSetDressing()
    {
        if (splineContainer == null || splineContainer.Spline == null || splineContainer.Spline.Count < 2)
        {
            Debug.LogWarning("SplineRideSetDresser needs a spline with at least two knots.");
            return;
        }

        EnsureGeneratedRoot();
        ClearGeneratedRoot();

        List<SplineRideSamplingUtility.FrameSample> frames = SplineRideSamplingUtility.BuildFrames(
            splineContainer,
            new SplineRideSamplingUtility.SamplingSettings
            {
                samplesPerCurve = samplesPerCurve,
                closedSpline = closedSpline,
                autoBanking = autoBanking,
                bankStrength = bankStrength,
                maxBankAngle = maxBankAngle,
                bankingSmoothing = bankingSmoothing
            });

        if (frames.Count < 2) return;

        List<float> portalDistances = generatePortals ? BuildPortals(frames) : null;

        if (generateSideLights)
            BuildLights(frames, portalDistances);

        if (generateSupports)
            BuildSupports(frames, portalDistances);
    }

    private List<float> BuildPortals(List<SplineRideSamplingUtility.FrameSample> frames)
    {
        float nextDistance = portalStartOffset;
        int index = 0;
        List<float> placedDistances = new();

        foreach (var frame in frames)
        {
            if (frame.distance < nextDistance)
                continue;

            if (!CanPlacePortal(frame))
                continue;

            nextDistance = frame.distance + portalSpacing;
            index++;

            float sideHalfWidth = trackWidth * 0.5f + edgeMargin;
            float crownHeight = Mathf.Lerp(
                portalHeightRange.x,
                portalHeightRange.y,
                Mathf.PerlinNoise(index * 0.21f, 0.37f));
            float crownHalfWidth = Mathf.Max(portalBeamThickness * 2f, sideHalfWidth * portalCrownWidthRatio);

            Vector3 portalUp = portalUseWorldUp ? Vector3.up : frame.up;
            Vector3 portalForward = GetPlanarForward(frame.forward);

            GameObject root = CreateContainer(
                "Portal_" + index,
                frame.position,
                Quaternion.LookRotation(portalForward, portalUp));

            Vector3 leftBottom = new(-sideHalfWidth, 0f, 0f);
            Vector3 leftTop = new(-sideHalfWidth, portalClearance, 0f);
            Vector3 rightBottom = new(sideHalfWidth, 0f, 0f);
            Vector3 rightTop = new(sideHalfWidth, portalClearance, 0f);
            Vector3 leftCrown = new(-crownHalfWidth, portalClearance + crownHeight, 0f);
            Vector3 rightCrown = new(crownHalfWidth, portalClearance + crownHeight, 0f);

            CreateBeamBetween(root.transform, "LeftColumn", leftBottom, leftTop, portalBeamThickness, structureMaterial);
            CreateBeamBetween(root.transform, "RightColumn", rightBottom, rightTop, portalBeamThickness, structureMaterial);
            CreateBeamBetween(root.transform, "LeftShoulder", leftTop, leftCrown, portalBeamThickness, structureMaterial);
            CreateBeamBetween(root.transform, "Crown", leftCrown, rightCrown, portalBeamThickness, structureMaterial);
            CreateBeamBetween(root.transform, "RightShoulder", rightCrown, rightTop, portalBeamThickness, structureMaterial);

            placedDistances.Add(frame.distance);
        }

        return placedDistances;
    }

    private void BuildLights(List<SplineRideSamplingUtility.FrameSample> frames, List<float> portalDistances)
    {
        float nextDistance = lightStartOffset;
        int index = 0;

        foreach (var frame in frames)
        {
            if (frame.distance < nextDistance)
                continue;

            if (IsNearAny(frame.distance, portalDistances, portalLightExclusionDistance))
                continue;

            nextDistance = frame.distance + lightSpacing;
            index++;

            Vector3 forward = GetPlanarForward(frame.forward);
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            Vector3 basePosition = frame.position + Vector3.up * lightVerticalOffset;

            GameObject root = CreateContainer("Light_" + index, frame.position, Quaternion.identity);

            if (placeLightsOnBothSides || !alternateLightSides || index % 2 == 0)
            {
                CreatePrimitivePart(root.transform, "LeftLight", PrimitiveType.Sphere,
                    basePosition - frame.position - right * lightLateralOffset,
                    Vector3.one * lightSphereSize, lightMaterial);
            }

            if (placeLightsOnBothSides || !alternateLightSides || index % 2 == 1)
            {
                CreatePrimitivePart(root.transform, "RightLight", PrimitiveType.Sphere,
                    basePosition - frame.position + right * lightLateralOffset,
                    Vector3.one * lightSphereSize, lightMaterial);
            }
        }
    }

    private void BuildSupports(List<SplineRideSamplingUtility.FrameSample> frames, List<float> portalDistances)
    {
        float nextDistance = supportStartOffset;
        int index = 0;

        foreach (var frame in frames)
        {
            if (frame.distance < nextDistance)
                continue;

            if (Mathf.Abs(frame.forward.y) > maxSupportSlopeAbs)
                continue;

            if (IsNearAny(frame.distance, portalDistances, portalSupportExclusionDistance))
                continue;

            Vector3 planarForward = GetPlanarForward(frame.forward);
            Vector3 planarRight = Vector3.Cross(Vector3.up, planarForward).normalized;
            if (planarRight.sqrMagnitude < 1e-5f)
                planarRight = frame.right;

            float sideSign = (!alternateSupportSides || index % 2 == 0) ? -1f : 1f;
            Vector3 topPoint = frame.position + planarRight * supportLateralOffset * sideSign - frame.up * supportTopInset;
            Vector3 bottomPoint = topPoint - Vector3.up * fallbackSupportLength;

            if (raycastSupports && Physics.Raycast(topPoint + Vector3.up, Vector3.down, out RaycastHit hit, fallbackSupportLength + 50f, supportGroundMask))
                bottomPoint = hit.point;

            float height = Vector3.Distance(topPoint, bottomPoint);
            if (height < minSupportHeight)
                continue;

            nextDistance = frame.distance + supportSpacing;
            index++;

            GameObject root = CreateContainer(
                "Support_" + index,
                (topPoint + bottomPoint) * 0.5f,
                Quaternion.FromToRotation(Vector3.up, topPoint - bottomPoint));

            CreatePrimitivePart(root.transform, "Column", PrimitiveType.Cylinder, Vector3.zero,
                new Vector3(supportRadius * 2f, height * 0.5f, supportRadius * 2f), structureMaterial);
        }
    }

    private bool CanPlacePortal(SplineRideSamplingUtility.FrameSample frame)
    {
        float slopeAbs = Mathf.Abs(frame.forward.y);
        if (slopeAbs > maxPortalSlopeAbs)
            return false;

        float curvatureAbs = Mathf.Abs(frame.curvature);
        if (curvatureAbs > maxPortalCurvature)
            return false;

        return true;
    }

    private bool IsNearAny(float distance, List<float> distances, float threshold)
    {
        if (distances == null || distances.Count == 0 || threshold <= 0f)
            return false;

        for (int i = 0; i < distances.Count; i++)
        {
            if (Mathf.Abs(distance - distances[i]) <= threshold)
                return true;
        }

        return false;
    }

    private Vector3 GetPlanarForward(Vector3 forward)
    {
        Vector3 flattened = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
        if (flattened.sqrMagnitude < 1e-5f)
            return Vector3.forward;
        return flattened;
    }

    private void EnsureGeneratedRoot()
    {
        if (generatedRoot != null) return;

        Transform existing = transform.Find("_GeneratedRideSet");
        if (existing != null)
        {
            generatedRoot = existing;
            return;
        }

        GameObject root = new GameObject("_GeneratedRideSet");
        root.transform.SetParent(transform, false);
        generatedRoot = root.transform;
    }

    private void ClearGeneratedRoot()
    {
        if (generatedRoot == null) return;

        for (int i = generatedRoot.childCount - 1; i >= 0; i--)
        {
            GameObject child = generatedRoot.GetChild(i).gameObject;
            if (Application.isPlaying)
                Object.Destroy(child);
            else
                Object.DestroyImmediate(child);
        }
    }

    private GameObject CreateContainer(string objectName, Vector3 worldPosition, Quaternion worldRotation)
    {
        GameObject go = new GameObject(objectName);
        go.transform.SetParent(generatedRoot, true);
        go.transform.position = worldPosition;
        go.transform.rotation = worldRotation;
        return go;
    }

    private void CreatePrimitivePart(
        Transform parent,
        string objectName,
        PrimitiveType primitiveType,
        Vector3 localPosition,
        Vector3 localScale,
        Material material)
    {
        GameObject part = GameObject.CreatePrimitive(primitiveType);
        part.name = objectName;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localRotation = Quaternion.identity;
        part.transform.localScale = localScale;

        Collider collider = part.GetComponent<Collider>();
        if (collider != null)
        {
            if (Application.isPlaying)
                Object.Destroy(collider);
            else
                Object.DestroyImmediate(collider);
        }

        Renderer renderer = part.GetComponent<Renderer>();
        if (renderer != null && material != null)
            renderer.sharedMaterial = material;
    }

    private void CreateBeamBetween(
        Transform parent,
        string objectName,
        Vector3 localStart,
        Vector3 localEnd,
        float thickness,
        Material material)
    {
        Vector3 direction = localEnd - localStart;
        float length = direction.magnitude;
        if (length < 0.001f)
            return;

        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = objectName;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = (localStart + localEnd) * 0.5f;
        part.transform.localRotation = Quaternion.FromToRotation(Vector3.up, direction.normalized);
        part.transform.localScale = new Vector3(thickness, length * 0.5f, thickness);

        Collider collider = part.GetComponent<Collider>();
        if (collider != null)
        {
            if (Application.isPlaying)
                Object.Destroy(collider);
            else
                Object.DestroyImmediate(collider);
        }

        Renderer renderer = part.GetComponent<Renderer>();
        if (renderer != null && material != null)
            renderer.sharedMaterial = material;
    }

    private void OnValidate()
    {
        if (!rebuildOnValidate || !enabled) return;
        RebuildSetDressing();
    }
}
