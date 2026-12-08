using System.Collections.Generic;
using UnityEngine;
using WrldCity.Traffic;

namespace WrldCity.Roads
{
    public enum RoadJunctionKind
    {
        Intersection,
        Corner,
        Merge,
        Split,
        Custom
    }

    public enum RoadJunctionControlMode
    {
        Uncontrolled,
        TrafficLights,
        Priority,
        Stop,
        GiveWay,
        Roundabout,
        ZipperMerge
    }

    [DisallowMultipleComponent]
    public sealed class RoadJunction : MonoBehaviour
    {
        private const int CurrentConflictModelVersion = 2;

        [SerializeField] private RoadNetwork roadNetwork;
        [SerializeField] private RoadJunctionKind kind = RoadJunctionKind.Intersection;
        [SerializeField] private RoadJunctionControlMode controlMode = RoadJunctionControlMode.Uncontrolled;
        [SerializeField, HideInInspector] private bool controlModeConfigured;
        [SerializeField] private bool showMovementPaths = true;
        [SerializeField] private List<RoadMovementConflict> movementConflicts = new List<RoadMovementConflict>();
        [SerializeField, Min(0.1f)] private float conflictClearance = 2.5f;
        [SerializeField, HideInInspector] private int conflictGeometryHash;
        [SerializeField, HideInInspector] private int conflictModelVersion;
        [System.NonSerialized] private int lastGeometryCheckFrame = -1;
        [System.NonSerialized] private int conflictRevision;
        [SerializeField, Min(1f)] private float connectionRadius = 18f;
        [SerializeField, Min(1f)] private float maximumEndpointGap = 24f;

        private readonly Dictionary<RoadLaneConnection, RoadGraphVehicle> activeMovements =
            new Dictionary<RoadLaneConnection, RoadGraphVehicle>();
        private RoadLane lastZipperLane;

        public float ConnectionRadius => connectionRadius;
        public float MaximumEndpointGap => maximumEndpointGap;
        public RoadJunctionKind Kind => kind;
        public RoadJunctionControlMode ControlMode => controlMode;
        public bool ControlModeConfigured => controlModeConfigured;
        public bool ShowMovementPaths => showMovementPaths;
        public float ConflictClearance => conflictClearance;
        public int ConflictRevision => conflictRevision;
        public IReadOnlyList<RoadMovementConflict> MovementConflicts
        {
            get
            {
                EnsureConflictData();
                return movementConflicts;
            }
        }
        public RoadNetwork Network => roadNetwork != null ? roadNetwork : GetComponentInParent<RoadNetwork>();
        public RoadLaneConnection[] GetConnections() => GetComponentsInChildren<RoadLaneConnection>(true);

        private void OnEnable() => EnsureConflictData();

        private void OnValidate()
        {
            lastGeometryCheckFrame = -1;
            if (movementConflicts == null) movementConflicts = new List<RoadMovementConflict>();
            conflictClearance = Mathf.Max(0.1f, conflictClearance);
            EnsureConflictData();
            RoadJunctionController controller = GetComponent<RoadJunctionController>();
            if (controller != null) controller.RefreshMovementSafety();
        }

        public void RefreshMovementConflicts()
        {
            lastGeometryCheckFrame = -1;
            EnsureConflictData();
        }

