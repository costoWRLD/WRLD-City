using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
using WrldCity.Traffic;

namespace WrldCity.Roads
{
    public enum RoadLaneMovementType
    {
        Straight,
        Left,
        Right,
        UTurn,
        Unknown
    }

    [System.Serializable]
    public struct RoadConnectorPoint
    {
        public Vector3 localPosition;
        public Vector3 localForward;

        public RoadConnectorPoint(Vector3 position, Vector3 forward)
        {
            localPosition = position;
            localForward = forward;
        }
    }

    [DisallowMultipleComponent]
    public sealed class RoadLaneConnection : MonoBehaviour, ISerializationCallbackReceiver
    {
        [SerializeField] private RoadLane fromLane;
        [SerializeField] private RoadLane toLane;
        [SerializeField] private int fromWaypointIndex = -1;
        [SerializeField] private int toWaypointIndex;
        [SerializeField] private TrafficLightController trafficLight;
        [SerializeField] private bool hasPriority;
        [SerializeField] private RoadVehicleClass allowedVehicles = RoadVehicleClass.All;
        [SerializeField, Min(0.25f)] private float waypointSpacing = 3f;
        [SerializeField] private List<RoadConnectorPoint> connectorPoints = new List<RoadConnectorPoint>();
        [FormerlySerializedAs("waypoints"), SerializeField, HideInInspector]
        private List<RoadLaneWaypoint> legacyWaypoints = new List<RoadLaneWaypoint>();
        [SerializeField] private Vector3 generatedStartAnchor;
        [SerializeField] private Vector3 generatedEndAnchor;
        [SerializeField] private bool hasGeneratedAnchors;
        [SerializeField, HideInInspector] private int generatedLaneStateHash;

        public RoadLane FromLane => fromLane;
        public RoadLane ToLane => toLane;
        public int FromWaypointIndex => ResolveFromIndex();
        public int ToWaypointIndex => ResolveToIndex();
        public int StoredFromWaypointIndex => fromWaypointIndex;
        public int StoredToWaypointIndex => toWaypointIndex;
        public bool HasValidWaypointIndices => fromLane != null && toLane != null &&
            fromLane.Waypoints.Count > 0 && toLane.Waypoints.Count > 0 &&
            fromWaypointIndex >= -1 && fromWaypointIndex < fromLane.Waypoints.Count &&
            toWaypointIndex >= 0 && toWaypointIndex < toLane.Waypoints.Count;
        public bool HasValidTravelDirection
        {
            get
            {
                if (!HasValidWaypointIndices || connectorPoints == null || connectorPoints.Count < 2) return false;
                Vector3 incoming = fromLane.GetWorldForward(FromWaypointIndex);
                Vector3 connectorStart = GetWorldPosition(1) - GetWorldPosition(0);
                Vector3 connectorEnd = GetWorldPosition(connectorPoints.Count - 1) - GetWorldPosition(connectorPoints.Count - 2);
                Vector3 outgoing = toLane.GetWorldForward(ToWaypointIndex);
                incoming.y = connectorStart.y = connectorEnd.y = outgoing.y = 0f;
                return incoming.sqrMagnitude > 0.0001f && connectorStart.sqrMagnitude > 0.0001f &&
                       connectorEnd.sqrMagnitude > 0.0001f && outgoing.sqrMagnitude > 0.0001f &&
                       Vector3.Dot(incoming.normalized, connectorStart.normalized) > 0f &&
                       Vector3.Dot(connectorEnd.normalized, outgoing.normalized) > 0f;
            }
        }
        public TrafficLightController TrafficLight => trafficLight;
        public bool HasPriority => hasPriority;
        public RoadVehicleClass AllowedVehicles => allowedVehicles;
        public bool IsMovementEnabled => isActiveAndEnabled && gameObject.activeInHierarchy;
        public bool HasGeneratedConnector => connectorPoints != null && connectorPoints.Count >= 2;
        public bool HasGenerationSnapshot => hasGeneratedAnchors && generatedLaneStateHash != 0;
        public bool NeedsGenerationSnapshot => hasGeneratedAnchors && generatedLaneStateHash == 0;
        public bool ConnectorIsStale => HasGenerationSnapshot && generatedLaneStateHash != CalculateLaneStateHash();
        public RoadLaneMovementType MovementType => GetMovementType();
        public bool AllowsVehicle(RoadVehicleClass vehicleClass) => (allowedVehicles & vehicleClass) != 0;
        public float ApproximateLength
        {
            get
            {
                float distance = 0f;
                for (int i = 1; i < connectorPoints.Count; i++)
                    distance += Vector3.Distance(GetWorldPosition(i - 1), GetWorldPosition(i));
                return distance;
            }
        }
        public bool RequiresStop
        {
            get
            {
                RoadJunctionController junctionController = GetComponentInParent<RoadJunctionController>();
                RoadJunction junction = GetComponentInParent<RoadJunction>();
                if (junctionController != null && junction != null &&
                    junction.ControlMode == RoadJunctionControlMode.TrafficLights)
                    return !junctionController.CanProceed(this);
                return trafficLight != null && trafficLight.RequiresStop;
            }
        }
        public IReadOnlyList<RoadConnectorPoint> Waypoints => connectorPoints;

