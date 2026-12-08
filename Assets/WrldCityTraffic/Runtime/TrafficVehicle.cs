using System.Collections.Generic;
using UnityEngine;

namespace WrldCity.Traffic
{
    [RequireComponent(typeof(Rigidbody))]
    [DisallowMultipleComponent]
    public sealed class TrafficVehicle : MonoBehaviour
    {
        private static readonly HashSet<TrafficVehicle> ActiveVehicles = new HashSet<TrafficVehicle>();
        [Header("Driving")]
        [Min(0.1f)] public float acceleration = 8f;
        [Min(0.1f)] public float braking = 14f;
        [Min(0.1f)] public float turnSpeed = 5f;
        [Min(0.1f)] public float waypointReachDistance = 2f;
        [Min(0f)] public float stopBuffer = 1.5f;
        [Header("Traffic")]
        public LayerMask vehicleLayers = ~0;
        [Min(1f)] public float sensorRange = 10f;
        [Min(0f)] public float followDistance = 5f;
        public bool allowOvertaking = true;
        [Min(0.5f)] public float overtakeDuration = 3f;
        [Min(0f)] public float overtakeSideOffset = 2.5f;

        private Rigidbody body;
        private TrafficRoute route;
        private int waypointIndex;
        private float currentSpeed;
        private float overtakeTimer;
        private int overtakeDirection = 1;
        private TrafficVehicle vehicleAhead;
        private TrafficVehiclePool vehiclePool;

        public TrafficRoute Route => route;
        public int WaypointIndex => waypointIndex;
        public static int ActiveCount => ActiveVehicles.Count;

        private void OnEnable() => ActiveVehicles.Add(this);

        private void OnDisable() => ActiveVehicles.Remove(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetVehicleRegistry() => ActiveVehicles.Clear();

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            body.constraints |= RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        }

        public void SetRoute(TrafficRoute newRoute, int startIndex = 0)
        {
            route = newRoute;
            waypointIndex = route == null || route.Count == 0 ? 0 : Mathf.Clamp(startIndex, 0, route.Count - 1);
            currentSpeed = 0f;
            overtakeTimer = 0f;
            vehicleAhead = null;
        }

        internal void BindPool(TrafficVehiclePool pool) => vehiclePool = pool;

        internal void ResetForPool()
        {
            route = null;
            waypointIndex = 0;
            currentSpeed = 0f;
            overtakeTimer = 0f;
            overtakeDirection = 1;
            vehicleAhead = null;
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

        private void FixedUpdate()
        {
            if (route == null || route.Count == 0) return;

            TrafficWaypoint target = route.GetWaypoint(waypointIndex);
            if (target == null) return;

            Vector3 toWaypoint = target.Position - body.position;
            if (toWaypoint.magnitude <= waypointReachDistance)
            {
                waypointIndex = (waypointIndex + 1) % route.Count;
                target = route.GetWaypoint(waypointIndex);
                if (target == null) return;
                toWaypoint = target.Position - body.position;
            }

            vehicleAhead = FindVehicleAhead();
            bool mustStop = target.trafficLight != null && target.trafficLight.RequiresStop &&
                            toWaypoint.magnitude <= target.stopDistance + stopBuffer;
            float desiredSpeed = target.speedLimit;

            if (vehicleAhead != null)
            {
                float gap = Vector3.Distance(transform.position, vehicleAhead.transform.position);
                if (gap < followDistance || !TryStartOvertake())
                    desiredSpeed = Mathf.Min(desiredSpeed, vehicleAhead.currentSpeed);
            }

            if (mustStop) desiredSpeed = 0f;
            currentSpeed = Mathf.MoveTowards(currentSpeed, desiredSpeed, (desiredSpeed < currentSpeed ? braking : acceleration) * Time.fixedDeltaTime);

            Vector3 travelTarget = target.Position;
            if (overtakeTimer > 0f)
            {
                overtakeTimer -= Time.fixedDeltaTime;
                travelTarget += transform.right * overtakeSideOffset * overtakeDirection;
            }

            Vector3 direction = travelTarget - body.position;
            direction.y = 0f;
            if (direction.sqrMagnitude > 0.01f)
            {
                Quaternion rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
                body.MoveRotation(Quaternion.Slerp(body.rotation, rotation, turnSpeed * Time.fixedDeltaTime));
            }

            body.MovePosition(body.position + transform.forward * currentSpeed * Time.fixedDeltaTime);
        }

        private TrafficVehicle FindVehicleAhead()
        {
            if (!Physics.SphereCast(transform.position + Vector3.up * 0.5f, 0.6f, transform.forward,
                    out RaycastHit hit, sensorRange, vehicleLayers, QueryTriggerInteraction.Ignore)) return null;
            TrafficVehicle found = hit.collider.GetComponentInParent<TrafficVehicle>();
            return found != this && found != null && found.route == route ? found : null;
        }

        private bool TryStartOvertake()
        {
            if (!allowOvertaking || overtakeTimer > 0f || vehicleAhead == null) return false;
            Vector3 origin = transform.position + Vector3.up * 0.5f;
            Vector3 side = transform.right * overtakeSideOffset;
            bool leftClear = !Physics.SphereCast(origin, 0.7f, -side.normalized, out _, overtakeSideOffset * 2f, vehicleLayers, QueryTriggerInteraction.Ignore);
            bool rightClear = !Physics.SphereCast(origin, 0.7f, side.normalized, out _, overtakeSideOffset * 2f, vehicleLayers, QueryTriggerInteraction.Ignore);
            if (!leftClear && !rightClear) return false;

            overtakeDirection = rightClear ? 1 : -1;
            overtakeTimer = overtakeDuration;
            return true;
        }
    }
}
