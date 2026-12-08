using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using WrldCity.Roads;

namespace WrldCity.Traffic
{
    public enum TrafficSpawnMode
    {
        WaypointRoute,
        RoadNetwork
    }

    [DisallowMultipleComponent]
    public sealed class TrafficSpawner : MonoBehaviour
    {
        public TrafficSpawnMode spawnMode;
        public TrafficRoute route;
        public TrafficVehicle[] vehiclePrefabs;
        public RoadNetwork roadNetwork;
        public RoadGraphVehicle[] laneGraphVehiclePrefabs;
        [Min(0.1f)] public float spawnInterval = 4f;
        public int maximumVehicles = 12;
        public bool spawnOnStart = true;
        [SerializeField] private bool useObjectPooling = true;
        [SerializeField, Min(0)] private int prewarmPerPrefab = 4;
        [SerializeField, Min(0)] private int maximumPooledPerPrefab = 32;

        private TrafficVehiclePool vehiclePool;

        private IEnumerator Start()
        {
            if (useObjectPooling && prewarmPerPrefab > 0)
            {
                Component[] prefabs = spawnMode == TrafficSpawnMode.RoadNetwork
                    ? laneGraphVehiclePrefabs : vehiclePrefabs;
                yield return GetPool().Prewarm(prefabs, prewarmPerPrefab);
            }
            if (!spawnOnStart) yield break;
            while (enabled)
            {
                if (spawnMode == TrafficSpawnMode.RoadNetwork) SpawnLaneGraphVehicle();
                else SpawnVehicle();
                yield return new WaitForSeconds(spawnInterval);
            }
        }

        public TrafficVehicle SpawnVehicle()
        {
            if (route == null || route.Count == 0 || vehiclePrefabs == null || vehiclePrefabs.Length == 0) return null;
            if (TrafficVehicle.ActiveCount >= maximumVehicles) return null;

            TrafficWaypoint start = route.GetWaypoint(0);
            if (start == null) return null;
            TrafficVehicle prefab = vehiclePrefabs[Random.Range(0, vehiclePrefabs.Length)];
            if (prefab == null) return null;

            TrafficVehicle vehicle = useObjectPooling
                ? GetPool().Acquire(prefab, start.Position, start.transform.rotation)
                : Instantiate(prefab, start.Position, start.transform.rotation);
            vehicle.SetRoute(route);
            return vehicle;
        }

        public RoadGraphVehicle SpawnLaneGraphVehicle()
        {
            if (roadNetwork == null || laneGraphVehiclePrefabs == null || laneGraphVehiclePrefabs.Length == 0) return null;
            if (RoadGraphVehicle.CountActiveOnNetwork(roadNetwork) >= maximumVehicles) return null;
            RoadGraphVehicle prefab = laneGraphVehiclePrefabs[Random.Range(0, laneGraphVehiclePrefabs.Length)];
            if (prefab == null) return null;
            if (!RoadLaneSpawner.TryFindSpawnPoint(roadNetwork, 6f, 12f, prefab.VehicleClass,
                    out RoadLane lane, out int waypointIndex)) return null;

            Vector3 position = lane.GetWorldPosition(waypointIndex);
            Quaternion rotation = Quaternion.LookRotation(RoadGraphVehicle.GetPlanarForward(lane, waypointIndex), Vector3.up);
            RoadGraphVehicle vehicle = useObjectPooling
                ? GetPool().Acquire(prefab, position, rotation)
                : Instantiate(prefab, position, rotation);
            vehicle.SetLane(lane, waypointIndex, true);
            return vehicle;
        }

        public void ReturnActiveVehiclesToPool() => vehiclePool?.ReturnAllActive();

        private TrafficVehiclePool GetPool()
        {
            if (vehiclePool == null) vehiclePool = GetComponent<TrafficVehiclePool>();
            if (vehiclePool == null) vehiclePool = gameObject.AddComponent<TrafficVehiclePool>();
            vehiclePool.SetMaximumInactivePerPrefab(maximumPooledPerPrefab);
            return vehiclePool;
        }
    }

