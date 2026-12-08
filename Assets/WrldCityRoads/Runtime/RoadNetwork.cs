using System.Collections.Generic;
using UnityEngine;

namespace WrldCity.Roads
{
    public enum RoadTrafficSide
    {
        Left,
        Right
    }

    [DisallowMultipleComponent]
    public sealed class RoadNetwork : MonoBehaviour
    {
        [SerializeField] private RoadTrafficSide trafficSide = RoadTrafficSide.Left;
        [SerializeField, Min(0.25f)] private float waypointSpacing = 5f;
        [SerializeField] private LayerMask surfaceLayers = ~0;
        [SerializeField] private List<RoadJunction> additionalJunctions = new List<RoadJunction>();
        [SerializeField, Min(0f)] private float turnPenaltySeconds = 1.25f;
        [SerializeField, Min(0f)] private float secondsPerQueuedVehicle = 1.5f;

        public RoadTrafficSide TrafficSide => trafficSide;
        public float WaypointSpacing => waypointSpacing;
        public LayerMask SurfaceLayers => surfaceLayers;
        public float TurnPenaltySeconds => turnPenaltySeconds;
        public float SecondsPerQueuedVehicle => secondsPerQueuedVehicle;

        public RoadSegment[] GetSegments() => GetComponentsInChildren<RoadSegment>(true);
        public RoadJunction[] GetJunctions()
        {
            var junctions = new List<RoadJunction>(GetComponentsInChildren<RoadJunction>(true));
            foreach (RoadJunction junction in additionalJunctions)
            {
                if (junction != null && !junctions.Contains(junction))
                    junctions.Add(junction);
            }
            return junctions.ToArray();
        }

        public RoadLane[] GetLanes() => GetComponentsInChildren<RoadLane>(true);

        public RoadLaneConnection[] GetConnections()
        {
            var connections = new List<RoadLaneConnection>();
            foreach (RoadJunction junction in GetJunctions())
            {
                if (junction == null) continue;
                foreach (RoadLaneConnection connection in junction.GetConnections())
                {
                    if (connection != null && !connections.Contains(connection))
                        connections.Add(connection);
                }
            }
            return connections.ToArray();
        }

        public void RegisterJunction(RoadJunction junction)
        {
            if (junction != null && !additionalJunctions.Contains(junction))
                additionalJunctions.Add(junction);
        }

        public void RefreshJunctionSafetyCaches()
        {
            foreach (RoadJunction junction in GetJunctions())
            {
                RoadJunctionController controller = junction != null ? junction.GetComponent<RoadJunctionController>() : null;
                if (controller != null) controller.RefreshMovementSafety();
                else if (junction != null) junction.RefreshMovementConflicts();
            }
        }

        public List<RoadLaneConnection> GetOutgoingConnections(RoadLane lane)
        {
            var outgoing = new List<RoadLaneConnection>();
            foreach (RoadLaneConnection connection in GetConnections())
            {
                if (connection != null && connection.IsMovementEnabled && connection.FromLane == lane &&
                    connection.ToLane != null && connection.ToLane.IsActive && connection.HasValidWaypointIndices &&
                    connection.HasGeneratedConnector && connection.HasValidTravelDirection)
                    outgoing.Add(connection);
            }
            return outgoing;
        }

        public List<RoadLaneConnection> FindShortestPath(RoadLane startLane, RoadLane destinationLane)
        {
            return FindShortestPath(startLane, destinationLane, RoadVehicleClass.All);
        }

        public List<RoadLaneConnection> FindShortestPath(RoadLane startLane, RoadLane destinationLane,
            RoadVehicleClass vehicleClass)
        {
            RoadRoutePlan plan = PlanRoute(startLane, destinationLane, vehicleClass);
            return plan.IsReachable ? new List<RoadLaneConnection>(plan.Movements) : new List<RoadLaneConnection>();
        }