        private void OnEnable() => RefreshJunctionSystems();
        private void OnDisable() => RefreshJunctionSystems();
        private void OnValidate() => RefreshJunctionSystems();
        private void OnDestroy() => RefreshJunctionSystems();

        private void RefreshJunctionSystems()
        {
            RoadJunctionController controller = GetComponentInParent<RoadJunctionController>();
            if (controller != null) controller.RefreshMovementSafety();
            else GetComponentInParent<RoadJunction>()?.RefreshMovementConflicts();
        }

        public void SetLanes(RoadLane source, int sourceIndex, RoadLane destination, int destinationIndex)
        {
            fromLane = source;
            toLane = destination;
            fromWaypointIndex = sourceIndex;
            toWaypointIndex = destinationIndex;
        }

        private int ResolveFromIndex() => fromLane == null || fromLane.Waypoints.Count == 0
            ? 0 : Mathf.Clamp(fromWaypointIndex < 0 ? fromLane.Waypoints.Count - 1 : fromWaypointIndex, 0, fromLane.Waypoints.Count - 1);

        private int ResolveToIndex() => toLane == null || toLane.Waypoints.Count == 0
            ? 0 : Mathf.Clamp(toWaypointIndex, 0, toLane.Waypoints.Count - 1);

        public void GenerateConnector()
        {
            if (fromLane == null || toLane == null || fromLane.Waypoints.Count < 2 || toLane.Waypoints.Count < 2)
                return;

            int sourceIndex = ResolveFromIndex();
            int destinationIndex = ResolveToIndex();
            Vector3 start = fromLane.GetWorldPosition(sourceIndex);
            Vector3 startForward = fromLane.GetWorldForward(sourceIndex);
            Vector3 end = toLane.GetWorldPosition(destinationIndex);
            Vector3 endForward = toLane.GetWorldForward(destinationIndex);
            float distance = Vector3.Distance(start, end);
            float handleLength = Mathf.Min(distance * 0.4f, 8f);

            Vector3 control1 = start + startForward * handleLength;
            Vector3 control2 = end - endForward * handleLength;
            List<Vector3> worldPoints = SampleBezierByDistance(start, control1, control2, end, waypointSpacing);

            connectorPoints.Clear();
            for (int i = 0; i < worldPoints.Count; i++)
            {
                Vector3 forward = i + 1 < worldPoints.Count
                    ? worldPoints[i + 1] - worldPoints[i]
                    : worldPoints[i] - worldPoints[i - 1];
                if (forward.sqrMagnitude < 0.0001f) forward = endForward;
                connectorPoints.Add(new RoadConnectorPoint(transform.InverseTransformPoint(worldPoints[i]),
                    transform.InverseTransformDirection(forward.normalized)));
            }

            generatedStartAnchor = transform.InverseTransformPoint(start);
            generatedEndAnchor = transform.InverseTransformPoint(end);
            hasGeneratedAnchors = true;
            generatedLaneStateHash = CalculateLaneStateHash();

#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
            RoadJunctionController controller = GetComponentInParent<RoadJunctionController>();
            if (controller != null) controller.RefreshMovementSafety();
            else GetComponentInParent<RoadJunction>()?.RefreshMovementConflicts();
        }

        public bool CaptureLaneStateSnapshot()
        {
            if (!hasGeneratedAnchors || fromLane == null || toLane == null || !HasValidWaypointIndices)
                return false;
            generatedLaneStateHash = CalculateLaneStateHash();
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
            return true;
        }

        public Vector3 GetWorldPosition(int index)
        {
            if (index < 0 || index >= connectorPoints.Count) return transform.position;
            if (fromLane == null || toLane == null || fromLane.Waypoints.Count == 0 || toLane.Waypoints.Count == 0)
                return transform.TransformPoint(connectorPoints[index].localPosition);

            Vector3 currentStart = transform.InverseTransformPoint(
                fromLane.GetWorldPosition(ResolveFromIndex()));
            Vector3 currentEnd = transform.InverseTransformPoint(toLane.GetWorldPosition(ResolveToIndex()));
            if (index == 0) return transform.TransformPoint(currentStart);
            if (index == connectorPoints.Count - 1) return transform.TransformPoint(currentEnd);

            Vector3 oldStart = hasGeneratedAnchors ? generatedStartAnchor : connectorPoints[0].localPosition;
            Vector3 oldEnd = hasGeneratedAnchors ? generatedEndAnchor : connectorPoints[connectorPoints.Count - 1].localPosition;
            float t = index / (float)(connectorPoints.Count - 1);
            Vector3 oldChordPoint = Vector3.Lerp(oldStart, oldEnd, t);
            Vector3 newChordPoint = Vector3.Lerp(currentStart, currentEnd, t);
            Vector3 remappedPoint = newChordPoint + (connectorPoints[index].localPosition - oldChordPoint);
            return transform.TransformPoint(remappedPoint);
        }