        public void RebuildConflictData()
        {
            if (movementConflicts == null) movementConflicts = new List<RoadMovementConflict>();
            var previousRules = new Dictionary<(RoadLaneConnection, RoadLaneConnection), RoadMovementConflictRule>();
            foreach (RoadMovementConflict previous in movementConflicts)
                if (previous != null && previous.first != null && previous.second != null)
                    previousRules[(previous.first, previous.second)] = previous.rule;

            movementConflicts.Clear();
            RoadLaneConnection[] movements = GetConnections();
            for (int i = 0; i < movements.Length; i++)
            {
                RoadLaneConnection first = movements[i];
                if (first == null || !first.IsMovementEnabled || first.Waypoints.Count < 2) continue;
                for (int j = i + 1; j < movements.Length; j++)
                {
                    RoadLaneConnection second = movements[j];
                    if (second == null || !second.IsMovementEnabled || second.Waypoints.Count < 2 ||
                        !TryFindConflictZone(first, second, conflictClearance, out Vector3 zone, out float clearance)) continue;

                    RoadMovementConflictRule rule = previousRules.TryGetValue((first, second), out RoadMovementConflictRule oldRule)
                        ? oldRule : previousRules.TryGetValue((second, first), out oldRule)
                            ? oldRule : RoadMovementConflictRule.Conflict;
                    movementConflicts.Add(new RoadMovementConflict
                    {
                        first = first,
                        second = second,
                        rule = rule,
                        zoneCenter = zone,
                        clearance = clearance
                    });
                }
            }
            conflictGeometryHash = CalculateConflictGeometryHash();
            conflictModelVersion = CurrentConflictModelVersion;
            conflictRevision++;
            lastGeometryCheckFrame = Time.frameCount;
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
            RoadJunctionController controller = GetComponent<RoadJunctionController>();
            if (controller != null) controller.RefreshMovementSafety();
        }

        public bool TryGetConflict(RoadLaneConnection first, RoadLaneConnection second,
            out RoadMovementConflict conflict)
        {
            EnsureConflictData();
            foreach (RoadMovementConflict candidate in movementConflicts)
            {
                if (candidate == null) continue;
                if ((candidate.first == first && candidate.second == second) ||
                    (candidate.first == second && candidate.second == first))
                {
                    conflict = candidate;
                    return true;
                }
            }
            conflict = null;
            return false;
        }

        public bool AreMovementsConflicting(RoadLaneConnection first, RoadLaneConnection second)
        {
            return first != null && second != null && first != second &&
                   TryGetConflict(first, second, out RoadMovementConflict conflict) &&
                   conflict.rule == RoadMovementConflictRule.Conflict;
        }

        private void EnsureConflictData()
        {
            if (lastGeometryCheckFrame == Time.frameCount) return;
            lastGeometryCheckFrame = Time.frameCount;
            int currentHash = CalculateConflictGeometryHash();
            if (currentHash != conflictGeometryHash || conflictModelVersion != CurrentConflictModelVersion)
                RebuildConflictData();
        }

        private int CalculateConflictGeometryHash()
        {
            unchecked
            {
                int hash = 17 * 31 + conflictClearance.GetHashCode();
                RoadLaneConnection[] movements = GetConnections();
                for (int i = 0; i < movements.Length; i++)
                {
                    RoadLaneConnection movement = movements[i];
                    if (movement == null) continue;
                    hash = AddStringHash(hash, movement.name);
                    hash = AddStringHash(hash, movement.FromLane != null ? movement.FromLane.LaneId : null);
                    hash = AddStringHash(hash, movement.ToLane != null ? movement.ToLane.LaneId : null);
                    hash = hash * 31 + (movement.IsMovementEnabled ? 1 : 0);
                    for (int p = 0; p < movement.Waypoints.Count; p++)
                        hash = hash * 31 + movement.GetWorldPosition(p).GetHashCode();
                }
                return hash == 0 ? 1 : hash;
            }
        }

        private static int AddStringHash(int hash, string value)
        {
            unchecked
            {
                hash = hash * 31 + (value == null ? 0 : value.Length);
                if (value != null)
                    for (int i = 0; i < value.Length; i++) hash = hash * 31 + value[i];
                return hash;
            }
        }

