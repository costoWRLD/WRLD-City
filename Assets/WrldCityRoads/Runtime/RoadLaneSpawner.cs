using System.Collections;
using UnityEngine;
using WrldCity.Traffic;

namespace WrldCity.Roads
{
    [DisallowMultipleComponent]
    public sealed class RoadLaneSpawner : MonoBehaviour
    {
        [SerializeField] private RoadNetwork network;
        [SerializeField] private RoadGraphVehicle[] vehiclePrefabs;
        [SerializeField, Min(0.1f)] private float spawnInterval = 4f;
        [SerializeField, Min(1)] private int maximumVehicles = 20;
        [SerializeField] private bool spawnOnStart = true;
        [SerializeField] private bool useObjectPooling = true;
        [SerializeField, Min(0)] private int prewarmPerPrefab = 4;
        [SerializeField, Min(0)] private int maximumPooledPerPrefab = 32;

        private TrafficVehiclePool vehiclePool;

        private IEnumerator Start()
        {
            if (useObjectPooling && prewarmPerPrefab > 0)
                yield return GetPool().Prewarm(vehiclePrefabs, prewarmPerPrefab);
            if (!spawnOnStart) yield break;
            while (enabled)
            {
                SpawnVehicle();
                yield return new WaitForSeconds(spawnInterval);
            }
        }

        public RoadGraphVehicle SpawnVehicle()
        {
            if (network == null || vehiclePrefabs == null || vehiclePrefabs.Length == 0) return null;
            if (RoadGraphVehicle.CountActiveOnNetwork(network) >= maximumVehicles) return null;
            RoadGraphVehicle prefab = vehiclePrefabs[Random.Range(0, vehiclePrefabs.Length)];
            if (prefab == null) return null;
            if (!TryFindSpawnPoint(network, 6f, 12f, prefab.VehicleClass,
                    out RoadLane lane, out int waypointIndex)) return null;

            Vector3 position = lane.GetWorldPosition(waypointIndex);
            Quaternion rotation = Quaternion.LookRotation(RoadGraphVehicle.GetPlanarForward(lane, waypointIndex), Vector3.up);
            RoadGraphVehicle vehicle = useObjectPooling
                ? GetPool().Acquire(prefab, position, rotation)
                : Instantiate(prefab, position, rotation);
            vehicle.SetLane(lane, waypointIndex, true);
            return vehicle;
        }

        private TrafficVehiclePool GetPool()
        {
            if (vehiclePool == null) vehiclePool = GetComponent<TrafficVehiclePool>();
            if (vehiclePool == null) vehiclePool = gameObject.AddComponent<TrafficVehiclePool>();
            vehiclePool.SetMaximumInactivePerPrefab(maximumPooledPerPrefab);
            return vehiclePool;
        }

        public static bool TryFindSpawnPoint(RoadNetwork network, float minimumVehicleGap, float junctionClearance,
            RoadVehicleClass vehicleClass, out RoadLane selectedLane, out int selectedWaypoint)
        {
            selectedLane = null;
            selectedWaypoint = 0;
            if (network == null) return false;
            RoadLane[] lanes = network.GetLanes();
            if (lanes.Length == 0) return false;
            RoadLaneConnection[] connections = network.GetConnections();

            for (int attempt = 0; attempt < 40; attempt++)
            {
                RoadLane lane = lanes[Random.Range(0, lanes.Length)];
                if (lane == null || !lane.IsActive || lane.Waypoints.Count < 2 || !lane.AllowsVehicle(vehicleClass)) continue;
                int waypointIndex = Random.Range(0, lane.Waypoints.Count);
                Vector3 position = lane.GetWorldPosition(waypointIndex);
                bool nearJunction = false;
                foreach (RoadLaneConnection connection in connections)
                {
                    if (connection == null) continue;
                    if (connection.FromLane == lane &&
                        Vector3.Distance(position, lane.GetWorldPosition(connection.FromWaypointIndex)) < junctionClearance)
                    {
                        nearJunction = true;
                        break;
                    }
                    if (connection.ToLane == lane &&
                        Vector3.Distance(position, lane.GetWorldPosition(connection.ToWaypointIndex)) < junctionClearance)
                    {
                        nearJunction = true;
                        break;
                    }
                }
                if (nearJunction || !RoadGraphVehicle.IsSpawnPositionClear(position, network, minimumVehicleGap)) continue;
                selectedLane = lane;
                selectedWaypoint = waypointIndex;
                return true;
            }
            return false;
        }
    }
}