        public Vector3 GetWorldForward(int index)
        {
            if (connectorPoints.Count > 1)
            {
                int previous = Mathf.Max(0, index - 1);
                int next = Mathf.Min(connectorPoints.Count - 1, index + 1);
                Vector3 direction = GetWorldPosition(next) - GetWorldPosition(previous);
                if (direction.sqrMagnitude > 0.0001f) return direction.normalized;
            }
            return index >= 0 && index < connectorPoints.Count
                ? transform.TransformDirection(connectorPoints[index].localForward).normalized
                : transform.forward;
        }
        public void SetWaypointPosition(int index, Vector3 localPosition)
        {
            if (index < 0 || index >= connectorPoints.Count) return;
            RoadConnectorPoint point = connectorPoints[index];
            point.localPosition = localPosition;
            connectorPoints[index] = point;
            RoadJunctionController controller = GetComponentInParent<RoadJunctionController>();
            if (controller != null) controller.RefreshMovementSafety();
            else GetComponentInParent<RoadJunction>()?.RefreshMovementConflicts();
        }

        public List<string> ValidateMovement(RoadNetwork network)
        {
            var issues = new List<string>();
            if (fromLane == null || toLane == null)
            {
                issues.Add("Assign both the incoming lane and outgoing lane.");
                return issues;
            }

            if (network != null)
            {
                RoadLane[] networkLanes = network.GetLanes();
                if (System.Array.IndexOf(networkLanes, fromLane) < 0)
                    issues.Add($"Incoming lane '{fromLane.name}' is not part of the junction's Road Network.");
                if (System.Array.IndexOf(networkLanes, toLane) < 0)
                    issues.Add($"Outgoing lane '{toLane.name}' is not part of the junction's Road Network.");
            }

            if (!fromLane.IsActive) issues.Add($"Incoming lane '{fromLane.name}' is inactive.");
            if (!toLane.IsActive) issues.Add($"Outgoing lane '{toLane.name}' is inactive.");
            if (fromLane.Waypoints.Count < 2) issues.Add($"Incoming lane '{fromLane.name}' has fewer than two waypoints.");
            if (toLane.Waypoints.Count < 2) issues.Add($"Outgoing lane '{toLane.name}' has fewer than two waypoints.");

            if (fromWaypointIndex < -1 || fromWaypointIndex >= fromLane.Waypoints.Count)
                issues.Add("Incoming waypoint index is outside the lane.");
            if (toWaypointIndex < 0 || toWaypointIndex >= toLane.Waypoints.Count)
                issues.Add("Outgoing waypoint index is outside the lane.");
            if (!HasGeneratedConnector)
            {
                issues.Add("Connector path is missing; generate or restore its connector points.");
                return issues;
            }
            if (hasGeneratedAnchors && generatedLaneStateHash == 0)
                issues.Add("This older generated connector has no lane snapshot; track its current lane geometry to enable stale-path checks without changing its shape.");
            if (ConnectorIsStale)
                issues.Add("Connected lane geometry changed after this connector was generated; regenerate or reshape it.");

            int sourceIndex = ResolveFromIndex();
            int destinationIndex = ResolveToIndex();
            Vector3 sourceForward = fromLane.GetWorldForward(sourceIndex);
            Vector3 connectorStartForward = GetWorldPosition(1) - GetWorldPosition(0);
            Vector3 connectorEndForward = GetWorldPosition(connectorPoints.Count - 1) - GetWorldPosition(connectorPoints.Count - 2);
            Vector3 destinationForward = toLane.GetWorldForward(destinationIndex);
            sourceForward.y = 0f;
            connectorStartForward.y = 0f;
            connectorEndForward.y = 0f;
            destinationForward.y = 0f;
            if (sourceForward.sqrMagnitude > 0.0001f && connectorStartForward.sqrMagnitude > 0.0001f &&
                Vector3.Dot(sourceForward.normalized, connectorStartForward.normalized) <= 0f)
                issues.Add("Connector leaves against the incoming lane direction.");
            if (connectorEndForward.sqrMagnitude > 0.0001f && destinationForward.sqrMagnitude > 0.0001f &&
                Vector3.Dot(connectorEndForward.normalized, destinationForward.normalized) <= 0f)
                issues.Add("Connector enters against the outgoing lane direction.");

            if ((allowedVehicles & fromLane.AllowedVehicles & toLane.AllowedVehicles) == 0)
                issues.Add("No vehicle class is allowed on this movement and both connected lanes.");
            return issues;
        }

