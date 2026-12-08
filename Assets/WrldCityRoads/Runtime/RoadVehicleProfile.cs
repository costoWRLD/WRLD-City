using UnityEngine;

namespace WrldCity.Roads
{
    [CreateAssetMenu(menuName = "WRLD City/Traffic/Vehicle Profile", fileName = "Vehicle Profile")]
    public sealed class RoadVehicleProfile : ScriptableObject
    {
        [SerializeField] private RoadVehicleClass vehicleClass = RoadVehicleClass.Passenger;
        [SerializeField, Min(0.1f)] private float maximumSpeed = 16f;
        [SerializeField, Min(0.1f)] private float acceleration = 6f;
        [SerializeField, Min(0.1f)] private float braking = 12f;
        [SerializeField, Min(0.5f)] private float comfortableDeceleration = 7f;
        [SerializeField, Min(0.1f)] private float turnSpeed = 4f;
        [SerializeField, Min(0.5f)] private float vehicleLength = 4.5f;
        [SerializeField, Min(0.5f)] private float vehicleWidth = 1.8f;
        [SerializeField, Min(0f)] private float minimumFollowingGap = 2f;
        [SerializeField, Min(0.1f)] private float followingHeadwaySeconds = 1.3f;
        [SerializeField, Min(0.1f)] private float lateralAccelerationLimit = 3f;
        [SerializeField] private bool allowLaneChanges = true;

        public RoadVehicleClass VehicleClass => vehicleClass;
        public float MaximumSpeed => maximumSpeed;
        public float Acceleration => acceleration;
        public float Braking => braking;
        public float ComfortableDeceleration => comfortableDeceleration;
        public float TurnSpeed => turnSpeed;
        public float VehicleLength => vehicleLength;
        public float VehicleWidth => vehicleWidth;
        public float MinimumFollowingGap => minimumFollowingGap;
        public float FollowingHeadwaySeconds => followingHeadwaySeconds;
        public float LateralAccelerationLimit => lateralAccelerationLimit;
        public bool AllowLaneChanges => allowLaneChanges;
    }
}