        public RoadRoutePlan PlanRoute(RoadLane startLane, RoadLane destinationLane,
            RoadVehicleClass vehicleClass = RoadVehicleClass.All, float vehicleSpeedLimit = float.PositiveInfinity)
        {
            if (startLane == null || destinationLane == null)
                return FailedRoute("Choose both a starting lane and a destination lane.");
            if (!startLane.IsActive || !destinationLane.IsActive || startLane.Waypoints.Count < 2 || destinationLane.Waypoints.Count < 2)
                return FailedRoute("The start or destination lane is inactive or has no usable path.");
            if (!startLane.AllowsVehicle(vehicleClass) || !destinationLane.AllowsVehicle(vehicleClass))
                return FailedRoute($"The selected vehicle class is not allowed on '{startLane.name}' or '{destinationLane.name}'.");
            if (startLane.GetComponentInParent<RoadNetwork>() != this || destinationLane.GetComponentInParent<RoadNetwork>() != this)
                return FailedRoute("The start and destination lanes must belong to this Road Network.");
            if (startLane == destinationLane)
                return new RoadRoutePlan(new List<RoadLane> { startLane }, new List<RoadLaneConnection>(), 0f, null);

            RoadLane[] networkLanes = GetLanes();
            var validLanes = new HashSet<RoadLane>();
            var laneVehicleCounts = new Dictionary<RoadLane, int>();
            foreach (RoadLane lane in networkLanes)
                if (lane != null && lane.IsActive && lane.Waypoints.Count >= 2)
                {
                    validLanes.Add(lane);
                    laneVehicleCounts[lane] = 0;
                }
            if (!validLanes.Contains(startLane) || !validLanes.Contains(destinationLane))
                return FailedRoute("The start or destination lane is not part of the active lane graph.");

            foreach (RoadGraphVehicle vehicle in RoadGraphVehicle.AllActiveVehicles)
                if (vehicle != null && vehicle.Network == this && vehicle.CurrentLane != null &&
                    laneVehicleCounts.ContainsKey(vehicle.CurrentLane))
                    laneVehicleCounts[vehicle.CurrentLane]++;

            var adjacency = new Dictionary<RoadLane, List<RoadLaneConnection>>();
            foreach (RoadLaneConnection movement in GetConnections())
            {
                if (movement == null || !movement.IsMovementEnabled || movement.FromLane == null || movement.ToLane == null ||
                    !validLanes.Contains(movement.FromLane) || !validLanes.Contains(movement.ToLane) ||
                    !movement.HasValidWaypointIndices || !movement.HasGeneratedConnector || !movement.AllowsVehicle(vehicleClass) ||
                    !movement.HasValidTravelDirection || !movement.FromLane.AllowsVehicle(vehicleClass) ||
                    !movement.ToLane.AllowsVehicle(vehicleClass)) continue;
                if (movement.FromLane.GetComponentInParent<RoadNetwork>() != this ||
                    movement.ToLane.GetComponentInParent<RoadNetwork>() != this) continue;
                if (!adjacency.TryGetValue(movement.FromLane, out List<RoadLaneConnection> edges))
                {
                    edges = new List<RoadLaneConnection>();
                    adjacency.Add(movement.FromLane, edges);
                }
                edges.Add(movement);
            }

            var open = new RouteOpenSet();
            var costSoFar = new Dictionary<RoadLane, float> { [startLane] = 0f };
            var previous = new Dictionary<RoadLane, RoadLaneConnection>();
            open.Push(startLane, 0f);
            while (open.Count > 0)
            {
                open.Pop(out RoadLane current, out float priority);
                float currentCost = costSoFar[current];
                if (priority > currentCost + 0.001f) continue;
                if (current == destinationLane) break;
                if (!adjacency.TryGetValue(current, out List<RoadLaneConnection> outgoing)) continue;

                foreach (RoadLaneConnection movement in outgoing)
                {
                    RoadLane next = movement.ToLane;
                    if (next == null || !validLanes.Contains(next)) continue;
                    float nextCost = currentCost + MovementTravelSeconds(movement, vehicleSpeedLimit) +
                                     LaneTravelSeconds(next, vehicleSpeedLimit);
                    if (movement.MovementType != RoadLaneMovementType.Straight)
                        nextCost += turnPenaltySeconds * (movement.MovementType == RoadLaneMovementType.UTurn ? 2f : 1f);
                    if (laneVehicleCounts.TryGetValue(next, out int vehicles))
                        nextCost += vehicles * secondsPerQueuedVehicle;
                    if (costSoFar.TryGetValue(next, out float oldCost) && nextCost >= oldCost) continue;
                    costSoFar[next] = nextCost;
                    previous[next] = movement;
                    open.Push(next, nextCost);
                }
            }

            if (!previous.ContainsKey(destinationLane))
                return FailedRoute($"No legal route exists from '{startLane.name}' to '{destinationLane.name}' for {vehicleClass}.");

            var routeMovements = new List<RoadLaneConnection>();
            var routeLanes = new List<RoadLane> { destinationLane };
            RoadLane cursor = destinationLane;
            while (cursor != startLane)
            {
                if (!previous.TryGetValue(cursor, out RoadLaneConnection movement))
                    return FailedRoute("The route search found a lane chain that could not be reconstructed.");
                routeMovements.Add(movement);
                cursor = movement.FromLane;
                if (cursor == null) return FailedRoute("A lane movement is missing its incoming lane.");
                routeLanes.Add(cursor);
            }
            routeMovements.Reverse();
            routeLanes.Reverse();
            return new RoadRoutePlan(routeLanes, routeMovements, costSoFar[destinationLane], null);
        }

        private RoadRoutePlan FailedRoute(string reason) =>
            new RoadRoutePlan(new List<RoadLane>(), new List<RoadLaneConnection>(), float.PositiveInfinity, reason);

        private static float LaneTravelSeconds(RoadLane lane, float vehicleSpeedLimit)
        {
            float length = lane != null ? lane.ApproximateLength : 0f;
            float speedTotal = 0f;
            for (int i = 0; lane != null && i < lane.Waypoints.Count; i++)
                speedTotal += Mathf.Max(0.1f, Mathf.Min(lane.GetSpeedLimit(i), vehicleSpeedLimit));
            float averageSpeed = lane == null || lane.Waypoints.Count == 0 ? 1f : speedTotal / lane.Waypoints.Count;
            return length / Mathf.Max(0.1f, averageSpeed);
        }

