using System.Collections.Generic;
using UnityEngine;
using WrldCity.Traffic;

namespace WrldCity.Roads
{
    [RequireComponent(typeof(Rigidbody))]
    [DisallowMultipleComponent]
    public sealed class RoadGraphVehicle : MonoBehaviour
    {
        private static readonly HashSet<RoadGraphVehicle> ActiveVehicles = new HashSet<RoadGraphVehicle>();
        private static readonly Dictionary<RoadLane, List<RoadGraphVehicle>> VehiclesByLane =
            new Dictionary<RoadLane, List<RoadGraphVehicle>>();
        private static float laneIndexFixedTime = float.NegativeInfinity;
        [SerializeField] private RoadNetwork network;
        [SerializeField] private RoadLane startingLane;
        [SerializeField] private RoadLane destinationLane;
        [SerializeField, Tooltip("When assigned, this profile supplies the vehicle class, speed, acceleration, braking, turning, size, following, and lane-change settings. The fields below are used when no profile is assigned.")]
        private RoadVehicleProfile profile;
        [SerializeField] private RoadVehicleClass vehicleClass = RoadVehicleClass.Passenger;
        [SerializeField, Min(0.1f)] private float acceleration = 6f;
        [SerializeField, Min(0.1f)] private float braking = 12f;
        [SerializeField, Min(0.5f)] private float comfortableDeceleration = 7f;
        [SerializeField, Min(0.1f)] private float maximumSpeed = 20f;
        [SerializeField, Min(0.1f)] private float turnSpeed = 4f;
        [SerializeField, Min(0.1f)] private float waypointReachDistance = 1.5f;
        [SerializeField, Min(0f)] private float stopBuffer = 1.5f;
        [SerializeField, Min(0.5f)] private float sensorRange = 10f;
        [SerializeField, Min(0.5f)] private float followDistance = 5f;
        [SerializeField, Min(0.1f)] private float followingHeadwaySeconds = 1.3f;
        [SerializeField, Min(0.1f)] private float lateralAccelerationLimit = 3f;
        [SerializeField, Min(0.5f)] private float vehicleLength = 4.5f;
        [SerializeField, Min(0.5f)] private float vehicleWidth = 1.8f;
        [SerializeField] private bool allowOvertaking = true;
        [SerializeField, Min(8f)] private float laneChangeDistance = 18f;
        [SerializeField] private LayerMask obstacleLayers = ~0;
        [SerializeField, Min(0.1f)] private float obstacleProbeRadius = 0.5f;

        private Rigidbody body;
        private RoadLane currentLane;
        private RoadLaneConnection activeConnection;
        private RoadLaneConnection nextMovement;
        private List<RoadLaneConnection> plannedMovements = new List<RoadLaneConnection>();
        private readonly List<Vector3> laneChangePath = new List<Vector3>();
        private RoadLane laneChangeDestination;
        private RoadLane overtakeReturnLane;
        private RoadGraphVehicle overtakeTarget;
        private TrafficVehiclePool vehiclePool;
        private int laneChangeTargetIndex;
        private int laneChangePointIndex;
        private int plannedMovementIndex;
        private int waypointIndex;
        private float currentSpeed;
        private float stoppedAtJunctionTime;
        private string lastRouteFailure;

        public RoadLane CurrentLane => currentLane;
        public RoadLane DestinationLane => destinationLane;
        public RoadVehicleClass VehicleClass => profile != null ? profile.VehicleClass : vehicleClass;
        public RoadNetwork Network => network;
        public float CurrentSpeed => currentSpeed;
        public float VehicleLength => profile != null ? profile.VehicleLength : vehicleLength;
        public float VehicleWidth => profile != null ? profile.VehicleWidth : vehicleWidth;
        public IReadOnlyList<RoadLaneConnection> PlannedMovements => plannedMovements;
        public string LastRouteFailure => lastRouteFailure;
        public bool HasStoppedForJunction => stoppedAtJunctionTime >= 0.5f;
        public static IEnumerable<RoadGraphVehicle> AllActiveVehicles => ActiveVehicles;
        public static int ActiveCount => ActiveVehicles.Count;

        public static int CountActiveOnNetwork(RoadNetwork owner)
        {
            int count = 0;
            foreach (RoadGraphVehicle vehicle in ActiveVehicles)
                if (vehicle != null && vehicle.network == owner) count++;
            return count;
        }

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            body.constraints |= RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            body.useGravity = false;
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
        }

