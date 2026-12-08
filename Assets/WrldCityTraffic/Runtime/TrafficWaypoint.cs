using UnityEngine;

namespace WrldCity.Traffic
{
    [DisallowMultipleComponent]
    public sealed class TrafficWaypoint : MonoBehaviour
    {
        [Min(0f)] public float speedLimit = 12f;
        public TrafficLightController trafficLight;
        [Min(0f)] public float stopDistance = 2f;

        public Vector3 Position => transform.position;
        public Vector3 Forward => transform.forward;

        private void OnDrawGizmos()
        {
            Gizmos.color = trafficLight == null ? new Color(0.2f, 0.85f, 1f) : Color.yellow;
            Gizmos.DrawSphere(transform.position, 0.35f);
        }
    }
}
