using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class SplineLugeTrackMeshGenerator : MonoBehaviour
{
    [Header("References")]
    public SplineContainer splineContainer;
    public MeshFilter meshFilter;
    public MeshCollider meshCollider;

    [Header("Sampling")]
    [Min(8)] public int samplesPerCurve = 24;
    public bool rebuildOnValidate = true;

    [Header("Track Shape")]
    [Min(0.5f)] public float innerWidth = 4.0f;      // 실제 주행 폭
    [Min(0.2f)] public float wallHeight = 1.2f;      // 벽 높이
    [Min(0.05f)] public float wallThickness = 0.25f; // 벽 두께
    [Min(0.05f)] public float floorThickness = 0.25f;
    [Min(0.0f)] public float sideLipWidth = 0.15f;   // 벽 상단 립
    [Min(0.0f)] public float bankingAngle = 0f;      // 전체 뱅킹 각도(도)

    [Header("Tunnel")]
    public bool enableTunnelRanges = false;
    public List<TunnelRange> tunnelRanges = new List<TunnelRange>();

    [Header("Supports")]
    public bool generateSupports = false;
    [Min(1f)] public float supportSpacing = 8f;
    [Min(0.1f)] public float supportRadius = 0.18f;
    public LayerMask supportGroundMask = ~0;
    public float supportExtraLength = 0.2f;
    public float fallbackGroundY = 0f;

    [Header("Options")]
    public bool generateCollider = true;
    public bool doubleSided = false;
    public bool closedSpline = false;

    [Serializable]
    public class TunnelRange
    {
        [Range(0f, 1f)] public float startT = 0.2f;
        [Range(0f, 1f)] public float endT = 0.3f;
        [Min(0.05f)] public float roofThickness = 0.25f;
        [Min(0.1f)] public float roofClearHeight = 1.8f;
    }

    private struct Section
    {
        public Vector3 center;
        public Vector3 forward;
        public Vector3 right;
        public Vector3 up;
        public float t;
        public float distance;
    }

    private readonly List<Vector3> vertices = new List<Vector3>();
    private readonly List<int> triangles = new List<int>();
    private readonly List<Vector2> uvs = new List<Vector2>();

    [ContextMenu("Rebuild Track Mesh")]
    public void RebuildTrackMesh()
    {
        if (splineContainer == null)
        {
            Debug.LogWarning("SplineContainer가 없습니다.");
            return;
        }

        Spline spline = splineContainer.Spline;
        if (spline == null || spline.Count < 2)
        {
            Debug.LogWarning("Spline이 비어 있거나 knot 수가 부족합니다.");
            return;
        }

        if (meshFilter == null) meshFilter = GetComponent<MeshFilter>();
        if (meshCollider == null) meshCollider = GetComponent<MeshCollider>();

        List<Section> sections = BuildSections(spline);
        if (sections.Count < 2)
        {
            Debug.LogWarning("샘플 수가 부족해서 메쉬 생성 불가.");
            return;
        }

        vertices.Clear();
        triangles.Clear();
        uvs.Clear();

        BuildTrackShell(sections);
        if (enableTunnelRanges)
            BuildTunnelRoofs(sections);
        if (generateSupports)
            BuildSupports(sections);

        Mesh mesh = new Mesh();
        mesh.name = "SplineLugeTrack";

        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.SetUVs(0, uvs);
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
    }

    private List<Section> BuildSections(Spline spline)
    {
        int curveCount = Mathf.Max(1, spline.Count - 1);
        int totalSamples = curveCount * samplesPerCurve + 1;
        if (closedSpline || spline.Closed)
            totalSamples = curveCount * samplesPerCurve;

        List<Section> sections = new List<Section>(totalSamples);

        Vector3 previous = Vector3.zero;
        float accumulatedDistance = 0f;

        for (int i = 0; i < totalSamples; i++)
        {
            float t = (float)i / (closedSpline || spline.Closed ? totalSamples : totalSamples - 1);

            Vector3 localPos = spline.EvaluatePosition(t);
            Vector3 worldPos = splineContainer.transform.TransformPoint(localPos);

            float delta = 0.001f;
            float tPrev = Mathf.Repeat(t - delta + 1f, 1f);
            float tNext = Mathf.Repeat(t + delta, 1f);

            if (!closedSpline && !spline.Closed)
            {
                tPrev = Mathf.Clamp01(t - delta);
                tNext = Mathf.Clamp01(t + delta);
            }

            Vector3 wpPrev = splineContainer.transform.TransformPoint(spline.EvaluatePosition(tPrev));
            Vector3 wpNext = splineContainer.transform.TransformPoint(spline.EvaluatePosition(tNext));

            Vector3 forward = (wpNext - wpPrev).normalized;
            if (forward.sqrMagnitude < 0.0001f)
                forward = Vector3.forward;

            Vector3 baseUp = Vector3.up;
            Vector3 right = Vector3.Cross(baseUp, forward).normalized;
            if (right.sqrMagnitude < 0.0001f)
                right = Vector3.right;

            Vector3 up = Vector3.Cross(forward, right).normalized;

            if (Mathf.Abs(bankingAngle) > 0.001f)
            {
                Quaternion bankRot = Quaternion.AngleAxis(bankingAngle, forward);
                right = bankRot * right;
                up = bankRot * up;
            }

            if (i > 0)
                accumulatedDistance += Vector3.Distance(previous, worldPos);

            sections.Add(new Section
            {
                center = worldPos,
                forward = forward,
                right = right,
                up = up,
                t = t,
                distance = accumulatedDistance
            });

            previous = worldPos;
        }

        return sections;
    }

    private void BuildTrackShell(List<Section> sections)
    {
        float halfInner = innerWidth * 0.5f;
        float halfOuter = halfInner + wallThickness;
        float lip = sideLipWidth;

        List<Ring> rings = new List<Ring>(sections.Count);

        foreach (var s in sections)
        {
            Ring ring = new Ring();

            // 단면 점들 (왼쪽 바깥 아래부터 시계방향 느낌으로)
            Vector3 floorBottomCenter = s.center - s.up * floorThickness;
            Vector3 leftOuterBottom = floorBottomCenter - s.right * halfOuter;
            Vector3 rightOuterBottom = floorBottomCenter + s.right * halfOuter;

            Vector3 leftInnerBottom = floorBottomCenter - s.right * halfInner;
            Vector3 rightInnerBottom = floorBottomCenter + s.right * halfInner;

            Vector3 leftInnerTop = s.center - s.right * halfInner;
            Vector3 rightInnerTop = s.center + s.right * halfInner;

            Vector3 leftWallInnerTop = leftInnerTop + s.up * wallHeight;
            Vector3 rightWallInnerTop = rightInnerTop + s.up * wallHeight;

            Vector3 leftWallOuterTop = leftWallInnerTop - s.right * wallThickness;
            Vector3 rightWallOuterTop = rightWallInnerTop + s.right * wallThickness;

            Vector3 leftLipOuter = leftWallOuterTop - s.right * lip;
            Vector3 rightLipOuter = rightWallOuterTop + s.right * lip;

            ring.points = new Vector3[]
            {
                leftOuterBottom,   // 0
                leftInnerBottom,   // 1
                leftInnerTop,      // 2
                leftWallInnerTop,  // 3
                leftWallOuterTop,  // 4
                leftLipOuter,      // 5
                rightLipOuter,     // 6
                rightWallOuterTop, // 7
                rightWallInnerTop, // 8
                rightInnerTop,     // 9
                rightInnerBottom,  // 10
                rightOuterBottom   // 11
            };

            rings.Add(ring);
        }

        int segmentCount = sections.Count - 1;
        for (int i = 0; i < segmentCount; i++)
        {
            Ring a = rings[i];
            Ring b = rings[i + 1];

            float v0 = sections[i].distance;
            float v1 = sections[i + 1].distance;

            // 바깥 껍질
            ConnectStrip(a.points[0], b.points[0], a.points[1], b.points[1], v0, v1);   // 왼쪽 바닥 외벽
            ConnectStrip(a.points[10], b.points[10], a.points[11], b.points[11], v0, v1); // 오른쪽 바닥 외벽
            ConnectStrip(a.points[0], b.points[0], a.points[11], b.points[11], v0, v1);   // 바닥 밑면

            // 내부 주행면 + 벽
            ConnectStrip(a.points[2], b.points[2], a.points[9], b.points[9], v0, v1);   // 주행 바닥
            ConnectStrip(a.points[2], b.points[2], a.points[3], b.points[3], v0, v1);   // 왼쪽 내부 벽
            ConnectStrip(a.points[8], b.points[8], a.points[9], b.points[9], v0, v1);   // 오른쪽 내부 벽

            // 벽 두께
            ConnectStrip(a.points[3], b.points[3], a.points[4], b.points[4], v0, v1);   // 왼쪽 벽 상단 두께
            ConnectStrip(a.points[7], b.points[7], a.points[8], b.points[8], v0, v1);   // 오른쪽 벽 상단 두께
            ConnectStrip(a.points[4], b.points[4], a.points[5], b.points[5], v0, v1);   // 왼쪽 립
            ConnectStrip(a.points[6], b.points[6], a.points[7], b.points[7], v0, v1);   // 오른쪽 립
        }

        // 시작/끝 캡
        if (!closedSpline && !splineContainer.Spline.Closed)
        {
            CapRing(rings[0], true);
            CapRing(rings[rings.Count - 1], false);
        }
    }

    private void BuildTunnelRoofs(List<Section> sections)
    {
        foreach (var range in tunnelRanges)
        {
            if (range.endT <= range.startT) continue;

            List<int> ids = new List<int>();
            for (int i = 0; i < sections.Count; i++)
            {
                if (sections[i].t >= range.startT && sections[i].t <= range.endT)
                    ids.Add(i);
            }

            if (ids.Count < 2) continue;

            List<TunnelRing> rings = new List<TunnelRing>(ids.Count);
            float halfInner = innerWidth * 0.5f;

            foreach (int idx in ids)
            {
                var s = sections[idx];

                Vector3 leftTop = s.center - s.right * halfInner + s.up * wallHeight;
                Vector3 rightTop = s.center + s.right * halfInner + s.up * wallHeight;

                Vector3 roofInnerLeft = leftTop + s.up * range.roofClearHeight;
                Vector3 roofInnerRight = rightTop + s.up * range.roofClearHeight;

                Vector3 roofOuterLeft = roofInnerLeft + s.up * range.roofThickness;
                Vector3 roofOuterRight = roofInnerRight + s.up * range.roofThickness;

                rings.Add(new TunnelRing
                {
                    leftTop = leftTop,
                    rightTop = rightTop,
                    roofInnerLeft = roofInnerLeft,
                    roofInnerRight = roofInnerRight,
                    roofOuterLeft = roofOuterLeft,
                    roofOuterRight = roofOuterRight,
                    distance = s.distance
                });
            }

            for (int i = 0; i < rings.Count - 1; i++)
            {
                var a = rings[i];
                var b = rings[i + 1];

                ConnectStrip(a.leftTop, b.leftTop, a.roofInnerLeft, b.roofInnerLeft, a.distance, b.distance);         // 왼쪽 내부 터널 벽
                ConnectStrip(a.roofInnerRight, b.roofInnerRight, a.rightTop, b.rightTop, a.distance, b.distance);     // 오른쪽 내부 터널 벽
                ConnectStrip(a.roofInnerLeft, b.roofInnerLeft, a.roofInnerRight, b.roofInnerRight, a.distance, b.distance); // 천장 내부면

                ConnectStrip(a.roofOuterLeft, b.roofOuterLeft, a.roofOuterRight, b.roofOuterRight, a.distance, b.distance); // 천장 외부면
                ConnectStrip(a.roofInnerLeft, b.roofInnerLeft, a.roofOuterLeft, b.roofOuterLeft, a.distance, b.distance);   // 왼쪽 천장 두께
                ConnectStrip(a.roofOuterRight, b.roofOuterRight, a.roofInnerRight, b.roofInnerRight, a.distance, b.distance); // 오른쪽 천장 두께
            }

            CapTunnel(rings[0], true);
            CapTunnel(rings[rings.Count - 1], false);
        }
    }

    private void BuildSupports(List<Section> sections)
    {
        if (sections.Count < 2) return;

        float nextDistance = 0f;

        foreach (var s in sections)
        {
            if (s.distance < nextDistance) continue;
            nextDistance += supportSpacing;

            Vector3 origin = s.center - s.up * floorThickness;
            float groundY = fallbackGroundY;

            if (Physics.Raycast(origin + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 10000f, supportGroundMask))
                groundY = hit.point.y;

            float height = origin.y - groundY + supportExtraLength;
            if (height <= 0.05f) continue;

            AddCylinder(
                new Vector3(origin.x, groundY - supportExtraLength, origin.z),
                new Vector3(origin.x, origin.y, origin.z),
                supportRadius,
                10
            );
        }
    }

    private bool IsTunnelSection(float t)
    {
        if (!enableTunnelRanges) return false;

        foreach (var range in tunnelRanges)
        {
            if (t >= range.startT && t <= range.endT)
                return true;
        }
        return false;
    }

    private void ConnectStrip(Vector3 a0, Vector3 b0, Vector3 a1, Vector3 b1, float v0, float v1)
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

        triangles.Add(start + 0);
        triangles.Add(start + 1);
        triangles.Add(start + 2);

        triangles.Add(start + 2);
        triangles.Add(start + 1);
        triangles.Add(start + 3);

        if (doubleSided)
        {
            triangles.Add(start + 2);
            triangles.Add(start + 1);
            triangles.Add(start + 0);

            triangles.Add(start + 3);
            triangles.Add(start + 1);
            triangles.Add(start + 2);
        }
    }

    private void CapRing(Ring ring, bool isStart)
    {
        int start = vertices.Count;
        for (int i = 0; i < ring.points.Length; i++)
        {
            vertices.Add(transform.InverseTransformPoint(ring.points[i]));
            uvs.Add(new Vector2(0f, 0f));
        }

        // 단순 팬 방식 대신 여러 쿼드/삼각형으로 분해
        AddCapQuad(start + 0, start + 1, start + 10, start + 11, isStart); // 바닥
        AddCapQuad(start + 1, start + 2, start + 9, start + 10, isStart);   // 내부 하부
        AddCapQuad(start + 2, start + 3, start + 8, start + 9, isStart);    // 내부 벽
        AddCapQuad(start + 3, start + 4, start + 7, start + 8, isStart);    // 벽 두께
        AddCapQuad(start + 4, start + 5, start + 6, start + 7, isStart);    // 립 상부
    }

    private void AddCapQuad(int a, int b, int c, int d, bool flip)
    {
        if (!flip)
        {
            triangles.Add(a); triangles.Add(b); triangles.Add(c);
            triangles.Add(c); triangles.Add(b); triangles.Add(d);
        }
        else
        {
            triangles.Add(c); triangles.Add(b); triangles.Add(a);
            triangles.Add(d); triangles.Add(b); triangles.Add(c);
        }
    }

    private void CapTunnel(TunnelRing ring, bool isStart)
    {
        int start = vertices.Count;
        Vector3[] pts =
        {
            ring.leftTop,
            ring.roofInnerLeft,
            ring.roofInnerRight,
            ring.rightTop,
            ring.roofOuterLeft,
            ring.roofOuterRight
        };

        for (int i = 0; i < pts.Length; i++)
        {
            vertices.Add(transform.InverseTransformPoint(pts[i]));
            uvs.Add(Vector2.zero);
        }

        AddCapQuad(start + 0, start + 1, start + 2, start + 3, isStart);
        AddCapQuad(start + 1, start + 4, start + 5, start + 2, isStart);
    }

    private void AddCylinder(Vector3 bottom, Vector3 top, float radius, int sides)
    {
        Vector3 axis = (top - bottom);
        float height = axis.magnitude;
        if (height < 0.001f) return;

        Vector3 up = axis.normalized;
        Vector3 right = Vector3.Cross(up, Vector3.forward);
        if (right.sqrMagnitude < 0.001f)
            right = Vector3.Cross(up, Vector3.right);
        right.Normalize();
        Vector3 forward = Vector3.Cross(right, up).normalized;

        int baseIndex = vertices.Count;

        for (int i = 0; i < sides; i++)
        {
            float ang = (Mathf.PI * 2f * i) / sides;
            Vector3 offset = Mathf.Cos(ang) * right * radius + Mathf.Sin(ang) * forward * radius;

            vertices.Add(transform.InverseTransformPoint(bottom + offset));
            vertices.Add(transform.InverseTransformPoint(top + offset));

            uvs.Add(new Vector2((float)i / sides, 0f));
            uvs.Add(new Vector2((float)i / sides, 1f));
        }

        for (int i = 0; i < sides; i++)
        {
            int i0 = baseIndex + i * 2;
            int i1 = baseIndex + ((i + 1) % sides) * 2;
            int i2 = i0 + 1;
            int i3 = i1 + 1;

            triangles.Add(i0); triangles.Add(i2); triangles.Add(i1);
            triangles.Add(i1); triangles.Add(i2); triangles.Add(i3);

            if (doubleSided)
            {
                triangles.Add(i1); triangles.Add(i2); triangles.Add(i0);
                triangles.Add(i3); triangles.Add(i2); triangles.Add(i1);
            }
        }
    }

    private struct Ring
    {
        public Vector3[] points;
    }

    private struct TunnelRing
    {
        public Vector3 leftTop;
        public Vector3 rightTop;
        public Vector3 roofInnerLeft;
        public Vector3 roofInnerRight;
        public Vector3 roofOuterLeft;
        public Vector3 roofOuterRight;
        public float distance;
    }

    private void Reset()
    {
        meshFilter = GetComponent<MeshFilter>();
        meshCollider = GetComponent<MeshCollider>();
    }

    private void OnValidate()
    {
        if (!rebuildOnValidate) return;
        if (!enabled) return;
        RebuildTrackMesh();
    }
}