    [DisallowMultipleComponent]
    public sealed class TrafficVehiclePool : MonoBehaviour
    {
        [SerializeField, Min(0)] private int maximumInactivePerPrefab = 32;

        private readonly Dictionary<Component, Stack<Component>> available = new Dictionary<Component, Stack<Component>>();
        private readonly Dictionary<Component, Component> prefabForInstance = new Dictionary<Component, Component>();
        private readonly Dictionary<Component, Vector3> scaleForInstance = new Dictionary<Component, Vector3>();
        private readonly HashSet<Component> activeInstances = new HashSet<Component>();
        private Transform poolRoot;

        public void SetMaximumInactivePerPrefab(int value) => maximumInactivePerPrefab = Mathf.Max(0, value);

        private void Awake()
        {
            Transform existing = transform.Find("Inactive Traffic Vehicles");
            if (existing != null)
            {
                poolRoot = existing;
                return;
            }

            var root = new GameObject("Inactive Traffic Vehicles");
            poolRoot = root.transform;
            poolRoot.SetParent(transform, false);
        }

        public T Acquire<T>(T prefab, Vector3 position, Quaternion rotation) where T : Component
        {
            if (prefab == null) return null;
            if (!available.TryGetValue(prefab, out Stack<Component> stack))
            {
                stack = new Stack<Component>();
                available.Add(prefab, stack);
            }

            T vehicle = stack.Count > 0 ? stack.Pop() as T : null;
            if (vehicle == null)
            {
                vehicle = Instantiate(prefab, position, rotation);
                prefabForInstance[vehicle] = prefab;
                scaleForInstance[vehicle] = vehicle.transform.localScale;
                vehicle.transform.SetParent(null, true);
            }
            else
            {
                vehicle.transform.SetParent(null, true);
                vehicle.transform.SetPositionAndRotation(position, rotation);
                vehicle.transform.localScale = scaleForInstance[vehicle];
            }

            if (vehicle is RoadGraphVehicle graphVehicle) graphVehicle.BindPool(this);
            if (vehicle is TrafficVehicle legacyVehicle) legacyVehicle.BindPool(this);
            activeInstances.Add(vehicle);
            vehicle.gameObject.SetActive(true);
            return vehicle;
        }

        public bool ReturnToPool(Component vehicle)
        {
            if (vehicle == null || !activeInstances.Remove(vehicle) ||
                !prefabForInstance.TryGetValue(vehicle, out Component prefab)) return false;
            if (vehicle is RoadGraphVehicle graphVehicle) graphVehicle.ResetForPool();
            if (vehicle is TrafficVehicle legacyVehicle) legacyVehicle.ResetForPool();

            vehicle.gameObject.SetActive(false);
            vehicle.transform.SetParent(poolRoot, false);
            vehicle.transform.localPosition = Vector3.zero;
            vehicle.transform.localRotation = Quaternion.identity;
            vehicle.transform.localScale = scaleForInstance[vehicle];

            if (!available.TryGetValue(prefab, out Stack<Component> stack))
            {
                stack = new Stack<Component>();
                available.Add(prefab, stack);
            }

            if (stack.Count >= maximumInactivePerPrefab)
            {
                prefabForInstance.Remove(vehicle);
                scaleForInstance.Remove(vehicle);
                Destroy(vehicle.gameObject);
                return true;
            }

            stack.Push(vehicle);
            return true;
        }

        public void ReturnAllActive()
        {
            var active = new List<Component>(activeInstances);
            foreach (Component vehicle in active) ReturnToPool(vehicle);
        }

        public IEnumerator Prewarm(Component[] prefabs, int countPerPrefab)
        {
            countPerPrefab = Mathf.Min(countPerPrefab, maximumInactivePerPrefab);
            if (prefabs == null || countPerPrefab <= 0) yield break;
            foreach (Component prefab in prefabs)
            {
                if (prefab == null) continue;
                for (int i = 0; i < countPerPrefab; i++)
                {
                    Component vehicle = Acquire(prefab, poolRoot.position, poolRoot.rotation);
                    if (vehicle != null) ReturnToPool(vehicle);
                    yield return null;
                }
            }
        }
    }
}
