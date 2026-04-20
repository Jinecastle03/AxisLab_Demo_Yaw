using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Splines;

[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class SplineRideRibbonTrack : MonoBehaviour
{
    [Header("References")]
    public SplineContainer splineContainer;
    public SplineRideSectionProfile sectionProfile;
    public MeshFilter meshFilter;
    public MeshRenderer meshRenderer;
    public MeshCollider meshCollider;

    [Header("Shape")]
    [Min(1f)] public float trackWidth = 3.2f;
    [Min(0.05f)] public float trackThickness = 0.18f;
    [Min(0f)] public float railHeight = 0.55f;
    [Min(0.02f)] public float railThickness = 0.12f;

    [Header("Sampling")]
    [Min(8)] public int samplesPerCurve = 32;
    public bool closedSpline = false;
    public bool autoBanking = true;
    [Min(0f)] public float bankStrength = 120f;
    [Range(0f, 35f)] public float maxBankAngle = 14f;
    [Range(0f, 0.99f)] public float bankingSmoothing = 0.35f;
    public bool rebuildOnValidate = true;
    public bool generateCollider = true;

    [Header("Materials")]
    public Material deckMaterial;
    public Material railMaterial;
    public bool autoApplyMaterials = true;

    private readonly List<Vector3> vertices = new();
    private readonly List<Vector2> uvs = new();
    private readonly List<int> deckTriangles = new();
    private readonly List<int> railTriangles = new();

    private struct CrossSection
    {
        public Vector3 leftRailOuterTop;
        public Vector3 leftRailInnerTop;
        public Vector3 leftDeckTop;
        public Vector3 leftDeckBottom;
        public Vector3 leftRailOuterBottom;
        public Vector3 rightRailOuterBottom;
        public Vector3 rightDeckBottom;
        public Vector3 rightDeckTop;
        public Vector3 rightRailInnerTop;
        public Vector3 rightRailOuterTop;
        public float distance;
    }

    [ContextMenu("Rebuild Ribbon Track")]
    public void RebuildTrack()
    {
        if (splineContainer == null || splineContainer.Spline == null || splineContainer.Spline.Count < 2)
        {
            Debug.LogWarning("SplineRideRibbonTrack needs a spline with at least two knots.");
            return;
        }

        if (sectionProfile == null)
            sectionProfile = GetComponent<SplineRideSectionProfile>();

        if (meshFilter == null) meshFilter = GetComponent<MeshFilter>();
        if (meshRenderer == null) meshRenderer = GetComponent<MeshRenderer>();
        if (meshCollider == null) meshCollider = GetComponent<MeshCollider>();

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

        if (sectionProfile != null)
        {
            for (int i = 0; i < frames.Count; i++)
            {
                SplineRideSamplingUtility.FrameSample frame = frames[i];
                float rollDegrees = sectionProfile.EvaluateTrackRollDegrees(frame.t);
                if (Mathf.Abs(rollDegrees) > 0.001f)
                {
                    Quaternion rollRotation = Quaternion.AngleAxis(rollDegrees, frame.forward);
                    frame.right = rollRotation * frame.right;
                    frame.up = rollRotation * frame.up;
                    frame.bankAngle += rollDegrees;
                }

                frames[i] = frame;
            }
        }

        List<CrossSection> sections = new(frames.Count);
        foreach (var frame in frames)
            sections.Add(BuildCrossSection(frame));

        vertices.Clear();
        uvs.Clear();
        deckTriangles.Clear();
        railTriangles.Clear();

        bool isClosed = closedSpline || splineContainer.Spline.Closed;
        int segmentCount = isClosed ? sections.Count : sections.Count - 1;

        for (int i = 0; i < segmentCount; i++)
        {
            int next = (i + 1) % sections.Count;
            CrossSection a = sections[i];
            CrossSection b = sections[next];

            ConnectQuadDeck(a.leftDeckTop, b.leftDeckTop, a.rightDeckTop, b.rightDeckTop, a.distance, b.distance);
            ConnectQuadDeck(a.leftDeckBottom, b.leftDeckBottom, a.leftDeckTop, b.leftDeckTop, a.distance, b.distance);
            ConnectQuadDeck(a.rightDeckTop, b.rightDeckTop, a.rightDeckBottom, b.rightDeckBottom, a.distance, b.distance);
            ConnectQuadDeck(a.rightDeckBottom, b.rightDeckBottom, a.leftDeckBottom, b.leftDeckBottom, a.distance, b.distance);

            ConnectQuadRail(a.leftDeckTop, b.leftDeckTop, a.leftRailInnerTop, b.leftRailInnerTop, a.distance, b.distance);
            ConnectQuadRail(a.leftRailInnerTop, b.leftRailInnerTop, a.leftRailOuterTop, b.leftRailOuterTop, a.distance, b.distance);
            ConnectQuadRail(a.leftRailOuterTop, b.leftRailOuterTop, a.leftRailOuterBottom, b.leftRailOuterBottom, a.distance, b.distance);
            ConnectQuadRail(a.leftRailOuterBottom, b.leftRailOuterBottom, a.leftDeckBottom, b.leftDeckBottom, a.distance, b.distance);

            ConnectQuadRail(a.rightRailOuterTop, b.rightRailOuterTop, a.rightRailInnerTop, b.rightRailInnerTop, a.distance, b.distance);
            ConnectQuadRail(a.rightRailInnerTop, b.rightRailInnerTop, a.rightDeckTop, b.rightDeckTop, a.distance, b.distance);
            ConnectQuadRail(a.rightRailOuterBottom, b.rightRailOuterBottom, a.rightRailOuterTop, b.rightRailOuterTop, a.distance, b.distance);
            ConnectQuadRail(a.rightDeckBottom, b.rightDeckBottom, a.rightRailOuterBottom, b.rightRailOuterBottom, a.distance, b.distance);
        }

        if (!isClosed)
        {
            CapEnd(sections[0], true);
            CapEnd(sections[^1], false);
        }

        Mesh mesh = new Mesh();
        mesh.name = "SplineRideRibbonTrack";
        mesh.indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.subMeshCount = 2;
        mesh.SetTriangles(deckTriangles, 0);
        mesh.SetTriangles(railTriangles, 1);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        meshFilter.sharedMesh = mesh;

        if (generateCollider && meshCollider != null)
        {
            meshCollider.sharedMesh = null;
            meshCollider.sharedMesh = mesh;
        }
        else if (meshCollider != null)
        {
            meshCollider.sharedMesh = null;
        }

        if (autoApplyMaterials && meshRenderer != null)
        {
            meshRenderer.sharedMaterials = new[]
            {
                deckMaterial != null ? deckMaterial : GetDefaultMaterial(),
                railMaterial != null ? railMaterial : GetDefaultMaterial()
            };
        }
    }

    private CrossSection BuildCrossSection(SplineRideSamplingUtility.FrameSample frame)
    {
        float halfWidth = trackWidth * 0.5f;

        Vector3 leftDeckTop = frame.position - frame.right * halfWidth;
        Vector3 rightDeckTop = frame.position + frame.right * halfWidth;
        Vector3 leftDeckBottom = leftDeckTop - frame.up * trackThickness;
        Vector3 rightDeckBottom = rightDeckTop - frame.up * trackThickness;

        Vector3 leftRailInnerTop = leftDeckTop + frame.up * railHeight;
        Vector3 leftRailOuterTop = leftRailInnerTop - frame.right * railThickness;
        Vector3 leftRailOuterBottom = leftDeckBottom - frame.right * railThickness;

        Vector3 rightRailInnerTop = rightDeckTop + frame.up * railHeight;
        Vector3 rightRailOuterTop = rightRailInnerTop + frame.right * railThickness;
        Vector3 rightRailOuterBottom = rightDeckBottom + frame.right * railThickness;

        return new CrossSection
        {
            leftRailOuterTop = leftRailOuterTop,
            leftRailInnerTop = leftRailInnerTop,
            leftDeckTop = leftDeckTop,
            leftDeckBottom = leftDeckBottom,
            leftRailOuterBottom = leftRailOuterBottom,
            rightRailOuterBottom = rightRailOuterBottom,
            rightDeckBottom = rightDeckBottom,
            rightDeckTop = rightDeckTop,
            rightRailInnerTop = rightRailInnerTop,
            rightRailOuterTop = rightRailOuterTop,
            distance = frame.distance
        };
    }

    private void ConnectQuadDeck(Vector3 a0, Vector3 b0, Vector3 a1, Vector3 b1, float v0, float v1)
    {
        ConnectQuad(a0, b0, a1, b1, v0, v1, deckTriangles);
    }

    private void ConnectQuadRail(Vector3 a0, Vector3 b0, Vector3 a1, Vector3 b1, float v0, float v1)
    {
        ConnectQuad(a0, b0, a1, b1, v0, v1, railTriangles);
    }

    private void ConnectQuad(Vector3 a0, Vector3 b0, Vector3 a1, Vector3 b1, float v0, float v1, List<int> targetTriangles)
    {
        int start = vertices.Count;

        vertices.Add(transform.InverseTransformPoint(a0));
        vertices.Add(transform.InverseTransformPoint(b0));
        vertices.Add(transform.InverseTransformPoint(a1));
        vertices.Add(transform.InverseTransformPoint(b1));

        uvs.Add(new Vector2(0f, v0));
        uvs.Add(new Vector2(0f, v1));
        uvs.Add(new Vector2(1f, v0));
        uvs.Add(new Vector2(1f, v1));

        targetTriangles.Add(start + 0);
        targetTriangles.Add(start + 1);
        targetTriangles.Add(start + 2);

        targetTriangles.Add(start + 2);
        targetTriangles.Add(start + 1);
        targetTriangles.Add(start + 3);
    }

    private void CapEnd(CrossSection section, bool flip)
    {
        Vector3[] points =
        {
            section.leftRailOuterTop,
            section.leftRailInnerTop,
            section.leftDeckTop,
            section.rightDeckTop,
            section.rightRailInnerTop,
            section.rightRailOuterTop,
            section.rightRailOuterBottom,
            section.rightDeckBottom,
            section.leftDeckBottom,
            section.leftRailOuterBottom
        };

        int start = vertices.Count;
        for (int i = 0; i < points.Length; i++)
        {
            vertices.Add(transform.InverseTransformPoint(points[i]));
            uvs.Add(Vector2.zero);
        }

        for (int i = 1; i < points.Length - 1; i++)
        {
            if (!flip)
            {
                deckTriangles.Add(start + 0);
                deckTriangles.Add(start + i);
                deckTriangles.Add(start + i + 1);
            }
            else
            {
                deckTriangles.Add(start + i + 1);
                deckTriangles.Add(start + i);
                deckTriangles.Add(start + 0);
            }
        }
    }

    private Material GetDefaultMaterial()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Standard");

        if (shader == null)
            return null;

        return new Material(shader);
    }

    private void Reset()
    {
        splineContainer = GetComponent<SplineContainer>();
        sectionProfile = GetComponent<SplineRideSectionProfile>();
        meshFilter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>();
        meshCollider = GetComponent<MeshCollider>();
    }

    private void OnValidate()
    {
        if (!rebuildOnValidate || !enabled) return;
        RebuildTrack();
    }
}
