using System;
using System.Collections.Generic;
using UnityEngine;
using WrldCity.Traffic;

namespace WrldCity.Roads
{
    public enum RoadJunctionSignalPlanMode
    {
        ManualMovements,
        OneIncomingApproachAtATime
    }

    [Serializable]
    public sealed class RoadJunctionPhase
    {
        public string phaseName = "Phase 1";
        [Min(1f)] public float greenSeconds = 16f;
        [Min(1f)] public float yellowSeconds = 3f;
        [Min(0.5f)] public float allRedSeconds = 1f;
        public List<RoadLaneConnection> movements = new List<RoadLaneConnection>();
        public List<RoadLaneConnection> permittedMovements = new List<RoadLaneConnection>();
        public bool isAutomaticApproach;
        public RoadLane incomingLane;
        public List<RoadLane> incomingLanes = new List<RoadLane>();
        public RoadSegment incomingSegment;
        public RoadLaneDirection incomingDirection;
    }

    [DisallowMultipleComponent]
    public sealed class RoadJunctionController : MonoBehaviour
    {
        [SerializeField] private RoadJunctionSignalPlanMode signalPlanMode = RoadJunctionSignalPlanMode.ManualMovements;
        [SerializeField] private List<RoadJunctionPhase> phases = new List<RoadJunctionPhase>();
        [SerializeField, HideInInspector] private List<RoadJunctionPhase> automaticApproachPhases = new List<RoadJunctionPhase>();
        [SerializeField] private bool startOnFirstPhase = true;
        [SerializeField] private float coordinationOffsetSeconds;

        [NonSerialized] private HashSet<RoadLaneConnection> unsafeMovements;
        [NonSerialized] private int safetyConflictRevision = -1;
        [NonSerialized] private int automaticApproachHash = int.MinValue;
        private int activePhaseIndex = -1;
        private TrafficSignalState state = TrafficSignalState.Red;
        private float stateTimer;

        public RoadJunctionSignalPlanMode SignalPlanMode => signalPlanMode;
        public IReadOnlyList<RoadJunctionPhase> Phases
        {
            get
            {
                EnsureAutomaticApproachPhases();
                return ActivePhases;
            }
        }
        public int ActivePhaseIndex => activePhaseIndex;
        public TrafficSignalState State => state;
        public float TimeRemaining => Mathf.Max(0f, stateTimer);
        public float CoordinationOffsetSeconds => coordinationOffsetSeconds;
        private List<RoadJunctionPhase> ActivePhases =>
            signalPlanMode == RoadJunctionSignalPlanMode.OneIncomingApproachAtATime
                ? automaticApproachPhases : phases;

        private void OnEnable()
        {
            RoadJunction junction = GetComponent<RoadJunction>();
            if (junction != null) junction.EnsureControllerModeDefault();
            EnsureAutomaticApproachPhases();
            RebuildSafetyCache();
            activePhaseIndex = ActivePhases.Count == 0 ? -1 : startOnFirstPhase ? 0 : ActivePhases.Count - 1;
            state = ActivePhases.Count == 0 ? TrafficSignalState.Red : TrafficSignalState.Green;
            stateTimer = ActivePhases.Count == 0 ? 0f : DurationFor(state);
        }

        private void OnValidate()
        {
            if (phases == null) phases = new List<RoadJunctionPhase>();
            if (automaticApproachPhases == null) automaticApproachPhases = new List<RoadJunctionPhase>();
            ClampPhaseTimings(phases);
            ClampPhaseTimings(automaticApproachPhases);
            automaticApproachHash = int.MinValue;
            EnsureAutomaticApproachPhases();
            RebuildSafetyCache();
        }

