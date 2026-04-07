using UnityEngine;
using UnityEngine.Splines;

[ExecuteAlways]
public class SplineTerrainDeformer : MonoBehaviour
{
    [Header("References")]
    public Terrain terrain;
    public SplineContainer splineContainer;

    [Header("Sampling")]
    [Range(16, 2048)]
    public int sampleCount = 200;

    [Header("Shape")]
    public float pathHalfWidth = 8f;      // 중심부 반폭
    public float falloffWidth = 12f;      // 부드럽게 이어질 추가 폭
    public float heightOffset = 0f;       // spline 높이에서 더할 값

    [Header("Options")]
    public bool flattenToSplineHeight = true;
    public bool applySmoothing = true;
    [Range(1, 5)]
    public int smoothIterations = 1;

    [ContextMenu("Deform Terrain")]
    public void DeformTerrain()
    {
        if (terrain == null || splineContainer == null)
        {
            Debug.LogWarning("Terrain 또는 SplineContainer가 비어 있음.");
            return;
        }

        TerrainData terrainData = terrain.terrainData;
        int heightRes = terrainData.heightmapResolution;

        float[,] heights = terrainData.GetHeights(0, 0, heightRes, heightRes);

        Vector3 terrainPos = terrain.transform.position;
        Vector3 terrainSize = terrainData.size;

        Spline spline = splineContainer.Spline;
        if (spline == null || spline.Count < 2)
        {
            Debug.LogWarning("Spline이 비어 있거나 포인트가 부족함.");
            return;
        }

        for (int i = 0; i < sampleCount; i++)
        {
            float t = (sampleCount == 1) ? 0f : (float)i / (sampleCount - 1);

            Vector3 localPoint = spline.EvaluatePosition(t);
            Vector3 worldPoint = splineContainer.transform.TransformPoint(localPoint);

            float targetHeightWorld = worldPoint.y + heightOffset;

            // Terrain local XZ -> normalized
            float normX = Mathf.InverseLerp(terrainPos.x, terrainPos.x + terrainSize.x, worldPoint.x);
            float normZ = Mathf.InverseLerp(terrainPos.z, terrainPos.z + terrainSize.z, worldPoint.z);

            if (normX < 0f || normX > 1f || normZ < 0f || normZ > 1f)
                continue;

            int centerX = Mathf.RoundToInt(normX * (heightRes - 1));
            int centerZ = Mathf.RoundToInt(normZ * (heightRes - 1));

            float totalRadius = pathHalfWidth + falloffWidth;

            int radiusInPixelsX = Mathf.CeilToInt((totalRadius / terrainSize.x) * (heightRes - 1));
            int radiusInPixelsZ = Mathf.CeilToInt((totalRadius / terrainSize.z) * (heightRes - 1));

            for (int dz = -radiusInPixelsZ; dz <= radiusInPixelsZ; dz++)
            {
                int z = centerZ + dz;
                if (z < 0 || z >= heightRes) continue;

                for (int dx = -radiusInPixelsX; dx <= radiusInPixelsX; dx++)
                {
                    int x = centerX + dx;
                    if (x < 0 || x >= heightRes) continue;

                    // 현재 heightmap 픽셀의 월드 위치
                    float pxWorld = terrainPos.x + ((float)x / (heightRes - 1)) * terrainSize.x;
                    float pzWorld = terrainPos.z + ((float)z / (heightRes - 1)) * terrainSize.z;

                    float dist = Vector2.Distance(
                        new Vector2(pxWorld, pzWorld),
                        new Vector2(worldPoint.x, worldPoint.z)
                    );

                    if (dist > totalRadius) continue;

                    float targetHeight01 = Mathf.InverseLerp(
                        terrainPos.y,
                        terrainPos.y + terrainSize.y,
                        targetHeightWorld
                    );

                    float currentHeight01 = heights[z, x];

                    float blend;
                    if (dist <= pathHalfWidth)
                    {
                        blend = 1f; // 중심부는 완전히 맞춤
                    }
                    else
                    {
                        float f = (dist - pathHalfWidth) / falloffWidth;
                        f = Mathf.Clamp01(f);
                        blend = 1f - SmoothStep01(f); // 바깥으로 갈수록 약하게
                    }

                    if (flattenToSplineHeight)
                    {
                        heights[z, x] = Mathf.Lerp(currentHeight01, targetHeight01, blend);
                    }
                }
            }
        }

        if (applySmoothing)
        {
            for (int i = 0; i < smoothIterations; i++)
            {
                heights = SmoothHeights(heights);
            }
        }

        terrainData.SetHeights(0, 0, heights);
        Debug.Log("Terrain deformation complete.");
    }

    private float SmoothStep01(float t)
    {
        return t * t * (3f - 2f * t);
    }

    private float[,] SmoothHeights(float[,] heights)
    {
        int h = heights.GetLength(0);
        int w = heights.GetLength(1);
        float[,] result = new float[h, w];

        for (int z = 0; z < h; z++)
        {
            for (int x = 0; x < w; x++)
            {
                float sum = 0f;
                int count = 0;

                for (int dz = -1; dz <= 1; dz++)
                {
                    int nz = z + dz;
                    if (nz < 0 || nz >= h) continue;

                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx;
                        if (nx < 0 || nx >= w) continue;

                        sum += heights[nz, nx];
                        count++;
                    }
                }

                result[z, x] = sum / count;
            }
        }

        return result;
    }
}