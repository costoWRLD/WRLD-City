using System.Collections.Generic;
using UnityEngine;

namespace WrldCity.Traffic
{
    [DisallowMultipleComponent]
    public sealed class TrafficRoute : MonoBehaviour
    {
        [SerializeField] private List<TrafficWaypoint> waypoints = new List<TrafficWaypoint>();
        [SerializeField] private LayerMask waypointSurfaceLayers = ~0;
        [Header("Scene View Direction Markers")]
        [SerializeField] private bool showDirectionMarkers = true;
        [SerializeField, Min(0.25f)] private float directionMarkerSpacing = 5f;
        [SerializeField, Min(0.1f)] private float directionMarkerLength = 1f;
        [SerializeField, Min(0.1f)] private float directionMarkerWidth = 0.8f;
        [SerializeField] private float directionMarkerLift = 0.08f;
        [SerializeField] private Color directionMarkerColor = new Color(1f, 0.66f, 0.12f, 1f);

        public IReadOnlyList<TrafficWaypoint> Waypoints => waypoints;
        public LayerMask WaypointSurfaceLayers => waypointSurfaceLayers;
        public bool ShowDirectionMarkers => showDirectionMarkers;
        public float DirectionMarkerSpacing => directionMarkerSpacing;
        public float DirectionMarkerLength => directionMarkerLength;
        public float DirectionMarkerWidth => directionMarkerWidth;
        public float DirectionMarkerLift => directionMarkerLift;
        public Color DirectionMarkerColor => directionMarkerColor;
        public int Count => waypoints.Count;
        public TrafficWaypoint GetWaypoint(int index) => waypoints[index];

        public void RebuildFromChildren()
        {
            waypoints.Clear();
            foreach (Transform child in transform)
            {
                if (child.TryGetComponent(out TrafficWaypoint waypoint))
                    waypoints.Add(waypoint);
            }
        }

    }
}
