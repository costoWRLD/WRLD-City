using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WrldCity.Roads
{
    [DisallowMultipleComponent]
    public sealed class RoadSegment : MonoBehaviour
    {
        [Header("Centerline")]
        [SerializeField] private List<Vector3> centerlineKnots = new List<Vector3>();

        [Header("Lane Layout")]
        [SerializeField, Min(0)] private int lanesAlongCenterline = 1;
        [SerializeField, Min(0)] private int lanesAgainstCenterline = 1;
        [SerializeField, Min(1f)] private float laneWidth = 3.5f;
        [SerializeField, Min(0f)] private float medianWidth;
        [SerializeField, Min(0f)] private float waypointSpacing;
        [SerializeField, Min(0f)] private float speedLimit = 12f;

        [Header("Optional Generated Surface")]
        [SerializeField] private Material roadSurfaceMaterial;
        [SerializeField, Min(0f)] private float shoulderWidth = 0.35f;
        [SerializeField, Min(0.5f)] private float textureMeters = 5f;
        [SerializeField] private Mesh generatedSurfaceMesh;
        [SerializeField] private GameObject generatedSurfaceObject;
        [SerializeField, HideInInspector] private string surfaceAssetId;
        [SerializeField, HideInInspector] private int generatedLaneHash;
        [SerializeField, HideInInspector] private int generatedSurfaceHash;

        public IReadOnlyList<Vector3> CenterlineKnots => centerlineKnots;
        public int LanesAlongCenterline => lanesAlongCenterline;
        public int LanesAgainstCenterline => lanesAgainstCenterline;
        public float LaneWidth => laneWidth;
        public float WaypointSpacing => waypointSpacing;
        public float SpeedLimit => speedLimit;
        public Material RoadSurfaceMaterial => roadSurfaceMaterial;
        public float ShoulderWidth => shoulderWidth;
        public float TextureMeters => textureMeters;
        public Mesh GeneratedSurfaceMesh => generatedSurfaceMesh;
        public string SurfaceAssetId => surfaceAssetId;
        public bool LaneDataIsStale => generatedLaneHash != 0 && generatedLaneHash != CalculateLaneHash();
        public bool SurfaceIsStale => generatedSurfaceMesh != null && generatedSurfaceHash != CalculateSurfaceHash();

        public float ApproximateLength()
        {
            if (centerlineKnots.Count < 2) return 0f;
            float length = 0f;
            Vector3 previous = EvaluateCenterline(0f);
            const int samples = 128;
            for (int i = 1; i <= samples; i++)
            {
                Vector3 current = EvaluateCenterline(i / (float)samples);
                length += Vector3.Distance(previous, current);
                previous = current;
            }
            return length;
        }

        public Mesh BuildSurfaceMesh(int samplesPerKnot = 12)
        {
            if (centerlineKnots.Count < 2) return null;

            RoadNetwork network = GetComponentInParent<RoadNetwork>();
            RoadTrafficSide side = network != null ? network.TrafficSide : RoadTrafficSide.Left;
            float forwardWidth = medianWidth * 0.5f + lanesAlongCenterline * laneWidth;
            float reverseWidth = medianWidth * 0.5f + lanesAgainstCenterline * laneWidth;
            float positiveSideWidth = (side == RoadTrafficSide.Right ? forwardWidth : reverseWidth) + shoulderWidth;
            float negativeSideWidth = (side == RoadTrafficSide.Right ? reverseWidth : forwardWidth) + shoulderWidth;
            positiveSideWidth = Mathf.Max(positiveSideWidth, 1f);
            negativeSideWidth = Mathf.Max(negativeSideWidth, 1f);

            int sampleCount = Mathf.Max(2, (centerlineKnots.Count - 1) * Mathf.Max(2, samplesPerKnot) + 1);
            var vertices = new Vector3[sampleCount * 2];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[(sampleCount - 1) * 6];
            float traveled = 0f;
            Vector3 previousCenter = EvaluateCenterline(0f);

            for (int i = 0; i < sampleCount; i++)
            {
                float t = i / (float)(sampleCount - 1);
                Vector3 center = EvaluateCenterline(t);
                if (i > 0) traveled += Vector3.Distance(previousCenter, center);
                previousCenter = center;

                Vector3 tangent = EvaluateTangent(t);
                Vector3 right = Vector3.Cross(Vector3.up, tangent).normalized;
                int leftIndex = i * 2;
                vertices[leftIndex] = center - right * negativeSideWidth;
                vertices[leftIndex + 1] = center + right * positiveSideWidth;
                uv[leftIndex] = new Vector2(0f, traveled / textureMeters);
                uv[leftIndex + 1] = new Vector2(1f, traveled / textureMeters);

                if (i == sampleCount - 1) continue;
                int triangleIndex = i * 6;
                int nextLeft = leftIndex + 2;
                triangles[triangleIndex] = leftIndex;
                triangles[triangleIndex + 1] = nextLeft;
                triangles[triangleIndex + 2] = leftIndex + 1;
                triangles[triangleIndex + 3] = leftIndex + 1;
                triangles[triangleIndex + 4] = nextLeft;
                triangles[triangleIndex + 5] = nextLeft + 1;
            }

            var mesh = new Mesh { name = $"{name} Road Surface" };
            if (vertices.Length > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public void SetGeneratedSurface(Mesh mesh, string assetId)
        {
            generatedSurfaceMesh = mesh;
            surfaceAssetId = assetId;
            generatedSurfaceHash = CalculateSurfaceHash();
            ApplyGeneratedSurface();
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        public void SetRoadSurfaceMaterial(Material material)
        {
            roadSurfaceMaterial = material;
            ApplyGeneratedSurface();
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        public void ApplyGeneratedSurface()
        {
            if (generatedSurfaceMesh == null) return;
            if (generatedSurfaceObject == null)
            {
                generatedSurfaceObject = new GameObject("Generated Road Surface");
#if UNITY_EDITOR
                if (!Application.isPlaying)
                {
                    UnityEditor.Undo.RegisterCreatedObjectUndo(generatedSurfaceObject, "Create Road Surface");
                    UnityEditor.Undo.SetTransformParent(generatedSurfaceObject.transform, transform, "Parent Road Surface");
                }
                else
#endif
                {
                    generatedSurfaceObject.transform.SetParent(transform, false);
                }
            }

            generatedSurfaceObject.transform.localPosition = Vector3.zero;
            generatedSurfaceObject.transform.localRotation = Quaternion.identity;
            generatedSurfaceObject.transform.localScale = Vector3.one;
            MeshFilter filter = generatedSurfaceObject.GetComponent<MeshFilter>();
            if (filter == null)
            {
#if UNITY_EDITOR
                if (!Application.isPlaying) filter = UnityEditor.Undo.AddComponent<MeshFilter>(generatedSurfaceObject);
                else
#endif
                    filter = generatedSurfaceObject.AddComponent<MeshFilter>();
            }
            MeshRenderer renderer = generatedSurfaceObject.GetComponent<MeshRenderer>();
            if (renderer == null)
            {
#if UNITY_EDITOR
                if (!Application.isPlaying) renderer = UnityEditor.Undo.AddComponent<MeshRenderer>(generatedSurfaceObject);
                else
#endif
                    renderer = generatedSurfaceObject.AddComponent<MeshRenderer>();
            }
            MeshCollider collider = generatedSurfaceObject.GetComponent<MeshCollider>();
            if (collider == null)
            {
#if UNITY_EDITOR
                if (!Application.isPlaying) collider = UnityEditor.Undo.AddComponent<MeshCollider>(generatedSurfaceObject);
                else
#endif
                    collider = generatedSurfaceObject.AddComponent<MeshCollider>();
            }

            filter.sharedMesh = generatedSurfaceMesh;
            collider.sharedMesh = null;
            collider.sharedMesh = generatedSurfaceMesh;
            if (roadSurfaceMaterial != null) renderer.sharedMaterial = roadSurfaceMaterial;
        }

        public RoadLane[] GetLanes() => GetComponentsInChildren<RoadLane>(true);

        public RoadLane[] GetAdjacentLanes(RoadLane lane)
        {
            if (lane == null || lane.Segment != this) return System.Array.Empty<RoadLane>();
            var adjacent = new List<RoadLane>();
            foreach (RoadLane candidate in GetLanes())
            {
                if (candidate == null || candidate == lane || !candidate.IsActive ||
                    candidate.Direction != lane.Direction || Mathf.Abs(candidate.LaneIndex - lane.LaneIndex) != 1)
                    continue;
                adjacent.Add(candidate);
            }
            adjacent.Sort((a, b) => a.LaneIndex.CompareTo(b.LaneIndex));
            return adjacent.ToArray();
        }

        public void AddCenterlineKnot(Vector3 localPosition)
        {
            centerlineKnots.Add(localPosition);
        }

        public void InsertCenterlineKnot(int index, Vector3 localPosition)
        {
            centerlineKnots.Insert(Mathf.Clamp(index, 0, centerlineKnots.Count), localPosition);
        }

        public void SetCenterlineKnot(int index, Vector3 localPosition)
        {
            centerlineKnots[index] = localPosition;
        }

        public void RemoveLastCenterlineKnot()
        {
            if (centerlineKnots.Count > 0)
                centerlineKnots.RemoveAt(centerlineKnots.Count - 1);
        }

        public void RemoveCenterlineKnot(int index)
        {
            if (index >= 0 && index < centerlineKnots.Count)
                centerlineKnots.RemoveAt(index);
        }

        public Vector3 EvaluateCenterline(float t)
        {
            if (centerlineKnots.Count == 0) return Vector3.zero;
            if (centerlineKnots.Count == 1) return centerlineKnots[0];

            float scaled = Mathf.Clamp01(t) * (centerlineKnots.Count - 1);
            int segmentIndex = Mathf.Min(Mathf.FloorToInt(scaled), centerlineKnots.Count - 2);
            float localT = scaled - segmentIndex;
            Vector3 p1 = centerlineKnots[segmentIndex];
            Vector3 p2 = centerlineKnots[segmentIndex + 1];
            Vector3 p0 = segmentIndex > 0 ? centerlineKnots[segmentIndex - 1] : p1 * 2f - p2;
            Vector3 p3 = segmentIndex + 2 < centerlineKnots.Count
                ? centerlineKnots[segmentIndex + 2]
                : p2 * 2f - p1;

            return EvaluateCentripetal(p0, p1, p2, p3, localT);
        }

        public Vector3 EvaluateTangent(float t)
        {
            const float step = 0.001f;
            Vector3 before = EvaluateCenterline(Mathf.Max(0f, t - step));
            Vector3 after = EvaluateCenterline(Mathf.Min(1f, t + step));
            Vector3 tangent = after - before;
            return tangent.sqrMagnitude > 0.0001f ? tangent.normalized : Vector3.forward;
        }

        public void RebuildLanes()
        {
            if (centerlineKnots.Count < 2)
            {
                foreach (RoadLane lane in GetLanes())
                {
                    if (lane == null || lane.Segment != this || !lane.IsActive) continue;
#if UNITY_EDITOR
                    if (!Application.isPlaying) UnityEditor.Undo.RecordObject(lane, "Retire Road Lane");
#endif
                    lane.MarkInactive();
                }
                generatedLaneHash = 0;
#if UNITY_EDITOR
                UnityEditor.EditorUtility.SetDirty(this);
#endif
                return;
            }

            RoadNetwork network = GetComponentInParent<RoadNetwork>();
            RoadTrafficSide side = network != null ? network.TrafficSide : RoadTrafficSide.Left;
            float spacing = waypointSpacing > 0f ? waypointSpacing : network != null ? network.WaypointSpacing : 5f;
            float sideSign = side == RoadTrafficSide.Right ? 1f : -1f;
            List<CenterSample> samples = SampleCenterline(spacing);

            RoadLane[] existing = GetLanes();
            var requestedKeys = new HashSet<string>();
            BuildLanes(RoadLaneDirection.AlongCenterline, lanesAlongCenterline, sideSign,
                samples, spacing, existing, requestedKeys);
            BuildLanes(RoadLaneDirection.AgainstCenterline, lanesAgainstCenterline, -sideSign,
                samples, spacing, existing, requestedKeys);

            foreach (RoadLane lane in existing)
            {
                if (lane == null || lane.Segment != this) continue;
                string key = LaneKey(lane.Direction, lane.LaneIndex);
                if (!requestedKeys.Contains(key))
                {
#if UNITY_EDITOR
                    if (!Application.isPlaying) UnityEditor.Undo.RecordObject(lane, "Retire Road Lane");
                    if (!Application.isPlaying) UnityEditor.EditorUtility.SetDirty(lane);
#endif
                    lane.MarkInactive();
                }
            }

            generatedLaneHash = CalculateLaneHash();
            RoadNetwork networkForSafety = GetComponentInParent<RoadNetwork>();
            if (networkForSafety != null) networkForSafety.RefreshJunctionSafetyCaches();

#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        private void BuildLanes(RoadLaneDirection direction, int count, float sideSign,
            List<CenterSample> samples, float spacing, RoadLane[] existing, HashSet<string> requestedKeys)
        {
            for (int laneIndex = 0; laneIndex < count; laneIndex++)
            {
                string key = LaneKey(direction, laneIndex);
                requestedKeys.Add(key);

                RoadLane lane = FindLane(existing, direction, laneIndex);
                if (lane == null) lane = CreateLane(direction, laneIndex);

#if UNITY_EDITOR
                if (!Application.isPlaying) UnityEditor.Undo.RecordObject(lane, "Generate Road Lane");
#endif

                var points = CreateLaneWaypoints(samples, direction, sideSign, laneIndex);
                lane.SetGeneratedData(this, direction, laneIndex, points);
            }
        }

        private RoadLane CreateLane(RoadLaneDirection direction, int laneIndex)
        {
            var laneObject = new GameObject(LaneKey(direction, laneIndex));
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEditor.Undo.RegisterCreatedObjectUndo(laneObject, "Create Road Lane");
                UnityEditor.Undo.SetTransformParent(laneObject.transform, transform, "Parent Road Lane");
            }
            else
#endif
            {
                laneObject.transform.SetParent(transform, false);
            }
            laneObject.transform.localPosition = Vector3.zero;
            laneObject.transform.localRotation = Quaternion.identity;
            laneObject.transform.localScale = Vector3.one;
#if UNITY_EDITOR
            if (!Application.isPlaying) return UnityEditor.Undo.AddComponent<RoadLane>(laneObject);
#endif
            return laneObject.AddComponent<RoadLane>();
        }

        private static RoadLane FindLane(RoadLane[] candidates, RoadLaneDirection direction, int laneIndex)
        {
            foreach (RoadLane lane in candidates)
            {
                if (lane != null && lane.Direction == direction && lane.LaneIndex == laneIndex)
                    return lane;
            }
            return null;
        }

        private List<RoadLaneWaypoint> CreateLaneWaypoints(List<CenterSample> samples,
            RoadLaneDirection direction, float sideSign, int laneIndex)
        {
            var lanePositions = new List<Vector3>(samples.Count);
            float lateralDistance = medianWidth * 0.5f + (laneIndex + 0.5f) * laneWidth;
            float offset = sideSign * lateralDistance;

            for (int i = 0; i < samples.Count; i++)
            {
                int sampleIndex = direction == RoadLaneDirection.AlongCenterline ? i : samples.Count - 1 - i;
                CenterSample sample = samples[sampleIndex];
                Vector3 right = Vector3.Cross(Vector3.up, sample.tangent).normalized;
                lanePositions.Add(sample.position + right * offset);
            }

            var waypoints = new List<RoadLaneWaypoint>(lanePositions.Count);
            for (int i = 0; i < lanePositions.Count; i++)
            {
                Vector3 forward;
                if (i + 1 < lanePositions.Count)
                    forward = lanePositions[i + 1] - lanePositions[i];
                else
                    forward = lanePositions[i] - lanePositions[i - 1];

                if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
                waypoints.Add(new RoadLaneWaypoint(lanePositions[i], forward.normalized, speedLimit));
            }
            return waypoints;
        }

        private List<CenterSample> SampleCenterline(float spacing)
        {
            int resolution = Mathf.Max(32, (centerlineKnots.Count - 1) * 32);
            var dense = new List<CenterSample>(resolution + 1);
            Vector3 previous = EvaluateCenterline(0f);
            dense.Add(new CenterSample(0f, previous, EvaluateTangent(0f), 0f));
            float totalLength = 0f;

            for (int i = 1; i <= resolution; i++)
            {
                float t = i / (float)resolution;
                Vector3 position = EvaluateCenterline(t);
                totalLength += Vector3.Distance(previous, position);
                dense.Add(new CenterSample(t, position, EvaluateTangent(t), totalLength));
                previous = position;
            }

            var samples = new List<CenterSample>();
            float step = Mathf.Max(0.25f, spacing);
            for (float distance = 0f; distance < totalLength; distance += step)
                samples.Add(FindSampleAtDistance(dense, distance));
            samples.Add(dense[dense.Count - 1]);
            return samples;
        }

        private static CenterSample FindSampleAtDistance(List<CenterSample> samples, float distance)
        {
            for (int i = 1; i < samples.Count; i++)
            {
                if (samples[i].distance < distance) continue;
                CenterSample before = samples[i - 1];
                CenterSample after = samples[i];
                float span = after.distance - before.distance;
                float t = span > 0.0001f ? (distance - before.distance) / span : 0f;
                return new CenterSample(Mathf.Lerp(before.t, after.t, t),
                    Vector3.Lerp(before.position, after.position, t),
                    Vector3.Slerp(before.tangent, after.tangent, t).normalized, distance);
            }
            return samples[samples.Count - 1];
        }

        private static Vector3 EvaluateCentripetal(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            const float alpha = 0.5f;
            float t0 = 0f;
            float t1 = t0 + Mathf.Pow(Mathf.Max(Vector3.Distance(p0, p1), 0.0001f), alpha);
            float t2 = t1 + Mathf.Pow(Mathf.Max(Vector3.Distance(p1, p2), 0.0001f), alpha);
            float t3 = t2 + Mathf.Pow(Mathf.Max(Vector3.Distance(p2, p3), 0.0001f), alpha);
            float current = Mathf.Lerp(t1, t2, t);

            Vector3 a1 = Blend(p0, p1, t0, t1, current);
            Vector3 a2 = Blend(p1, p2, t1, t2, current);
            Vector3 a3 = Blend(p2, p3, t2, t3, current);
            Vector3 b1 = Blend(a1, a2, t0, t2, current);
            Vector3 b2 = Blend(a2, a3, t1, t3, current);
            return Blend(b1, b2, t1, t2, current);
        }

        private static Vector3 Blend(Vector3 a, Vector3 b, float ta, float tb, float t)
        {
            float denominator = Mathf.Max(tb - ta, 0.0001f);
            return a * ((tb - t) / denominator) + b * ((t - ta) / denominator);
        }

        private static string LaneKey(RoadLaneDirection direction, int laneIndex) =>
            $"{direction} {laneIndex + 1:00}";

        private int CalculateLaneHash()
        {
            unchecked
            {
                int hash = 17;
                foreach (Vector3 knot in centerlineKnots) hash = hash * 31 + knot.GetHashCode();
                hash = hash * 31 + lanesAlongCenterline;
                hash = hash * 31 + lanesAgainstCenterline;
                hash = hash * 31 + laneWidth.GetHashCode();
                hash = hash * 31 + medianWidth.GetHashCode();
                hash = hash * 31 + waypointSpacing.GetHashCode();
                hash = hash * 31 + speedLimit.GetHashCode();
                RoadNetwork network = GetComponentInParent<RoadNetwork>();
                if (network != null)
                {
                    hash = hash * 31 + (int)network.TrafficSide;
                    hash = hash * 31 + network.WaypointSpacing.GetHashCode();
                }
                return hash;
            }
        }

        private int CalculateSurfaceHash()
        {
            unchecked
            {
                int hash = CalculateLaneHash();
                hash = hash * 31 + shoulderWidth.GetHashCode();
                hash = hash * 31 + textureMeters.GetHashCode();
                return hash;
            }
        }

        private readonly struct CenterSample
        {
            public readonly float t;
            public readonly Vector3 position;
            public readonly Vector3 tangent;
            public readonly float distance;

            public CenterSample(float parameter, Vector3 point, Vector3 direction, float traveledDistance)
            {
                t = parameter;
                position = point;
                tangent = direction;
                distance = traveledDistance;
            }
        }
    }
}