        private void OnEnable() => ActiveVehicles.Add(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetVehicleRegistry()
        {
            ActiveVehicles.Clear();
            VehiclesByLane.Clear();
            laneIndexFixedTime = float.NegativeInfinity;
        }

        private void Start()
        {
            if (network == null && startingLane != null)
                network = startingLane.GetComponentInParent<RoadNetwork>();
            if (currentLane == null && startingLane == null && network != null)
            {
                RoadLane[] lanes = network.GetLanes();
                var available = System.Array.FindAll(lanes, lane => lane != null && lane.IsActive &&
                    lane.Waypoints.Count > 1 && lane.AllowsVehicle(VehicleClass));
                if (available.Length > 0)
                    startingLane = available[Random.Range(0, available.Length)];
            }
            if (currentLane == null)
                SetLane(startingLane, 0, true);
        }

        public void SetLane(RoadLane lane, int startWaypoint = 0, bool placeAtLane = false)
        {
            if (activeConnection != null)
            {
                RoadJunction previousJunction = activeConnection.GetComponentInParent<RoadJunction>();
                if (previousJunction != null) previousJunction.ExitMovement(this);
            }

            currentLane = lane;
            startingLane = lane;
            if (lane != null)
                network = lane.GetComponentInParent<RoadNetwork>();
            if (lane != null && !lane.AllowsVehicle(VehicleClass))
            {
                currentLane = null;
                return;
            }
            activeConnection = null;
            nextMovement = null;
            laneChangePath.Clear();
            laneChangeDestination = null;
            overtakeReturnLane = null;
            overtakeTarget = null;
            stoppedAtJunctionTime = 0f;
            plannedMovements.Clear();
            plannedMovementIndex = 0;
            waypointIndex = lane == null || lane.Waypoints.Count == 0
                ? 0
                : Mathf.Clamp(startWaypoint, 0, lane.Waypoints.Count - 1);

            if (placeAtLane && lane != null && lane.Waypoints.Count > 0)
            {
                body.position = lane.GetWorldPosition(waypointIndex);
                body.rotation = Quaternion.LookRotation(GetPlanarForward(lane, waypointIndex), Vector3.up);
            }

            if (destinationLane != null && destinationLane != lane && network != null)
            {
                RoadRoutePlan route = network.PlanRoute(lane, destinationLane, VehicleClass, MaximumSpeed);
                plannedMovements = route.IsReachable ? new List<RoadLaneConnection>(route.Movements) : new List<RoadLaneConnection>();
                lastRouteFailure = route.FailureReason;
                if (!route.IsReachable) destinationLane = null;
            }
        }

        public bool SetDestination(RoadLane lane)
        {
            if (lane == null || currentLane == null) return false;
            if (network == null) network = currentLane.GetComponentInParent<RoadNetwork>();
            if (network == null) return false;
            RoadRoutePlan route = network.PlanRoute(currentLane, lane, VehicleClass, MaximumSpeed);
            if (!route.IsReachable)
            {
                lastRouteFailure = route.FailureReason;
                return false;
            }
            destinationLane = lane;
            plannedMovements = new List<RoadLaneConnection>(route.Movements);
            lastRouteFailure = null;
            plannedMovementIndex = 0;
            nextMovement = null;
            return true;
        }

        private void FixedUpdate()
        {
            if (currentLane == null || !currentLane.IsActive || currentLane.Waypoints.Count == 0) return;
            RoadGraphVehicle vehicleAhead = laneChangePath.Count == 0 ? FindVehicleAhead() : null;
            if (laneChangePath.Count == 0) UpdateOvertake(vehicleAhead);

            Vector3 target = GetTargetPosition();
            float distance = Vector3.Distance(body.position, target);
            if (destinationLane != null && currentLane == destinationLane &&
                waypointIndex == currentLane.Waypoints.Count - 1 && distance <= waypointReachDistance)
            {
                Despawn();
                return;
            }

            if (distance <= waypointReachDistance)
            {
                if (AdvancePath())
                {
                    target = GetTargetPosition();
                    distance = Vector3.Distance(body.position, target);
                }
            }

            float desiredSpeed = GetTargetSpeed();
            if (destinationLane != null && currentLane == destinationLane &&
                waypointIndex == currentLane.Waypoints.Count - 1)
                desiredSpeed = 0f;
            if (activeConnection == null &&
                waypointIndex == currentLane.Waypoints.Count - 1 &&
                !HasConnectionAtCurrentWaypoint())
                desiredSpeed = 0f;
            RoadLaneConnection approachingMovement = activeConnection == null ? GetUpcomingMovement() : null;
            bool waitingForJunction = approachingMovement != null && !CanEnterMovement(approachingMovement);
            if (waitingForJunction)
            {
                float distanceToStop = GetDistanceToMovement(approachingMovement);
                float brakingLimit = Mathf.Sqrt(2f * BrakingRate * Mathf.Max(0f, distanceToStop - stopBuffer));
                desiredSpeed = Mathf.Min(desiredSpeed, brakingLimit);
            }
            vehicleAhead = laneChangePath.Count == 0
                ? vehicleAhead : FindVehicleAheadOnLane(laneChangeDestination);
            if (vehicleAhead != null)
            {
                float gap = Vector3.Distance(body.position, vehicleAhead.body.position);
                desiredSpeed = Mathf.Min(desiredSpeed, GetFollowingSpeed(vehicleAhead, gap, desiredSpeed));
            }
            desiredSpeed = Mathf.Min(desiredSpeed, GetObstacleSpeedLimit());
            currentSpeed = Mathf.MoveTowards(currentSpeed, desiredSpeed,
                (desiredSpeed < currentSpeed ? BrakingRate : AccelerationRate) * Time.fixedDeltaTime);

            Vector3 direction = target - body.position;
            direction.y = 0f;
            if (direction.sqrMagnitude > 0.01f)
            {
                Quaternion desiredRotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
                body.MoveRotation(Quaternion.Slerp(body.rotation, desiredRotation, TurnRate * Time.fixedDeltaTime));
            }

            body.MovePosition(body.position + transform.forward * currentSpeed * Time.fixedDeltaTime);

            if (IsAtJunctionStopPoint() && currentSpeed <= 0.15f)
                stoppedAtJunctionTime += Time.fixedDeltaTime;
            else if (currentSpeed > 0.15f)
                stoppedAtJunctionTime = 0f;
        }

        private Vector3 GetTargetPosition()
        {
            if (laneChangePath.Count > 0)
                return laneChangePath[Mathf.Clamp(laneChangePointIndex, 0, laneChangePath.Count - 1)];
            return activeConnection == null
                ? currentLane.GetWorldPosition(waypointIndex)
                : activeConnection.GetWorldPosition(waypointIndex);
        }

        private float GetTargetSpeed()
        {
            if (laneChangePath.Count > 0)
            {
                float sourceSpeed = currentLane.GetSpeedLimit(Mathf.Clamp(waypointIndex, 0, currentLane.Waypoints.Count - 1));
                float targetSpeed = laneChangeDestination != null
                    ? laneChangeDestination.GetSpeedLimit(laneChangeTargetIndex) : sourceSpeed;
                return Mathf.Min(MaximumSpeed, sourceSpeed, targetSpeed);
            }
            if (activeConnection == null)
                return Mathf.Min(MaximumSpeed, currentLane.GetSpeedLimit(waypointIndex),
                    GetCurveSpeedLimit(currentLane, waypointIndex));
            RoadLane fromLane = activeConnection.FromLane;
            RoadLane toLane = activeConnection.ToLane;
            if (fromLane == null || toLane == null) return 0f;
            float speedLimit = Mathf.Min(MaximumSpeed,
                fromLane.GetSpeedLimit(activeConnection.FromWaypointIndex),
                toLane.GetSpeedLimit(activeConnection.ToWaypointIndex));
            return Mathf.Min(speedLimit, GetCurveSpeedLimit(activeConnection, waypointIndex));
        }

        private float GetCurveSpeedLimit(RoadLane lane, int index)
        {
            if (lane == null || lane.Waypoints.Count < 3) return MaximumSpeed;
            int middle = Mathf.Clamp(index, 1, lane.Waypoints.Count - 2);
            return CurveSpeedLimit(lane.GetWorldPosition(middle - 1), lane.GetWorldPosition(middle),
                lane.GetWorldPosition(middle + 1));
        }

        private float GetCurveSpeedLimit(RoadLaneConnection movement, int index)
        {
            if (movement == null || movement.Waypoints.Count < 3) return MaximumSpeed;
            int middle = Mathf.Clamp(index, 1, movement.Waypoints.Count - 2);
            return CurveSpeedLimit(movement.GetWorldPosition(middle - 1), movement.GetWorldPosition(middle),
                movement.GetWorldPosition(middle + 1));
        }

        private float CurveSpeedLimit(Vector3 previous, Vector3 current, Vector3 next)
        {
            Vector3 first = current - previous;
            Vector3 second = next - current;
            float cross = Vector3.Cross(first, second).magnitude;
            if (cross < 0.0001f) return MaximumSpeed;
            float radius = first.magnitude * second.magnitude * Vector3.Distance(previous, next) / (2f * cross);
            float lateralLimit = profile != null ? profile.LateralAccelerationLimit : lateralAccelerationLimit;
            return Mathf.Sqrt(Mathf.Max(0.1f, lateralLimit * radius));
        }

        private float GetFollowingSpeed(RoadGraphVehicle ahead, float gap, float desiredSpeed)
        {
            float vehicleGap = (VehicleLength + ahead.VehicleLength) * 0.5f + 0.75f;
            float safeGap = Mathf.Max(vehicleGap, profile != null ? profile.MinimumFollowingGap : followDistance);
            float headway = profile != null ? profile.FollowingHeadwaySeconds : followingHeadwaySeconds;
            float deceleration = profile != null ? profile.ComfortableDeceleration : comfortableDeceleration;
            float closingSpeed = currentSpeed - ahead.currentSpeed;
            float dynamicGap = safeGap + currentSpeed * headway +
                               currentSpeed * closingSpeed / (2f * Mathf.Sqrt(AccelerationRate * deceleration));
            dynamicGap = Mathf.Max(safeGap, dynamicGap);
            float gapRatio = dynamicGap / Mathf.Max(0.1f, gap);
            float speedRatio = currentSpeed / Mathf.Max(0.1f, desiredSpeed);
            float desiredAcceleration = AccelerationRate * (1f - Mathf.Pow(speedRatio, 4f) - gapRatio * gapRatio);
            return Mathf.Max(0f, currentSpeed + desiredAcceleration * Time.fixedDeltaTime);
        }

        private float GetObstacleSpeedLimit()
        {
            Vector3 origin = body.position + Vector3.up * 0.65f;
            if (!Physics.SphereCast(origin, obstacleProbeRadius, transform.forward, out RaycastHit hit,
                    sensorRange, obstacleLayers, QueryTriggerInteraction.Ignore)) return MaximumSpeed;
            if (hit.collider != null && hit.collider.GetComponentInParent<RoadGraphVehicle>() == this)
                return MaximumSpeed;
            float clearDistance = Mathf.Max(0f, hit.distance - stopBuffer);
            return Mathf.Sqrt(2f * BrakingRate * clearDistance);
        }

        private float AccelerationRate => profile != null ? profile.Acceleration : acceleration;
        private float BrakingRate => profile != null ? profile.Braking : braking;
        private float TurnRate => profile != null ? profile.TurnSpeed : turnSpeed;
        private float MaximumSpeed => profile != null ? profile.MaximumSpeed : maximumSpeed;

        private RoadLaneConnection GetUpcomingMovement()
        {
            if (network == null || currentLane == null || currentLane.Waypoints.Count == 0) return null;
            var movements = network.GetOutgoingConnections(currentLane);
            int endpoint = currentLane.Waypoints.Count - 1;
            movements.RemoveAll(movement => movement == null || movement.FromWaypointIndex != endpoint);
            if (destinationLane != null && currentLane != destinationLane &&
                (plannedMovementIndex >= plannedMovements.Count || plannedMovements[plannedMovementIndex] == null ||
                 !plannedMovements[plannedMovementIndex].IsMovementEnabled ||
                 !movements.Contains(plannedMovements[plannedMovementIndex])))
            {
                RoadLane requestedDestination = destinationLane;
                if (!SetDestination(requestedDestination))
                {
                    destinationLane = null;
                    plannedMovements.Clear();
                }
                else
                {
                    movements = network.GetOutgoingConnections(currentLane);
                    movements.RemoveAll(movement => movement == null || movement.FromWaypointIndex != endpoint);
                }
            }
            return movements.Count > 0 ? SelectNextMovement(movements) : null;
        }

        private float GetDistanceToMovement(RoadLaneConnection movement)
        {
            if (movement == null || movement.FromLane != currentLane || currentLane.Waypoints.Count == 0)
                return 0f;
            int endIndex = Mathf.Clamp(movement.FromWaypointIndex, 0, currentLane.Waypoints.Count - 1);
            int firstIndex = Mathf.Clamp(waypointIndex, 0, endIndex);
            float distance = Vector3.Distance(body.position, currentLane.GetWorldPosition(firstIndex));
            for (int i = firstIndex + 1; i <= endIndex; i++)
                distance += Vector3.Distance(currentLane.GetWorldPosition(i - 1), currentLane.GetWorldPosition(i));
            return distance;
        }

        private bool CanEnterMovement(RoadLaneConnection movement)
        {
            RoadJunction junction = movement != null ? movement.GetComponentInParent<RoadJunction>() : null;
            return junction != null ? junction.CanEnterMovement(movement, this) : movement != null && !movement.RequiresStop;
        }

        internal bool ShouldContinueThroughYellow(RoadLaneConnection movement)
        {
            if (movement == null || movement.FromLane != currentLane || activeConnection != null) return false;
            float distance = GetDistanceToMovement(movement);
            float stoppingDistance = currentSpeed * currentSpeed / (2f * BrakingRate) + stopBuffer;
            return distance <= stoppingDistance;
        }

        private bool AdvancePath()
        {
            if (laneChangePath.Count > 0)
            {
                laneChangePointIndex++;
                if (laneChangePointIndex < laneChangePath.Count) return true;
                RoadLane changedFrom = currentLane;
                currentLane = laneChangeDestination;
                waypointIndex = laneChangeTargetIndex;
                laneChangePath.Clear();
                laneChangeDestination = null;
                laneChangePointIndex = 0;
                if (currentLane == overtakeReturnLane)
                {
                    overtakeReturnLane = null;
                    overtakeTarget = null;
                }
                if (destinationLane != null && destinationLane != currentLane && !SetDestination(destinationLane))
                    destinationLane = null;
                if (changedFrom != null && currentLane != null)
                    stoppedAtJunctionTime = 0f;
                return true;
            }

            if (activeConnection != null)
            {
                if (waypointIndex + 1 < activeConnection.Waypoints.Count)
                {
                    waypointIndex++;
                    return true;
                }

                RoadLane nextLane = activeConnection.ToLane;
                int nextIndex = activeConnection.ToWaypointIndex + 1;
                RoadJunction junction = activeConnection.GetComponentInParent<RoadJunction>();
                if (junction != null) junction.ExitMovement(this);
                activeConnection = null;
                currentLane = nextLane;
                if (destinationLane != null && plannedMovementIndex < plannedMovements.Count &&
                    plannedMovements[plannedMovementIndex] != null && plannedMovements[plannedMovementIndex].ToLane == nextLane)
                    plannedMovementIndex++;
                waypointIndex = nextLane != null
                    ? Mathf.Clamp(nextIndex, 0, nextLane.Waypoints.Count - 1)
                    : 0;
                return nextLane != null;
            }

            if (network != null)
            {
                var outgoing = network.GetOutgoingConnections(currentLane);
                outgoing.RemoveAll(connection => connection.FromWaypointIndex != waypointIndex);
                if (outgoing.Count > 0)
                {
                    RoadLaneConnection selected = SelectNextMovement(outgoing);
                    if (selected == null) return false;
                    RoadJunction junction = selected.GetComponentInParent<RoadJunction>();
                    bool mayEnter = junction != null
                        ? junction.TryEnterMovement(selected, this)
                        : !selected.RequiresStop;
                    if (!mayEnter) return false;
                    activeConnection = selected;
                    nextMovement = null;
                    stoppedAtJunctionTime = 0f;
                    waypointIndex = 0;
                    return true;
                }
            }

            if (waypointIndex + 1 < currentLane.Waypoints.Count)
            {
                waypointIndex++;
                return true;
            }

            return false;
        }

        private RoadLaneConnection SelectNextMovement(List<RoadLaneConnection> outgoing)
        {
            if (destinationLane != null)
            {
                if (currentLane == destinationLane) return null;
                if (plannedMovementIndex >= plannedMovements.Count || plannedMovements[plannedMovementIndex] == null ||
                    plannedMovements[plannedMovementIndex].FromLane != currentLane)
                {
                    if (!SetDestination(destinationLane)) return null;
                }
                RoadLaneConnection planned = plannedMovementIndex < plannedMovements.Count
                    ? plannedMovements[plannedMovementIndex] : null;
                if (planned != null && (!planned.AllowsVehicle(VehicleClass) || planned.ToLane == null ||
                                        !planned.ToLane.AllowsVehicle(VehicleClass)))
                {
                    if (!SetDestination(destinationLane)) return null;
                    planned = plannedMovementIndex < plannedMovements.Count ? plannedMovements[plannedMovementIndex] : null;
                }
                return outgoing.Contains(planned) ? planned : null;
            }

            if (nextMovement != null && !outgoing.Contains(nextMovement)) nextMovement = null;
            if (nextMovement == null)
            {
                outgoing.RemoveAll(connection => connection == null || !connection.isActiveAndEnabled ||
                    !connection.AllowsVehicle(VehicleClass) || connection.ToLane == null ||
                    !connection.ToLane.IsActive || !connection.ToLane.AllowsVehicle(VehicleClass));
                if (outgoing.Count > 0) nextMovement = outgoing[Random.Range(0, outgoing.Count)];
            }
            return nextMovement;
        }

        private RoadGraphVehicle FindVehicleAhead()
        {
            return FindVehicleAheadOnLane(currentLane);
        }

        private RoadGraphVehicle FindVehicleAheadOnLane(RoadLane lane)
        {
            if (lane == null) return null;
            List<RoadGraphVehicle> laneVehicles = GetVehiclesOnLane(lane);
            if (laneVehicles == null) return null;
            RoadGraphVehicle nearest = null;
            float nearestDistance = sensorRange;
            foreach (RoadGraphVehicle vehicle in laneVehicles)
            {
                if (vehicle == null || !vehicle.isActiveAndEnabled || vehicle == this || vehicle.network != network) continue;

                Vector3 relative = vehicle.body.position - body.position;
                float aheadDistance = Vector3.Dot(relative, transform.forward);
                if (aheadDistance <= 0f || aheadDistance >= nearestDistance) continue;
                Vector3 lateral = relative - transform.forward * aheadDistance;
                if (lateral.magnitude > (VehicleWidth + vehicle.VehicleWidth) * 0.5f + 0.5f) continue;
                nearestDistance = aheadDistance;
                nearest = vehicle;
            }
            return nearest;
        }

        private void UpdateOvertake(RoadGraphVehicle ahead)
        {
            if (overtakeReturnLane != null && currentLane != overtakeReturnLane)
            {
                bool passedTarget = overtakeTarget == null ||
                    Vector3.Dot(body.position - overtakeTarget.body.position, transform.forward) > 6f;
                if (passedTarget && TryBeginLaneChange(overtakeReturnLane)) return;
                return;
            }

            if (!allowOvertaking || (profile != null && !profile.AllowLaneChanges) ||
                !currentLane.AllowLaneChanges || activeConnection != null || currentLane.Segment == null ||
                IsTooCloseToJunction(laneChangeDistance + 5f)) return;
            if (ahead == null || currentSpeed <= ahead.currentSpeed + 0.5f) return;
            float gap = Vector3.Distance(body.position, ahead.body.position);
            if (gap > followDistance + 3f || gap < 2f) return;

            foreach (RoadLane adjacentLane in currentLane.Segment.GetAdjacentLanes(currentLane))
            {
                if (!IsLaneChangeSpaceClear(adjacentLane)) continue;
                RoadLane sourceLane = currentLane;
                if (!TryBeginLaneChange(adjacentLane)) continue;
                overtakeReturnLane = sourceLane;
                overtakeTarget = ahead;
                return;
            }
        }

        private bool TryBeginLaneChange(RoadLane targetLane)
        {
            if (targetLane == null || currentLane == null || activeConnection != null ||
                targetLane.Segment != currentLane.Segment || targetLane.Direction != currentLane.Direction ||
                !targetLane.IsActive || !targetLane.AllowLaneChanges || !targetLane.AllowsVehicle(VehicleClass) ||
                !IsLaneChangeSpaceClear(targetLane) || IsTooCloseToJunction(laneChangeDistance + 5f))
                return false;
            if (destinationLane != null && targetLane != destinationLane &&
                !network.PlanRoute(targetLane, destinationLane, VehicleClass, MaximumSpeed).IsReachable) return false;

            Vector3 expected = body.position + transform.forward * laneChangeDistance;
            float bestDistance = float.PositiveInfinity;
            int targetIndex = -1;
            for (int i = 1; i < targetLane.Waypoints.Count; i++)
            {
                Vector3 point = targetLane.GetWorldPosition(i);
                float distance = (point - expected).sqrMagnitude;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                targetIndex = i;
            }
            if (targetIndex < 0 || Vector3.Dot(targetLane.GetWorldForward(targetIndex), transform.forward) < 0.8f)
                return false;

            Vector3 start = body.position;
            Vector3 end = targetLane.GetWorldPosition(targetIndex);
            float forwardDistance = Vector3.Dot(end - start, transform.forward);
            if (forwardDistance < 3f || forwardDistance > laneChangeDistance + 10f) return false;
            float handle = Mathf.Min(Vector3.Distance(start, end) * 0.45f, laneChangeDistance * 0.5f);
            Vector3 control1 = start + transform.forward * handle;
            Vector3 control2 = end - targetLane.GetWorldForward(targetIndex) * handle;
            laneChangePath.Clear();
            const int samples = 10;
            for (int i = 1; i <= samples; i++)
                laneChangePath.Add(EvaluateBezier(start, control1, control2, end, i / (float)samples));
            laneChangeDestination = targetLane;
            laneChangeTargetIndex = targetIndex;
            laneChangePointIndex = 0;
            return true;
        }

        private bool IsLaneChangeSpaceClear(RoadLane lane)
        {
            List<RoadGraphVehicle> laneVehicles = GetVehiclesOnLane(lane);
            if (laneVehicles == null) return true;
            foreach (RoadGraphVehicle other in laneVehicles)
            {
                if (other == null || !other.isActiveAndEnabled || other == this || other.network != network) continue;
                Vector3 relative = other.body.position - body.position;
                float along = Vector3.Dot(relative, transform.forward);
                Vector3 lateral = relative - transform.forward * along;
                float longitudinalClearance = (VehicleLength + other.VehicleLength) * 0.5f + 3f;
                float lateralClearance = (VehicleWidth + other.VehicleWidth) * 0.5f + 1f;
                if (along > -longitudinalClearance && along < laneChangeDistance + longitudinalClearance &&
                    lateral.magnitude < lateralClearance) return false;
            }
            return true;
        }

        private bool IsTooCloseToJunction(float distanceLimit)
        {
            if (currentLane == null || currentLane.Waypoints.Count == 0 || network == null) return true;
            foreach (RoadLaneConnection movement in network.GetOutgoingConnections(currentLane))
            {
                Vector3 endpoint = currentLane.GetWorldPosition(movement.FromWaypointIndex);
                if (Vector3.Distance(body.position, endpoint) <= distanceLimit) return true;
            }
            return false;
        }

        private static Vector3 EvaluateBezier(Vector3 start, Vector3 control1, Vector3 control2, Vector3 end, float t)
        {
            float inverse = 1f - t;
            return inverse * inverse * inverse * start + 3f * inverse * inverse * t * control1 +
                   3f * inverse * t * t * control2 + t * t * t * end;
        }

        internal bool HasClearExitLane(RoadLaneConnection movement)
        {
            if (movement == null || movement.ToLane == null || movement.ToLane.Waypoints.Count == 0) return false;
            RoadLane exitLane = movement.ToLane;
            int exitIndex = Mathf.Min(movement.ToWaypointIndex + 1, exitLane.Waypoints.Count - 1);
            Vector3 exitPoint = exitLane.GetWorldPosition(exitIndex);
            List<RoadGraphVehicle> laneVehicles = GetVehiclesOnLane(exitLane);
            if (laneVehicles == null) return true;
            foreach (RoadGraphVehicle other in laneVehicles)
            {
                if (other == null || !other.isActiveAndEnabled || other == this || other.network != network) continue;
                float clearanceRadius = (VehicleLength + other.VehicleLength) * 0.5f + 1.25f;
                if ((other.body.position - exitPoint).sqrMagnitude < clearanceRadius * clearanceRadius) return false;
            }
            return true;
        }

        public static bool IsSpawnPositionClear(Vector3 position, RoadNetwork owner, float minimumGap)
        {
            float gapSquared = minimumGap * minimumGap;
            foreach (RoadGraphVehicle vehicle in ActiveVehicles)
            {
                if (vehicle == null || vehicle.network != owner) continue;
                if ((vehicle.transform.position - position).sqrMagnitude < gapSquared) return false;
            }
            return true;
        }

        private static List<RoadGraphVehicle> GetVehiclesOnLane(RoadLane lane)
        {
            RefreshLaneOccupancyIndex();
            return lane != null && VehiclesByLane.TryGetValue(lane, out List<RoadGraphVehicle> vehicles)
                ? vehicles : null;
        }

        private static void RefreshLaneOccupancyIndex()
        {
            if (laneIndexFixedTime == Time.fixedTime) return;
            foreach (List<RoadGraphVehicle> laneVehicles in VehiclesByLane.Values)
                laneVehicles.Clear();
            laneIndexFixedTime = Time.fixedTime;
            foreach (RoadGraphVehicle vehicle in ActiveVehicles)
            {
                if (vehicle == null || !vehicle.isActiveAndEnabled) continue;
                AddToLaneIndex(vehicle.currentLane, vehicle);
                if (vehicle.activeConnection != null) AddToLaneIndex(vehicle.activeConnection.ToLane, vehicle);
                AddToLaneIndex(vehicle.laneChangeDestination, vehicle);
            }
        }

        private static void AddToLaneIndex(RoadLane lane, RoadGraphVehicle vehicle)
        {
            if (lane == null) return;
            if (!VehiclesByLane.TryGetValue(lane, out List<RoadGraphVehicle> vehicles))
            {
                vehicles = new List<RoadGraphVehicle>();
                VehiclesByLane.Add(lane, vehicles);
            }
            if (!vehicles.Contains(vehicle)) vehicles.Add(vehicle);
        }

        private bool IsAtJunctionStopPoint()
        {
            return activeConnection == null && currentLane != null &&
                   waypointIndex == currentLane.Waypoints.Count - 1 && HasConnectionAtCurrentWaypoint();
        }

        private void OnDisable()
        {
            ActiveVehicles.Remove(this);
            if (activeConnection == null) return;
            RoadJunction junction = activeConnection.GetComponentInParent<RoadJunction>();
            if (junction != null) junction.ExitMovement(this);
        }

        internal void BindPool(TrafficVehiclePool pool) => vehiclePool = pool;

        internal void ResetForPool()
        {
            if (activeConnection != null)
            {
                RoadJunction junction = activeConnection.GetComponentInParent<RoadJunction>();
                if (junction != null) junction.ExitMovement(this);
            }
            network = null;
            startingLane = null;
            destinationLane = null;
            currentLane = null;
            activeConnection = null;
            nextMovement = null;
            plannedMovements.Clear();
            laneChangePath.Clear();
            laneChangeDestination = null;
            overtakeReturnLane = null;
            overtakeTarget = null;
            waypointIndex = 0;
            plannedMovementIndex = 0;
            laneChangePointIndex = 0;
            laneChangeTargetIndex = 0;
            currentSpeed = 0f;
            stoppedAtJunctionTime = 0f;
            lastRouteFailure = null;
            if (body != null && !body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        public void Despawn()
        {
            if (vehiclePool != null && vehiclePool.ReturnToPool(this)) return;
            Destroy(gameObject);
        }

        private bool HasConnectionAtCurrentWaypoint()
        {
            if (network == null || currentLane == null) return false;
            foreach (RoadLaneConnection connection in network.GetOutgoingConnections(currentLane))
                if (connection.FromWaypointIndex == waypointIndex) return true;
            return false;
        }

        public static Vector3 GetPlanarForward(RoadLane lane, int waypointIndex)
        {
            if (lane == null || lane.Waypoints.Count == 0) return Vector3.forward;
            Vector3 forward = lane.GetWorldForward(waypointIndex);
            forward.y = 0f;
            return forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
        }
    }
}
