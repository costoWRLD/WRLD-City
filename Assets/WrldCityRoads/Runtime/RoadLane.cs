using System;
using System.Collections.Generic;
using UnityEngine;

namespace WrldCity.Roads
{
    [Flags]
    public enum RoadVehicleClass
    {
        Passenger = 1,
        Bus = 2,
        Truck = 4,
        Emergency = 8,
        All = Passenger | Bus | Truck | Emergency
    }

    public enum RoadLaneDirection
    {
        AlongCenterline,
        AgainstCenterline
    }

    [Serializable]
    public struct RoadLaneWaypoint
    {
        public Vector3 localPosition;
        public Vector3 localForward;
        [Min(0f)] public float speedLimit;

        public RoadLaneWaypoint(Vector3 position, Vector3 forward, float speed)
        {
            localPosition = position;
            localForward = forward;
            speedLimit = speed;
        }
    }

    [DisallowMultipleComponent]
    public sealed class RoadLane : MonoBehaviour
    {
        [SerializeField] private string laneId;
        [SerializeField] private RoadSegment segment;
        [SerializeField] private RoadLaneDirection direction;
        [SerializeField, Min(0)] private int laneIndex;
        [SerializeField] private bool isActive = true;
        [SerializeField] private bool allowLaneChanges = true;
        [SerializeField] private RoadVehicleClass allowedVehicles = RoadVehicleClass.All;
        [SerializeField] private List<RoadLaneWaypoint> waypoints = new List<RoadLaneWaypoint>();

        public string LaneId => laneId;
        public RoadSegment Segment => segment;
        public RoadLaneDirection Direction => direction;
        public int LaneIndex => laneIndex;
        public string DisplayName => BuildDisplayName(segment, direction, laneIndex, name);
        public bool IsActive => isActive;
        public bool AllowLaneChanges => allowLaneChanges;
        public RoadVehicleClass AllowedVehicles => allowedVehicles;
        public IReadOnlyList<RoadLaneWaypoint> Waypoints => waypoints;
        public float ApproximateLength
        {
            get
            {
                float distance = 0f;
                for (int i = 1; i < waypoints.Count; i++)
                    distance += Vector3.Distance(GetWorldPosition(i - 1), GetWorldPosition(i));
                return distance;
            }
        }

        public Vector3 GetWorldPosition(int index) => transform.TransformPoint(waypoints[index].localPosition);
        public Vector3 GetWorldForward(int index)
        {
            if (index < 0 || index >= waypoints.Count) return transform.forward;
            if (waypoints.Count > 1)
            {
                int previous = Mathf.Max(0, index - 1);
                int next = Mathf.Min(waypoints.Count - 1, index + 1);
                Vector3 direction = GetWorldPosition(next) - GetWorldPosition(previous);
                if (direction.sqrMagnitude > 0.0001f) return direction.normalized;
            }
            return transform.TransformDirection(waypoints[index].localForward).normalized;
        }
        public float GetSpeedLimit(int index) => waypoints[index].speedLimit;
        public bool AllowsVehicle(RoadVehicleClass vehicleClass) => (allowedVehicles & vehicleClass) != 0;

        public void SetWaypointPosition(int index, Vector3 localPosition)
        {
            if (index < 0 || index >= waypoints.Count) return;
            RoadLaneWaypoint waypoint = waypoints[index];
            waypoint.localPosition = localPosition;
            waypoints[index] = waypoint;
            RoadNetwork network = GetComponentInParent<RoadNetwork>();
            if (network != null) network.RefreshJunctionSafetyCaches();
        }

        internal void SetGeneratedData(RoadSegment owner, RoadLaneDirection laneDirection, int index,
            List<RoadLaneWaypoint> points)
        {
            segment = owner;
            direction = laneDirection;
            laneIndex = index;
            isActive = true;
            if (string.IsNullOrEmpty(laneId)) laneId = Guid.NewGuid().ToString("N");
            waypoints = points;
            RefreshDisplayName();
        }

        public void RefreshDisplayName() => gameObject.name = BuildDisplayName(segment, direction, laneIndex, name);

        private static string BuildDisplayName(RoadSegment owner, RoadLaneDirection laneDirection,
            int index, string fallback)
        {
            if (owner == null) return fallback;
            string roadName = owner.name;
            string travelDirection = laneDirection == RoadLaneDirection.AlongCenterline
                ? "Along Centerline" : "Against Centerline";
            return $"{roadName} | {travelDirection} | Lane {index + 1}";
        }

        internal void MarkInactive()
        {
            isActive = false;
        }
    }
}