        private RoadLaneMovementType GetMovementType()
        {
            if (fromLane == null || toLane == null || fromLane.Waypoints.Count == 0 || toLane.Waypoints.Count == 0)
                return RoadLaneMovementType.Unknown;
            Vector3 incoming = fromLane.GetWorldForward(ResolveFromIndex());
            Vector3 outgoing = toLane.GetWorldForward(ResolveToIndex());
            incoming.y = 0f;
            outgoing.y = 0f;
            if (incoming.sqrMagnitude < 0.0001f || outgoing.sqrMagnitude < 0.0001f)
                return RoadLaneMovementType.Unknown;
            float angle = Vector3.SignedAngle(incoming.normalized, outgoing.normalized, Vector3.up);
            if (Mathf.Abs(angle) >= 145f) return RoadLaneMovementType.UTurn;
            if (Mathf.Abs(angle) <= 35f) return RoadLaneMovementType.Straight;
            return angle > 0f ? RoadLaneMovementType.Right : RoadLaneMovementType.Left;
        }

        private int CalculateLaneStateHash()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + fromWaypointIndex;
                hash = hash * 31 + toWaypointIndex;
                hash = hash * 31 + waypointSpacing.GetHashCode();
                hash = AddLaneStateHash(hash, fromLane);
                hash = AddLaneStateHash(hash, toLane);
                return hash == 0 ? 1 : hash;
            }
        }

        private static int AddLaneStateHash(int hash, RoadLane lane)
        {
            unchecked
            {
                if (lane == null) return hash * 31;
                hash = hash * 31 + (int)lane.Direction;
                hash = hash * 31 + lane.Waypoints.Count;
                string laneId = lane.LaneId;
                if (laneId != null)
                    for (int i = 0; i < laneId.Length; i++) hash = hash * 31 + laneId[i];
                for (int i = 0; i < lane.Waypoints.Count; i++)
                {
                    hash = hash * 31 + lane.GetWorldPosition(i).GetHashCode();
                    hash = hash * 31 + lane.GetWorldForward(i).GetHashCode();
                }
                return hash;
            }
        }

        private static List<Vector3> SampleBezierByDistance(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float spacing)
        {
            const int resolution = 48;
            var dense = new List<Vector3>(resolution + 1);
            var distances = new List<float>(resolution + 1);
            dense.Add(p0);
            distances.Add(0f);
            Vector3 previous = p0;
            float totalDistance = 0f;

            for (int i = 1; i <= resolution; i++)
            {
                Vector3 point = EvaluateBezier(p0, p1, p2, p3, i / (float)resolution);
                totalDistance += Vector3.Distance(previous, point);
                dense.Add(point);
                distances.Add(totalDistance);
                previous = point;
            }

            var result = new List<Vector3> { p0 };
            float step = Mathf.Max(0.25f, spacing);
            for (float target = step; target < totalDistance; target += step)
            {
                for (int i = 1; i < distances.Count; i++)
                {
                    if (distances[i] < target) continue;
                    float span = distances[i] - distances[i - 1];
                    float blend = span > 0.0001f ? (target - distances[i - 1]) / span : 0f;
                    result.Add(Vector3.Lerp(dense[i - 1], dense[i], blend));
                    break;
                }
            }
            result.Add(p3);
            return result;
        }

        private static Vector3 EvaluateBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float oneMinusT = 1f - t;
            return oneMinusT * oneMinusT * oneMinusT * p0 +
                   3f * oneMinusT * oneMinusT * t * p1 +
                   3f * oneMinusT * t * t * p2 +
                   t * t * t * p3;
        }

        public void OnBeforeSerialize()
        {
            if (connectorPoints == null) connectorPoints = new List<RoadConnectorPoint>();
        }

        public void OnAfterDeserialize()
        {
            if (connectorPoints == null) connectorPoints = new List<RoadConnectorPoint>();
            if (legacyWaypoints == null || legacyWaypoints.Count == 0) return;
            if (connectorPoints.Count == 0)
            {
                for (int i = 0; i < legacyWaypoints.Count; i++)
                    connectorPoints.Add(new RoadConnectorPoint(legacyWaypoints[i].localPosition,
                        legacyWaypoints[i].localForward));
            }
            legacyWaypoints.Clear();
        }
    }
}