        private static void ClampPhaseTimings(List<RoadJunctionPhase> phaseList)
        {
            for (int i = 0; i < phaseList.Count; i++)
            {
                RoadJunctionPhase phase = phaseList[i];
                if (phase == null) continue;
                if (string.IsNullOrWhiteSpace(phase.phaseName)) phase.phaseName = $"Phase {i + 1}";
                if (phase.greenSeconds <= 0f) phase.greenSeconds = 16f;
                if (phase.yellowSeconds <= 0f) phase.yellowSeconds = 3f;
                if (phase.allRedSeconds <= 0f) phase.allRedSeconds = 1f;
                if (phase.movements == null) phase.movements = new List<RoadLaneConnection>();
                if (phase.permittedMovements == null) phase.permittedMovements = new List<RoadLaneConnection>();
                if (phase.incomingLanes == null) phase.incomingLanes = new List<RoadLane>();
            }
        }

        private sealed class IncomingApproachGroup
        {
            public RoadSegment segment;
            public RoadLaneDirection laneDirection;
            public float angle;
            public Vector3 outward;
            public readonly List<RoadLane> lanes = new List<RoadLane>();
            public readonly List<RoadLaneConnection> movements = new List<RoadLaneConnection>();
        }

        public void RefreshAutomaticApproachPhases()
        {
            automaticApproachHash = int.MinValue;
            EnsureAutomaticApproachPhases();
            RebuildSafetyCache();
        }

        [System.Obsolete("Use RefreshAutomaticApproachPhases instead.")]
        public void RefreshAutomaticLanePhases() => RefreshAutomaticApproachPhases();

        public void SetSignalPlanMode(RoadJunctionSignalPlanMode mode)
        {
            if (signalPlanMode == mode) return;
            signalPlanMode = mode;
            automaticApproachHash = int.MinValue;
            EnsureAutomaticApproachPhases();
            activePhaseIndex = ActivePhases.Count == 0 ? -1 : startOnFirstPhase ? 0 : ActivePhases.Count - 1;
            state = ActivePhases.Count == 0 ? TrafficSignalState.Red : TrafficSignalState.Green;
            stateTimer = ActivePhases.Count == 0 ? 0f : DurationFor(state);
            RebuildSafetyCache();
        }

