using System.Collections.Generic;
using UnityEngine;
using WrldCity.Traffic;

namespace WrldCity.Roads
{
    [DisallowMultipleComponent]
    public sealed class RoadJunctionSignalHead : MonoBehaviour
    {
        [SerializeField] private RoadJunctionController controller;
        [SerializeField, Tooltip("When enabled, this signal follows every movement from the selected approach, including parallel lanes travelling in the same direction.")]
        private bool followIncomingLane;
        [SerializeField] private RoadLane incomingLane;
        [SerializeField] private List<RoadLaneConnection> controlledMovements = new List<RoadLaneConnection>();
        [SerializeField] private GameObject redVisual;
        [SerializeField] private GameObject yellowVisual;
        [SerializeField] private GameObject greenVisual;
        [SerializeField] private TrafficLightController signalLogic;

        private TrafficSignalState lastState;
        private bool hasRenderedState;

        public IReadOnlyList<RoadLaneConnection> ControlledMovements => followIncomingLane && controller != null
            ? controller.GetMovementsForIncomingLane(incomingLane)
            : controlledMovements;
        public RoadJunctionController Controller => controller;
        public bool FollowsIncomingApproach => followIncomingLane;
        public bool FollowsIncomingLane => followIncomingLane;
        public RoadLane IncomingLane => incomingLane;
        public bool HasAllVisualStates => redVisual != null && yellowVisual != null && greenVisual != null;

        public bool HasConsistentPhaseProgram()
        {
            IReadOnlyList<RoadLaneConnection> movements = ControlledMovements;
            if (controller == null || movements == null || movements.Count == 0) return false;
            int phase = controller.GetAssignedPhaseIndex(movements[0]);
            for (int i = 1; i < movements.Count; i++)
                if (controller.GetAssignedPhaseIndex(movements[i]) != phase) return false;
            return phase >= 0;
        }

        public void SetController(RoadJunctionController value) => controller = value;

        public void ConfigureIncomingLane(RoadJunctionController owner, RoadLane lane)
        {
            controller = owner;
            incomingLane = lane;
            followIncomingLane = lane != null;
            hasRenderedState = false;
            RefreshVisuals();
        }

        public void ConfigureIncomingApproach(RoadJunctionController owner, RoadLane representativeLane) =>
            ConfigureIncomingLane(owner, representativeLane);

        public bool ToggleMovement(RoadLaneConnection movement)
        {
            if (movement == null) return false;
            if (controlledMovements == null) controlledMovements = new List<RoadLaneConnection>();
            if (controlledMovements.Remove(movement)) return false;
            controlledMovements.Add(movement);
            return true;
        }

        private void OnEnable()
        {
            ResolveController();
            hasRenderedState = false;
            RefreshVisuals();
        }

        private void OnValidate()
        {
            ResolveController();
            hasRenderedState = false;
            RefreshVisuals();
        }

        private void LateUpdate() => RefreshVisuals();

        private void OnDisable()
        {
            if (signalLogic != null) signalLogic.UseTimedCycle();
        }

        public TrafficSignalState GetDisplayedState()
        {
            if (controller == null) return TrafficSignalState.Red;
            if (followIncomingLane) return controller.GetStateForIncomingLane(incomingLane);
            if (controlledMovements == null || controlledMovements.Count == 0) return TrafficSignalState.Red;

            TrafficSignalState result = controller.GetStateFor(controlledMovements[0]);
            for (int i = 1; i < controlledMovements.Count; i++)
                if (controlledMovements[i] == null || controller.GetStateFor(controlledMovements[i]) != result)
                    return TrafficSignalState.Red;
            return result;
        }

        private void ResolveController()
        {
            if (controller == null) controller = GetComponentInParent<RoadJunctionController>();
        }

        private void RefreshVisuals()
        {
            TrafficSignalState current = GetDisplayedState();
            if (hasRenderedState && lastState == current) return;
            SetActive(redVisual, current == TrafficSignalState.Red);
            SetActive(yellowVisual, current == TrafficSignalState.Yellow);
            SetActive(greenVisual, current == TrafficSignalState.Green);
            if (signalLogic != null) signalLogic.SetExternallyControlledState(current);
            lastState = current;
            hasRenderedState = true;
        }

        private static void SetActive(GameObject visual, bool active)
        {
            if (visual != null && visual.activeSelf != active) visual.SetActive(active);
        }
    }
}