        private static bool TryFindConflictZone(RoadLaneConnection first, RoadLaneConnection second,
            float requiredClearance, out Vector3 zone, out float nearestDistance)
        {
            zone = Vector3.zero;
            nearestDistance = float.MaxValue;
            bool found = false;
            bool shareDeparture = first.FromLane != null && first.FromLane == second.FromLane &&
                                  first.FromWaypointIndex == second.FromWaypointIndex;
            float sharedDepartureLength = Mathf.Max(3f, requiredClearance * 2f);
            float[] firstPathDistances = GetCumulativePathDistances(first);
            float[] secondPathDistances = GetCumulativePathDistances(second);
            for (int i = 0; i + 1 < first.Waypoints.Count; i++)
            {
                Vector3 a0 = first.GetWorldPosition(i);
                Vector3 a1 = first.GetWorldPosition(i + 1);
                float firstSegmentLength = Vector3.Distance(a0, a1);
                for (int j = 0; j + 1 < second.Waypoints.Count; j++)
                {
                    Vector3 b0 = second.GetWorldPosition(j);
                    Vector3 b1 = second.GetWorldPosition(j + 1);
                    float secondSegmentLength = Vector3.Distance(b0, b1);
                    ClosestPointsOnSegments(a0, a1, b0, b1,
                        out Vector3 closestA, out Vector3 closestB, out float firstT, out float secondT);

                    if (shareDeparture &&
                        firstPathDistances[i] + firstSegmentLength * firstT <= sharedDepartureLength &&
                        secondPathDistances[j] + secondSegmentLength * secondT <= sharedDepartureLength)
                        continue;

                    Vector3 separation = closestA - closestB;
                    float verticalGap = Mathf.Abs(separation.y);
                    separation.y = 0f;
                    float horizontalGap = separation.magnitude;
                    if (verticalGap > 2.5f || horizontalGap >= nearestDistance) continue;
                    nearestDistance = horizontalGap;
                    zone = (closestA + closestB) * 0.5f;
                    found = true;
                }
            }
            return found && nearestDistance < requiredClearance;
        }

        private static float[] GetCumulativePathDistances(RoadLaneConnection movement)
        {
            int count = movement.Waypoints.Count;
            var distances = new float[count];
            for (int i = 1; i < count; i++)
                distances[i] = distances[i - 1] +
                               Vector3.Distance(movement.GetWorldPosition(i - 1), movement.GetWorldPosition(i));
            return distances;
        }