        private void EnsureAutomaticApproachPhases()
        {
            if (signalPlanMode != RoadJunctionSignalPlanMode.OneIncomingApproachAtATime) return;
            if (automaticApproachPhases == null) automaticApproachPhases = new List<RoadJunctionPhase>();

            RoadJunction junction = GetComponent<RoadJunction>();
            var approaches = new List<IncomingApproachGroup>();
            int hash = 17;
            if (junction != null)
            {
                foreach (RoadLaneConnection movement in junction.GetConnections())
                {
                    if (movement == null || !movement.IsMovementEnabled || movement.FromLane == null ||
                        !movement.HasValidWaypointIndices || !movement.HasGeneratedConnector) continue;

                    RoadLane incomingLane = movement.FromLane;
                    Vector3 outward = -incomingLane.GetWorldForward(incomingLane.Waypoints.Count - 1);
                    outward.y = 0f;
                    if (outward.sqrMagnitude < 0.0001f)
                    {
                        outward = incomingLane.GetWorldPosition(incomingLane.Waypoints.Count - 1) - junction.transform.position;
                        outward.y = 0f;
                    }
                    outward = outward.sqrMagnitude > 0.0001f ? outward.normalized : Vector3.forward;
                    RoadSegment segment = incomingLane.Segment;
                    // A signal serves a physical approach, not a RoadSegment asset.
                    // Modular roads may split parallel lanes into separate segments,
                    // so group by the direction those lanes enter the junction.
                    IncomingApproachGroup approach = approaches.Find(candidate =>
                        Vector3.Dot(candidate.outward, outward) > 0.98f);
                    if (approach == null)
                    {
                        approach = new IncomingApproachGroup
                        {
                            segment = segment,
                            laneDirection = incomingLane.Direction,
                            outward = outward,
                            angle = Mathf.Atan2(outward.x, outward.z)
                        };
                        approaches.Add(approach);
                    }
                    if (!approach.lanes.Contains(incomingLane)) approach.lanes.Add(incomingLane);
                    approach.movements.Add(movement);
                    hash = hash * 31 + movement.GetHashCode();
                    hash = hash * 31 + incomingLane.GetHashCode();
                    hash = hash * 31 + incomingLane.Direction.GetHashCode();
                    hash = hash * 31 + (incomingLane.Segment != null ? incomingLane.Segment.GetHashCode() : 0);
                    hash = AddTextHash(hash, incomingLane.DisplayName);
                    hash = hash * 31 + incomingLane.GetWorldPosition(incomingLane.Waypoints.Count - 1).GetHashCode();
                }
            }

            if (hash == automaticApproachHash) return;
            approaches.Sort((first, second) => first.angle.CompareTo(second.angle));

            var previous = new List<RoadJunctionPhase>(automaticApproachPhases);
            var refreshed = new List<RoadJunctionPhase>(approaches.Count);
            foreach (IncomingApproachGroup approach in approaches)
            {
                RoadJunctionPhase phase = previous.Find(candidate => candidate != null && candidate.isAutomaticApproach &&
                    candidate.incomingLane != null &&
                    GetIncomingOutward(candidate.incomingLane, junction) != Vector3.zero &&
                    Vector3.Dot(GetIncomingOutward(candidate.incomingLane, junction), approach.outward) > 0.98f);
                if (phase == null)
                {
                    phase = new RoadJunctionPhase
                    {
                        greenSeconds = 16f,
                        yellowSeconds = 3f,
                        allRedSeconds = 1f
                    };
                }

                phase.phaseName = $"{GetCompassName(approach.angle)} approach ({approach.lanes.Count} lanes)";
                phase.isAutomaticApproach = true;
                phase.incomingLane = approach.lanes[0];
                phase.incomingSegment = approach.segment;
                phase.incomingDirection = approach.laneDirection;
                if (phase.incomingLanes == null) phase.incomingLanes = new List<RoadLane>();
                phase.incomingLanes.Clear();
                phase.incomingLanes.AddRange(approach.lanes);
                if (phase.movements == null) phase.movements = new List<RoadLaneConnection>();
                if (phase.permittedMovements == null) phase.permittedMovements = new List<RoadLaneConnection>();
                phase.movements.Clear();
                phase.movements.AddRange(approach.movements);
                phase.permittedMovements.Clear();
                phase.permittedMovements.AddRange(approach.movements);
                refreshed.Add(phase);
            }

            bool hadNoApproaches = automaticApproachPhases.Count == 0;
            automaticApproachPhases = refreshed;
            automaticApproachHash = hash;
            activePhaseIndex = refreshed.Count == 0 ? -1 : hadNoApproaches && activePhaseIndex < 0
                ? (startOnFirstPhase ? 0 : refreshed.Count - 1)
                : Mathf.Clamp(activePhaseIndex, 0, refreshed.Count - 1);
            if (refreshed.Count == 0)
            {
                state = TrafficSignalState.Red;
                stateTimer = 0f;
            }
            else if (hadNoApproaches && activePhaseIndex >= 0)
            {
                state = TrafficSignalState.Green;
                stateTimer = DurationFor(state);
            }
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        private static int AddTextHash(int hash, string value)
        {
            unchecked
            {
                if (value == null) return hash * 31;
                for (int i = 0; i < value.Length; i++) hash = hash * 31 + value[i];
                return hash;
            }
        }

        private static string GetCompassName(float angleRadians)
        {
            string[] directions = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
            float degrees = Mathf.Repeat(angleRadians * Mathf.Rad2Deg, 360f);
            int index = Mathf.RoundToInt(degrees / 45f) % directions.Length;
            return directions[index];
        }

        private void Update()
        {
            if (ActivePhases.Count == 0) return;
            RoadJunction junction = GetComponent<RoadJunction>();
            if (junction != null && junction.ControlMode != RoadJunctionControlMode.TrafficLights)
            {
                activePhaseIndex = -1;
                state = TrafficSignalState.Red;
                stateTimer = 0f;
                return;
            }
            if (activePhaseIndex < 0)
            {
                activePhaseIndex = startOnFirstPhase ? 0 : ActivePhases.Count - 1;
                state = TrafficSignalState.Green;
                stateTimer = DurationFor(state);
            }
            RoadNetwork network = junction != null ? junction.Network : null;
            RoadSignalCoordinator coordinator = network != null ? network.GetComponent<RoadSignalCoordinator>() : null;
            if (coordinator != null)
            {
                ApplyCoordinatedTime(coordinator.ElapsedTime + coordinationOffsetSeconds);
                return;
            }

            stateTimer -= Time.deltaTime;
            while (stateTimer <= 0f)
            {
                AdvanceState();
                stateTimer += DurationFor(state);
            }
        }

        public void AddDefaultPhase()
        {
            if (signalPlanMode != RoadJunctionSignalPlanMode.ManualMovements) return;
            phases.Add(new RoadJunctionPhase { phaseName = $"Phase {phases.Count + 1}" });
            RebuildSafetyCache();
            if (activePhaseIndex < 0)
            {
                activePhaseIndex = 0;
                state = TrafficSignalState.Green;
                stateTimer = DurationFor(state);
            }
        }

        public void RemovePhaseAt(int index)
        {
            if (signalPlanMode != RoadJunctionSignalPlanMode.ManualMovements) return;
            if (index < 0 || index >= phases.Count) return;
            phases.RemoveAt(index);
            activePhaseIndex = phases.Count == 0 ? -1 : Mathf.Clamp(activePhaseIndex, 0, phases.Count - 1);
            state = phases.Count == 0 ? TrafficSignalState.Red : TrafficSignalState.Green;
            stateTimer = phases.Count == 0 ? 0f : DurationFor(state);
            RebuildSafetyCache();
        }

        public bool ToggleMovementInPhase(int phaseIndex, RoadLaneConnection movement)
        {
            if (signalPlanMode != RoadJunctionSignalPlanMode.ManualMovements || movement == null ||
                phaseIndex < 0 || phaseIndex >= phases.Count) return false;
            RoadJunctionPhase selectedPhase = phases[phaseIndex];
            if (selectedPhase == null) return false;
            if (selectedPhase.movements == null) selectedPhase.movements = new List<RoadLaneConnection>();

            if (selectedPhase.movements.Remove(movement))
            {
                selectedPhase.permittedMovements?.Remove(movement);
                RebuildSafetyCache();
                return false;
            }

            foreach (RoadJunctionPhase phase in phases)
                if (phase != null)
                {
                    phase.movements?.Remove(movement);
                    phase.permittedMovements?.Remove(movement);
                }
            selectedPhase.movements.Add(movement);
            RebuildSafetyCache();
            return true;
        }

        public bool TogglePermittedMovement(int phaseIndex, RoadLaneConnection movement)
        {
            if (signalPlanMode != RoadJunctionSignalPlanMode.ManualMovements || movement == null ||
                phaseIndex < 0 || phaseIndex >= phases.Count || phases[phaseIndex] == null)
                return false;
            RoadJunctionPhase phase = phases[phaseIndex];
            if (phase.movements == null) phase.movements = new List<RoadLaneConnection>();
            if (phase.permittedMovements == null) phase.permittedMovements = new List<RoadLaneConnection>();
            if (!phase.movements.Contains(movement))
            {
                ToggleMovementInPhase(phaseIndex, movement);
                phase = phases[phaseIndex];
            }
            bool wasPermitted = phase.permittedMovements.Remove(movement);
            if (!wasPermitted) phase.permittedMovements.Add(movement);
            RebuildSafetyCache();
            return !wasPermitted;
        }

        public bool IsPermittedMovement(int phaseIndex, RoadLaneConnection movement)
        {
            List<RoadJunctionPhase> activePhases = ActivePhases;
            return phaseIndex >= 0 && phaseIndex < activePhases.Count && activePhases[phaseIndex] != null &&
                   activePhases[phaseIndex].permittedMovements != null &&
                   activePhases[phaseIndex].permittedMovements.Contains(movement);
        }

        public bool MustYieldToProtectedTraffic(RoadLaneConnection permittedMovement, RoadJunction junction)
        {
            if (junction == null || !IsPermittedMovement(activePhaseIndex, permittedMovement)) return false;
            RoadJunctionPhase phase = ActivePhases[activePhaseIndex];
            if (phase?.movements == null || phase.permittedMovements == null) return false;
            foreach (RoadLaneConnection protectedMovement in phase.movements)
            {
                if (protectedMovement == null || protectedMovement == permittedMovement ||
                    phase.permittedMovements.Contains(protectedMovement) ||
                    !protectedMovement.IsMovementEnabled || !HasConflict(permittedMovement, protectedMovement) ||
                    protectedMovement.FromLane == null || protectedMovement.FromLane.Waypoints.Count == 0) continue;
                foreach (RoadGraphVehicle vehicle in RoadGraphVehicle.AllActiveVehicles)
                {
                    if (vehicle == null || vehicle.Network != junction.Network ||
                        vehicle.CurrentLane != protectedMovement.FromLane) continue;
                    Vector3 stopPoint = protectedMovement.FromLane.GetWorldPosition(protectedMovement.FromWaypointIndex);
                    Vector3 toStop = stopPoint - vehicle.transform.position;
                    toStop.y = 0f;
                    float distance = toStop.magnitude;
                    if (distance > 14f) continue;
                    if (distance > 0.1f && Vector3.Dot(vehicle.transform.forward, toStop.normalized) < 0.25f) continue;
                    return true;
                }
            }
            return false;
        }

        public bool IsMovementInPhase(int phaseIndex, RoadLaneConnection movement)
        {
            List<RoadJunctionPhase> activePhases = ActivePhases;
            return phaseIndex >= 0 && phaseIndex < activePhases.Count && activePhases[phaseIndex] != null &&
                   activePhases[phaseIndex].movements != null && activePhases[phaseIndex].movements.Contains(movement);
        }

        public RoadLaneConnection[] GetMovementsForIncomingLane(RoadLane incomingLane)
        {
            if (incomingLane == null) return new RoadLaneConnection[0];
            if (signalPlanMode == RoadJunctionSignalPlanMode.OneIncomingApproachAtATime)
            {
                int phaseIndex = GetAutomaticApproachIndex(incomingLane);
                if (phaseIndex >= 0 && phaseIndex < automaticApproachPhases.Count &&
                    automaticApproachPhases[phaseIndex]?.movements != null)
                    return automaticApproachPhases[phaseIndex].movements.ToArray();
                return new RoadLaneConnection[0];
            }

            var result = new List<RoadLaneConnection>();
            RoadJunction junction = GetComponent<RoadJunction>();
            if (junction == null) return result.ToArray();
            foreach (RoadLaneConnection movement in junction.GetConnections())
                if (movement != null && movement.IsMovementEnabled && movement.FromLane == incomingLane)
                    result.Add(movement);
            return result.ToArray();
        }

        public TrafficSignalState GetStateForIncomingLane(RoadLane incomingLane)
        {
            if (incomingLane == null) return TrafficSignalState.Red;
            if (signalPlanMode == RoadJunctionSignalPlanMode.OneIncomingApproachAtATime)
            {
                int phaseIndex = GetAutomaticApproachIndex(incomingLane);
                if (phaseIndex < 0 || phaseIndex >= automaticApproachPhases.Count ||
                    automaticApproachPhases[phaseIndex]?.movements == null ||
                    automaticApproachPhases[phaseIndex].movements.Count == 0) return TrafficSignalState.Red;
                return GetStateFor(automaticApproachPhases[phaseIndex].movements[0]);
            }

            RoadJunction junction = GetComponent<RoadJunction>();
            if (junction == null) return TrafficSignalState.Red;
            bool foundMovement = false;
            TrafficSignalState approachState = TrafficSignalState.Red;
            foreach (RoadLaneConnection movement in junction.GetConnections())
            {
                if (movement == null || !movement.IsMovementEnabled || movement.FromLane != incomingLane) continue;
                TrafficSignalState movementState = GetStateFor(movement);
                if (foundMovement && movementState != approachState) return TrafficSignalState.Red;
                approachState = movementState;
                foundMovement = true;
            }
            return foundMovement ? approachState : TrafficSignalState.Red;
        }

        public int GetAutomaticApproachIndex(RoadLane incomingLane)
        {
            if (incomingLane == null || signalPlanMode != RoadJunctionSignalPlanMode.OneIncomingApproachAtATime)
                return -1;
            for (int i = 0; i < automaticApproachPhases.Count; i++)
            {
                RoadJunctionPhase phase = automaticApproachPhases[i];
                if (phase != null && phase.incomingLanes != null && phase.incomingLanes.Contains(incomingLane))
                    return i;
            }
            return -1;
        }

        private static Vector3 GetIncomingOutward(RoadLane lane, RoadJunction junction)
        {
            if (lane == null || junction == null || lane.Waypoints.Count == 0) return Vector3.zero;
            Vector3 outward = -lane.GetWorldForward(lane.Waypoints.Count - 1);
            outward.y = 0f;
            if (outward.sqrMagnitude < 0.0001f)
            {
                outward = lane.GetWorldPosition(lane.Waypoints.Count - 1) - junction.transform.position;
                outward.y = 0f;
            }
            return outward.sqrMagnitude > 0.0001f ? outward.normalized : Vector3.zero;
        }

        public int GetAssignedPhaseIndex(RoadLaneConnection movement)
        {
            if (movement == null) return -1;
            List<RoadJunctionPhase> activePhases = ActivePhases;
            for (int i = 0; i < activePhases.Count; i++)
                if (activePhases[i] != null && activePhases[i].movements != null && activePhases[i].movements.Contains(movement)) return i;
            return -1;
        }

        public bool IsMovementUnsafe(RoadLaneConnection movement)
        {
            EnsureSafetyCache();
            return movement != null && unsafeMovements.Contains(movement);
        }

        public void RefreshMovementSafety()
        {
            EnsureAutomaticApproachPhases();
            RoadJunction junction = GetComponent<RoadJunction>();
            if (junction != null) junction.RefreshMovementConflicts();
            RebuildSafetyCache();
        }

        public bool HasSameTimingPlan(RoadJunctionController other)
        {
            if (other == null || Phases.Count != other.Phases.Count) return false;
            for (int i = 0; i < Phases.Count; i++)
            {
                RoadJunctionPhase first = Phases[i];
                RoadJunctionPhase second = other.Phases[i];
                if (first == null || second == null ||
                    !Mathf.Approximately(first.greenSeconds, second.greenSeconds) ||
                    !Mathf.Approximately(first.yellowSeconds, second.yellowSeconds) ||
                    !Mathf.Approximately(first.allRedSeconds, second.allRedSeconds)) return false;
            }
            return true;
        }

        private void ApplyCoordinatedTime(float elapsedTime)
        {
            List<RoadJunctionPhase> activePhases = ActivePhases;
            float cycleLength = 0f;
            foreach (RoadJunctionPhase phase in activePhases)
                if (phase != null)
                    cycleLength += Mathf.Max(1f, phase.greenSeconds) + Mathf.Max(1f, phase.yellowSeconds) +
                                   Mathf.Max(0.5f, phase.allRedSeconds);
            if (cycleLength <= 0f) return;

            float timeInCycle = Mathf.Repeat(elapsedTime, cycleLength);
            for (int i = 0; i < activePhases.Count; i++)
            {
                RoadJunctionPhase phase = activePhases[i];
                if (phase == null) continue;
                float green = Mathf.Max(1f, phase.greenSeconds);
                float yellow = Mathf.Max(1f, phase.yellowSeconds);
                float allRed = Mathf.Max(0.5f, phase.allRedSeconds);
                if (timeInCycle < green)
                {
                    activePhaseIndex = i;
                    state = TrafficSignalState.Green;
                    stateTimer = green - timeInCycle;
                    return;
                }
                timeInCycle -= green;
                if (timeInCycle < yellow)
                {
                    activePhaseIndex = i;
                    state = TrafficSignalState.Yellow;
                    stateTimer = yellow - timeInCycle;
                    return;
                }
                timeInCycle -= yellow;
                if (timeInCycle < allRed)
                {
                    activePhaseIndex = i;
                    state = TrafficSignalState.Red;
                    stateTimer = allRed - timeInCycle;
                    return;
                }
                timeInCycle -= allRed;
            }

            activePhaseIndex = 0;
            state = TrafficSignalState.Green;
            stateTimer = DurationFor(state);
        }

        public TrafficSignalState GetStateFor(RoadLaneConnection movement)
        {
            EnsureAutomaticApproachPhases();
            List<RoadJunctionPhase> activePhases = ActivePhases;
            if (movement == null || activePhases.Count == 0 || activePhaseIndex < 0)
                return TrafficSignalState.Red;
            RoadJunction junction = GetComponent<RoadJunction>();
            if (junction != null && junction.ControlMode != RoadJunctionControlMode.TrafficLights)
                return TrafficSignalState.Red;

            RoadJunctionPhase activePhase = activePhases[activePhaseIndex];
            if (activePhase == null || activePhase.movements == null || !activePhase.movements.Contains(movement))
                return TrafficSignalState.Red;

            EnsureSafetyCache();
            return unsafeMovements.Contains(movement) ? TrafficSignalState.Red : state;
        }

        public bool CanProceed(RoadLaneConnection movement) => GetStateFor(movement) == TrafficSignalState.Green;

        public List<string> ValidateConfiguration(RoadJunction junction)
        {
            EnsureAutomaticApproachPhases();
            List<RoadJunctionPhase> activePhases = ActivePhases;
            var issues = new List<string>();
            if (activePhases.Count == 0)
            {
                issues.Add($"{name}: no signal phases exist; controlled movements remain red.");
                return issues;
            }

            var phaseByMovement = new Dictionary<RoadLaneConnection, int>();
            for (int i = 0; i < activePhases.Count; i++)
            {
                RoadJunctionPhase phase = activePhases[i];
                if (phase == null)
                {
                    issues.Add($"{name}: phase {i + 1} is missing.");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(phase.phaseName))
                    issues.Add($"{name}: phase {i + 1} needs a name.");
                if (phase.greenSeconds < 1f || phase.yellowSeconds < 1f || phase.allRedSeconds < 0.5f)
                    issues.Add($"{name}: '{phase.phaseName}' timing is too short or unset.");
                if (phase.movements == null || phase.movements.Count == 0)
                {
                    issues.Add($"{name}: '{phase.phaseName}' has no movements.");
                    continue;
                }

                foreach (RoadLaneConnection movement in phase.movements)
                {
                    if (movement == null)
                    {
                        issues.Add($"{name}: '{phase.phaseName}' contains an empty movement slot.");
                        continue;
                    }
                    if (!movement.IsMovementEnabled)
                        issues.Add($"{name}: '{movement.name}' is assigned to '{phase.phaseName}' but is disabled.");
                    if (phase.permittedMovements != null && phase.permittedMovements.Contains(movement) &&
                        !phase.movements.Contains(movement))
                        issues.Add($"{name}: '{movement.name}' is marked permitted in '{phase.phaseName}' but is not assigned to that phase.");
                    if (junction != null && Array.IndexOf(junction.GetConnections(), movement) < 0)
                        issues.Add($"{name}: '{movement.name}' is not owned by this junction.");
                    if (phaseByMovement.TryGetValue(movement, out int previousPhase))
                        issues.Add($"{name}: '{movement.name}' is assigned to both '{activePhases[previousPhase].phaseName}' and '{phase.phaseName}'.");
                    else
                        phaseByMovement.Add(movement, i);
                }
            }

            if (junction != null)
            {
                foreach (RoadLaneConnection movement in junction.GetConnections())
                {
                    if (movement != null && movement.IsMovementEnabled && !phaseByMovement.ContainsKey(movement))
                        issues.Add($"{name}: '{movement.name}' is not assigned to a phase and remains red.");
                }
            }

            RebuildSafetyCache();
            foreach (RoadLaneConnection movement in unsafeMovements)
                issues.Add($"{name}: '{movement.name}' conflicts with another movement assigned to the same phase. Both are held red until separated into safe phases.");

            return issues;
        }

        public bool AreMovementsConflicting(RoadLaneConnection first, RoadLaneConnection second)
        {
            RoadJunction junction = GetComponent<RoadJunction>();
            return junction != null && junction.AreMovementsConflicting(first, second);
        }

        public static bool MovementsConflict(RoadLaneConnection first, RoadLaneConnection second)
        {
            if (first == null || second == null || first == second) return false;
            RoadJunction firstJunction = first.GetComponentInParent<RoadJunction>();
            RoadJunction secondJunction = second.GetComponentInParent<RoadJunction>();
            return firstJunction != null && firstJunction == secondJunction &&
                   firstJunction.AreMovementsConflicting(first, second);
        }

        private bool HasConflict(RoadLaneConnection first, RoadLaneConnection second)
        {
            RoadJunction junction = GetComponent<RoadJunction>();
            return junction != null && junction.AreMovementsConflicting(first, second);
        }

        private void RebuildSafetyCache()
        {
            unsafeMovements = new HashSet<RoadLaneConnection>();
            List<RoadJunctionPhase> activePhases = ActivePhases;
            if (activePhases == null)
            {
                safetyConflictRevision = GetComponent<RoadJunction>()?.ConflictRevision ?? 0;
                return;
            }

            foreach (RoadJunctionPhase phase in activePhases)
            {
                if (phase?.movements == null) continue;
                for (int i = 0; i < phase.movements.Count; i++)
                {
                    RoadLaneConnection first = phase.movements[i];
                    if (first == null || !first.IsMovementEnabled) continue;
                    for (int j = i + 1; j < phase.movements.Count; j++)
                    {
                        RoadLaneConnection second = phase.movements[j];
                        if (second == null || !second.IsMovementEnabled || !HasConflict(first, second)) continue;
                        bool firstPermitted = phase.permittedMovements != null && phase.permittedMovements.Contains(first);
                        bool secondPermitted = phase.permittedMovements != null && phase.permittedMovements.Contains(second);
                        // Permitted movements share green, but yield at runtime:
                        // protected traffic has priority and junction reservations
                        // serialize permitted movements that would occupy the same space.
                        if (firstPermitted || secondPermitted) continue;
                        unsafeMovements.Add(first);
                        unsafeMovements.Add(second);
                    }
                }
            }
            safetyConflictRevision = GetComponent<RoadJunction>()?.ConflictRevision ?? 0;
        }

        private void EnsureSafetyCache()
        {
            RoadJunction junction = GetComponent<RoadJunction>();
            if (junction != null) _ = junction.MovementConflicts;
            if (unsafeMovements == null || safetyConflictRevision != (junction?.ConflictRevision ?? 0))
                RebuildSafetyCache();
        }

        private void AdvanceState()
        {
            if (state == TrafficSignalState.Green)
            {
                state = TrafficSignalState.Yellow;
                return;
            }
            if (state == TrafficSignalState.Yellow)
            {
                state = TrafficSignalState.Red;
                return;
            }
            activePhaseIndex = (activePhaseIndex + 1) % ActivePhases.Count;
            state = TrafficSignalState.Green;
        }

        private float DurationFor(TrafficSignalState currentState)
        {
            List<RoadJunctionPhase> activePhases = ActivePhases;
            if (activePhases == null || activePhases.Count == 0) return 0f;
            RoadJunctionPhase phase = activePhases[Mathf.Clamp(activePhaseIndex, 0, activePhases.Count - 1)];
            if (phase == null) return 0.5f;
            return currentState switch
            {
                TrafficSignalState.Green => Mathf.Max(1f, phase.greenSeconds),
                TrafficSignalState.Yellow => Mathf.Max(1f, phase.yellowSeconds),
                _ => Mathf.Max(0.5f, phase.allRedSeconds)
            };
        }
    }
}