        private static float MovementTravelSeconds(RoadLaneConnection movement, float vehicleSpeedLimit)
        {
            float speed = Mathf.Min(movement.FromLane.GetSpeedLimit(movement.FromWaypointIndex),
                movement.ToLane.GetSpeedLimit(movement.ToWaypointIndex));
            speed = Mathf.Min(speed, vehicleSpeedLimit);
            return movement.ApproximateLength / Mathf.Max(0.1f, speed);
        }

        private sealed class RouteOpenSet
        {
            private readonly List<(RoadLane lane, float priority)> heap = new List<(RoadLane, float)>();
            public int Count => heap.Count;

            public void Push(RoadLane lane, float priority)
            {
                heap.Add((lane, priority));
                int index = heap.Count - 1;
                while (index > 0)
                {
                    int parent = (index - 1) / 2;
                    if (heap[parent].priority <= heap[index].priority) break;
                    (heap[parent], heap[index]) = (heap[index], heap[parent]);
                    index = parent;
                }
            }

            public void Pop(out RoadLane lane, out float priority)
            {
                (lane, priority) = heap[0];
                int last = heap.Count - 1;
                heap[0] = heap[last];
                heap.RemoveAt(last);
                int index = 0;
                while (true)
                {
                    int left = index * 2 + 1;
                    if (left >= heap.Count) break;
                    int right = left + 1;
                    int smallest = right < heap.Count && heap[right].priority < heap[left].priority ? right : left;
                    if (heap[index].priority <= heap[smallest].priority) break;
                    (heap[index], heap[smallest]) = (heap[smallest], heap[index]);
                    index = smallest;
                }
            }
        }

        public List<string> ValidateNetwork()
        {
            var issues = new List<string>();
            RoadSegment[] segments = GetSegments();
            if (segments.Length == 0) issues.Add("This network has no road segments.");

            foreach (RoadSegment segment in segments)
            {
                if (segment == null) continue;
                if (segment.CenterlineKnots.Count < 2)
                    issues.Add($"{segment.name}: add at least two centerline points.");
                else if (segment.LaneDataIsStale)
                    issues.Add($"{segment.name}: lane settings changed; regenerate its lanes.");

                if (segment.SurfaceIsStale)
                    issues.Add($"{segment.name}: road surface is out of date; regenerate its mesh.");

                foreach (RoadLane lane in segment.GetLanes())
                {
                    if (lane == null || !lane.IsActive) continue;
                    if (lane.Waypoints.Count < 2)
                        issues.Add($"{lane.name}: regenerate this lane; it has fewer than two points.");
                    if (lane.Segment != segment)
                        issues.Add($"{lane.name}: lane owner does not match its parent road segment.");
                }
            }

            foreach (RoadJunction junction in GetJunctions())
            {
                if (junction == null) continue;
                issues.AddRange(junction.ValidateJunction());
                RoadJunctionController controller = junction.GetComponent<RoadJunctionController>();
                if (junction.ControlMode == RoadJunctionControlMode.TrafficLights && controller == null)
                    issues.Add($"{junction.name}: traffic-light mode requires a RoadJunctionController.");
                if (controller != null && junction.ControlMode == RoadJunctionControlMode.TrafficLights)
                    issues.AddRange(controller.ValidateConfiguration(junction));
                if (controller != null && junction.ControlMode != RoadJunctionControlMode.TrafficLights)
                    issues.Add($"{junction.name}: a RoadJunctionController is attached but its phases are disabled by the current control mode.");

                foreach (RoadJunctionSignalHead head in junction.GetComponentsInChildren<RoadJunctionSignalHead>(true))
                {
                    if (head == null) continue;
                    if (head.Controller == null)
                        issues.Add($"{head.name}: signal head has no junction controller.");
                    if (head.ControlledMovements.Count == 0)
                        issues.Add($"{head.name}: signal head controls no lane movements.");
                    if (!head.HasAllVisualStates)
                        issues.Add($"{head.name}: assign red, yellow, and green visual objects.");
                    if (!head.HasConsistentPhaseProgram())
                        issues.Add($"{head.name}: its movements need to be assigned to the same signal phase plan.");
                    foreach (RoadLaneConnection movement in head.ControlledMovements)
                        if (movement != null && System.Array.IndexOf(junction.GetConnections(), movement) < 0)
                            issues.Add($"{head.name}: '{movement.name}' is not part of '{junction.name}'.");
                }
            }

            if (GetComponent<RoadSignalCoordinator>() != null)
            {
                RoadJunctionController referencePlan = null;
                foreach (RoadJunction junction in GetJunctions())
                {
                    RoadJunctionController controller = junction != null ? junction.GetComponent<RoadJunctionController>() : null;
                    if (controller == null) continue;
                    if (referencePlan == null) referencePlan = controller;
                    else if (!referencePlan.HasSameTimingPlan(controller))
                    {
                        issues.Add($"{name}: coordinated junction signals need matching phase counts and timings. Adjust '{junction.name}' or remove its offset coordination.");
                        break;
                    }
                }
            }

            return issues;
        }
    }
}