        private static void ClosestPointsOnSegments(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2,
            out Vector3 c1, out Vector3 c2, out float segmentT1, out float segmentT2)
        {
            Vector3 d1 = q1 - p1;
            Vector3 d2 = q2 - p2;
            Vector3 r = p1 - p2;
            float a = Vector3.Dot(d1, d1);
            float e = Vector3.Dot(d2, d2);
            float f = Vector3.Dot(d2, r);
            float s;
            float t;
            if (a <= 0.000001f && e <= 0.000001f)
            {
                c1 = p1;
                c2 = p2;
                segmentT1 = 0f;
                segmentT2 = 0f;
                return;
            }
            if (a <= 0.000001f)
            {
                s = 0f;
                t = Mathf.Clamp01(f / e);
            }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 0.000001f)
                {
                    t = 0f;
                    s = Mathf.Clamp01(-c / a);
                }
                else
                {
                    float b = Vector3.Dot(d1, d2);
                    float denominator = a * e - b * b;
                    s = Mathf.Abs(denominator) > 0.000001f ? Mathf.Clamp01((b * f - c * e) / denominator) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f)
                    {
                        t = 0f;
                        s = Mathf.Clamp01(-c / a);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = Mathf.Clamp01((b - c) / a);
                    }
                }
            }
            c1 = p1 + d1 * s;
            c2 = p2 + d2 * t;
            segmentT1 = s;
            segmentT2 = t;
        }

        public RoadLaneConnection[] GetMovementsFrom(RoadLane lane)
        {
            var result = new List<RoadLaneConnection>();
            if (lane == null) return result.ToArray();
            foreach (RoadLaneConnection movement in GetConnections())
                if (movement != null && movement.IsMovementEnabled && movement.FromLane == lane)
                    result.Add(movement);
            return result.ToArray();
        }

        public RoadLaneConnection[] GetMovementsTo(RoadLane lane)
        {
            var result = new List<RoadLaneConnection>();
            if (lane == null) return result.ToArray();
            foreach (RoadLaneConnection movement in GetConnections())
                if (movement != null && movement.IsMovementEnabled && movement.ToLane == lane)
                    result.Add(movement);
            return result.ToArray();
        }

        public List<string> ValidateJunction()
        {
            EnsureConflictData();
            var issues = new List<string>();
            RoadNetwork network = Network;
            if (network == null)
                issues.Add($"{name}: assign this junction to a Road Network.");

            RoadLaneConnection[] movements = GetConnections();
            if (movements.Length == 0)
                issues.Add($"{name}: no lane movements have been created.");

            for (int i = 0; i < movementConflicts.Count; i++)
            {
                RoadMovementConflict conflict = movementConflicts[i];
                if (conflict == null || conflict.first == null || conflict.second == null || conflict.first == conflict.second)
                {
                    issues.Add($"{name}: conflict pair {i + 1} has missing or identical movement references.");
                    continue;
                }
                if (System.Array.IndexOf(movements, conflict.first) < 0 ||
                    System.Array.IndexOf(movements, conflict.second) < 0)
                    issues.Add($"{name}: conflict pair {i + 1} references a movement outside this junction.");
            }

            for (int i = 0; i < movements.Length; i++)
            {
                RoadLaneConnection movement = movements[i];
                if (movement == null) continue;
                foreach (string movementIssue in movement.ValidateMovement(network))
                    issues.Add($"{movement.name}: {movementIssue}");

                for (int j = i + 1; j < movements.Length; j++)
                {
                    RoadLaneConnection other = movements[j];
                    if (other == null || movement.FromLane != other.FromLane || movement.ToLane != other.ToLane ||
                        movement.FromWaypointIndex != other.FromWaypointIndex ||
                        movement.ToWaypointIndex != other.ToWaypointIndex) continue;
                    issues.Add($"{movement.name} and {other.name}: duplicate lane movement.");
                }
            }

            if (network != null)
                ValidateUnconnectedJunctionEnds(network, movements, issues);
            return issues;
        }

        private void ValidateUnconnectedJunctionEnds(RoadNetwork network, RoadLaneConnection[] movements,
            List<string> issues)
        {
            foreach (RoadLane lane in network.GetLanes())
            {
                if (lane == null || !lane.IsActive || lane.Waypoints.Count < 2) continue;

                int last = lane.Waypoints.Count - 1;
                Vector3 incomingPoint = lane.GetWorldPosition(last);
                Vector3 towardJunction = transform.position - incomingPoint;
                towardJunction.y = 0f;
                Vector3 incomingDirection = lane.GetWorldForward(last);
                incomingDirection.y = 0f;
                if (towardJunction.magnitude <= connectionRadius && towardJunction.sqrMagnitude > 0.0001f &&
                    Vector3.Dot(incomingDirection.normalized, towardJunction.normalized) > 0.25f &&
                    !HasEnabledMovementFrom(movements, lane, last))
                    issues.Add($"{lane.name}: its incoming end is near {name} but has no enabled lane movement.");

                Vector3 outgoingPoint = lane.GetWorldPosition(0);
                Vector3 awayFromJunction = outgoingPoint - transform.position;
                awayFromJunction.y = 0f;
                Vector3 outgoingDirection = lane.GetWorldForward(0);
                outgoingDirection.y = 0f;
                if (awayFromJunction.magnitude <= connectionRadius && awayFromJunction.sqrMagnitude > 0.0001f &&
                    Vector3.Dot(outgoingDirection.normalized, awayFromJunction.normalized) > 0.25f &&
                    !HasEnabledMovementTo(movements, lane, 0))
                    issues.Add($"{lane.name}: its outgoing start is near {name} but has no enabled lane movement.");
            }
        }

        private static bool HasEnabledMovementFrom(RoadLaneConnection[] movements, RoadLane lane, int waypointIndex)
        {
            foreach (RoadLaneConnection movement in movements)
                if (movement != null && movement.IsMovementEnabled && movement.FromLane == lane &&
                    movement.FromWaypointIndex == waypointIndex) return true;
            return false;
        }

        private static bool HasEnabledMovementTo(RoadLaneConnection[] movements, RoadLane lane, int waypointIndex)
        {
            foreach (RoadLaneConnection movement in movements)
                if (movement != null && movement.IsMovementEnabled && movement.ToLane == lane &&
                    movement.ToWaypointIndex == waypointIndex) return true;
            return false;
        }

        public bool TryEnterMovement(RoadLaneConnection movement, RoadGraphVehicle vehicle)
        {
            if (!CanEnterMovement(movement, vehicle)) return false;
            if (activeMovements.TryGetValue(movement, out RoadGraphVehicle owner)) return owner == vehicle;
            activeMovements.Add(movement, vehicle);
            if (controlMode == RoadJunctionControlMode.ZipperMerge) lastZipperLane = movement.FromLane;
            return true;
        }

        public bool CanEnterMovement(RoadLaneConnection movement, RoadGraphVehicle vehicle)
        {
            if (movement == null || vehicle == null || !movement.IsMovementEnabled ||
                movement.GetComponentInParent<RoadJunction>() != this ||
                !movement.HasValidWaypointIndices || movement.FromLane == null || movement.ToLane == null ||
                !movement.FromLane.IsActive || !movement.ToLane.IsActive ||
                vehicle.CurrentLane != movement.FromLane || !movement.AllowsVehicle(vehicle.VehicleClass) ||
                !movement.FromLane.AllowsVehicle(vehicle.VehicleClass) || !movement.ToLane.AllowsVehicle(vehicle.VehicleClass))
                return false;
            if (Network != null && (vehicle.Network != Network ||
                movement.FromLane.GetComponentInParent<RoadNetwork>() != Network ||
                movement.ToLane.GetComponentInParent<RoadNetwork>() != Network)) return false;
            if (activeMovements.TryGetValue(movement, out RoadGraphVehicle currentOwner))
                return currentOwner == vehicle;

            RoadJunctionController controller = GetComponent<RoadJunctionController>();
            if (controlMode == RoadJunctionControlMode.TrafficLights)
            {
                bool green = controller != null && controller.CanProceed(movement);
                bool safeYellowContinuation = controller != null &&
                    controller.GetStateFor(movement) == TrafficSignalState.Yellow &&
                    vehicle.ShouldContinueThroughYellow(movement);
                if (!green && !safeYellowContinuation) return false;
            }
            if (controlMode == RoadJunctionControlMode.TrafficLights &&
                controller.MustYieldToProtectedTraffic(movement, this)) return false;
            if ((controlMode == RoadJunctionControlMode.Stop || controlMode == RoadJunctionControlMode.ZipperMerge) &&
                !vehicle.HasStoppedForJunction) return false;
            if (controlMode != RoadJunctionControlMode.TrafficLights && movement.RequiresStop) return false;
            if ((controlMode == RoadJunctionControlMode.Priority || controlMode == RoadJunctionControlMode.GiveWay ||
                 controlMode == RoadJunctionControlMode.Roundabout) && !movement.HasPriority &&
                HasConflictingPriorityTraffic(movement)) return false;
            if (controlMode == RoadJunctionControlMode.ZipperMerge && movement.FromLane == lastZipperLane &&
                HasWaitingZipperApproach(movement)) return false;
            if (!vehicle.HasClearExitLane(movement)) return false;

            foreach (var active in activeMovements)
                if (active.Value != null && RoadJunctionController.MovementsConflict(movement, active.Key)) return false;
            return true;
        }

        private bool HasWaitingZipperApproach(RoadLaneConnection requestedMovement)
        {
            foreach (RoadLaneConnection otherMovement in GetConnections())
            {
                if (otherMovement == null || otherMovement.FromLane == null ||
                    otherMovement.FromLane.Waypoints.Count == 0 ||
                    otherMovement.FromLane == requestedMovement.FromLane ||
                    !RoadJunctionController.MovementsConflict(requestedMovement, otherMovement)) continue;
                foreach (RoadGraphVehicle vehicle in RoadGraphVehicle.AllActiveVehicles)
                {
                    if (vehicle == null || vehicle.Network != Network || vehicle.CurrentLane != otherMovement.FromLane ||
                        vehicle.CurrentSpeed > 0.5f) continue;
                    Vector3 stopPoint = otherMovement.FromLane.GetWorldPosition(otherMovement.FromWaypointIndex);
                    if (Vector3.Distance(vehicle.transform.position, stopPoint) <= 14f) return true;
                }
            }
            return false;
        }

        private bool HasConflictingPriorityTraffic(RoadLaneConnection movement)
        {
            foreach (RoadLaneConnection priorityMovement in GetConnections())
            {
                if (priorityMovement == null || !priorityMovement.HasPriority || priorityMovement.FromLane == null ||
                    priorityMovement.FromLane.Waypoints.Count == 0 ||
                    !RoadJunctionController.MovementsConflict(movement, priorityMovement)) continue;

                foreach (RoadGraphVehicle vehicle in RoadGraphVehicle.AllActiveVehicles)
                {
                    if (vehicle == null || vehicle.Network != Network || vehicle.CurrentLane != priorityMovement.FromLane)
                        continue;
                    Vector3 stopPoint = priorityMovement.FromLane.GetWorldPosition(priorityMovement.FromWaypointIndex);
                    Vector3 toStop = stopPoint - vehicle.transform.position;
                    toStop.y = 0f;
                    if (toStop.magnitude > 14f) continue;
                    if (vehicle.CurrentSpeed < 0.1f && toStop.magnitude > 3f) continue;
                    if (Vector3.Dot(vehicle.transform.forward, toStop.normalized) > 0.25f) return true;
                }
            }
            return false;
        }

        public void ExitMovement(RoadGraphVehicle vehicle)
        {
            if (vehicle == null) return;
            var toRemove = new List<RoadLaneConnection>();
            foreach (var active in activeMovements)
                if (active.Value == vehicle) toRemove.Add(active.Key);
            foreach (RoadLaneConnection movement in toRemove) activeMovements.Remove(movement);
        }

        private void OnDisable()
        {
            activeMovements.Clear();
            lastZipperLane = null;
        }

        public bool HasLaneConnection(RoadLane fromLane, RoadLane toLane)
        {
            return HasLaneConnection(fromLane, fromLane != null ? fromLane.Waypoints.Count - 1 : 0,
                toLane, 0);
        }

        public bool HasLaneConnection(RoadLane fromLane, int fromIndex, RoadLane toLane, int toIndex)
        {
            foreach (RoadLaneConnection connection in GetConnections())
            {
                if (connection != null && connection.FromLane == fromLane && connection.ToLane == toLane &&
                    connection.FromWaypointIndex == fromIndex && connection.ToWaypointIndex == toIndex)
                    return true;
            }
            return false;
        }

        public void SetNetwork(RoadNetwork network)
        {
            roadNetwork = network;
        }

        public void SetControlMode(RoadJunctionControlMode mode)
        {
            controlMode = mode;
            controlModeConfigured = true;
        }

        public void EnsureControllerModeDefault()
        {
            if (controlModeConfigured) return;
            controlMode = RoadJunctionControlMode.TrafficLights;
            controlModeConfigured = true;
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        public int CreateNearbyLaneConnections()
        {
            return CreateNearbyLaneConnections(transform.position);
        }

        public bool HasLaneEndpointsWithin(Vector3 center)
        {
            RoadNetwork network = Network;
            if (network == null) return false;
            foreach (RoadLane lane in network.GetLanes())
            {
                if (lane == null || !lane.IsActive || lane.Waypoints.Count < 2) continue;
                if (Vector3.Distance(lane.GetWorldPosition(0), center) <= connectionRadius ||
                    Vector3.Distance(lane.GetWorldPosition(lane.Waypoints.Count - 1), center) <= connectionRadius)
                    return true;
            }
            return false;
        }

        public bool HasLaneWaypointsWithin(Vector3 center)
        {
            RoadNetwork network = Network;
            if (network == null) return false;
            float radiusSquared = connectionRadius * connectionRadius;
            foreach (RoadLane lane in network.GetLanes())
            {
                if (lane == null || !lane.IsActive) continue;
                for (int i = 0; i < lane.Waypoints.Count; i++)
                    if ((lane.GetWorldPosition(i) - center).sqrMagnitude <= radiusSquared)
                        return true;
            }
            return false;
        }

        public int CreateNearbyLaneConnections(Vector3 center)
        {
            RoadNetwork network = Network;
            if (network == null) return 0;

            RoadLane[] lanes = network.GetLanes();
            var incoming = new List<(RoadLane lane, int index)>();
            var outgoing = new List<(RoadLane lane, int index)>();
            foreach (RoadLane lane in lanes)
            {
                if (lane == null || !lane.IsActive || lane.Waypoints.Count < 2) continue;
                int nearestIncoming = -1;
                int nearestOutgoing = -1;
                float incomingDistance = connectionRadius;
                float outgoingDistance = connectionRadius;
                for (int i = 0; i < lane.Waypoints.Count; i++)
                {
                    Vector3 point = lane.GetWorldPosition(i);
                    Vector3 toJunction = center - point;
                    toJunction.y = 0f;
                    float distance = Vector3.Distance(point, center);
                    float alignment = Vector3.Dot(lane.GetWorldForward(i), toJunction.normalized);
                    if (alignment > 0.25f && distance < incomingDistance)
                    {
                        incomingDistance = distance;
                        nearestIncoming = i;
                    }
                    else if (alignment < -0.25f && distance < outgoingDistance)
                    {
                        outgoingDistance = distance;
                        nearestOutgoing = i;
                    }
                }
                if (nearestIncoming >= 0) incoming.Add((lane, nearestIncoming));
                if (nearestOutgoing >= 0) outgoing.Add((lane, nearestOutgoing));
            }

            int created = 0;
            foreach (var source in incoming)
            {
                var bestByTurn = new Dictionary<int, (RoadLane lane, int index, float gap)>();
                RoadLane fromLane = source.lane;
                Vector3 start = fromLane.GetWorldPosition(source.index);
                Vector3 incomingDirection = fromLane.GetWorldForward(source.index);

                foreach (var destination in outgoing)
                {
                    RoadLane toLane = destination.lane;
                    if (fromLane == toLane || HasLaneConnection(fromLane, source.index, toLane, destination.index) ||
                        IsUTurn(fromLane, source.index, toLane, destination.index)) continue;
                    Vector3 end = toLane.GetWorldPosition(destination.index);
                    float gap = Vector3.Distance(start, end);
                    if (gap > maximumEndpointGap || IsUTurn(fromLane, toLane)) continue;

                    float angle = Vector3.SignedAngle(incomingDirection,
                        toLane.GetWorldForward(0), Vector3.up);
                    int turnGroup = Mathf.Abs(angle) < 35f ? 0 : angle < 0f ? 1 : 2;
                    if (!bestByTurn.TryGetValue(turnGroup, out var best) || gap < best.gap)
                        bestByTurn[turnGroup] = (toLane, destination.index, gap);
                }

                foreach (var movement in bestByTurn.Values)
                {
                    RoadLaneConnection connection = CreateConnection(fromLane, movement.lane);
                    if (connection == null) continue;
                    connection.SetLanes(fromLane, source.index, movement.lane, movement.index);
                    connection.GenerateConnector();
                    created++;
                }
            }

            return created;
        }

        private bool IsUTurn(RoadLane fromLane, RoadLane toLane)
        {
            Vector3 incomingDirection = fromLane.GetWorldForward(fromLane.Waypoints.Count - 1);
            Vector3 outgoingDirection = toLane.GetWorldForward(0);
            return Vector3.Dot(incomingDirection, outgoingDirection) < -0.65f;
        }

        private bool IsUTurn(RoadLane fromLane, int fromIndex, RoadLane toLane, int toIndex)
        {
            return Vector3.Dot(fromLane.GetWorldForward(fromIndex), toLane.GetWorldForward(toIndex)) < -0.65f;
        }

        private RoadLaneConnection CreateConnection(RoadLane fromLane, RoadLane toLane)
        {
            var connectionObject = new GameObject($"Lane Movement - {fromLane.name} to {toLane.name}");
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEditor.Undo.RegisterCreatedObjectUndo(connectionObject, "Create Lane Connection");
                UnityEditor.Undo.SetTransformParent(connectionObject.transform, transform, "Parent Lane Connection");
            }
            else
#endif
            {
                connectionObject.transform.SetParent(transform, false);
            }

            connectionObject.transform.localPosition = Vector3.zero;
            connectionObject.transform.localRotation = Quaternion.identity;
            connectionObject.transform.localScale = Vector3.one;
#if UNITY_EDITOR
            if (!Application.isPlaying) return UnityEditor.Undo.AddComponent<RoadLaneConnection>(connectionObject);
#endif
            return connectionObject.AddComponent<RoadLaneConnection>();
        }
    }
}
