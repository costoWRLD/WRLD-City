# Wrld City Traffic

Lightweight waypoint traffic for Unity 6. All files are contained in this folder so the system can later be moved into a package.

## Quick start

1. In the Hierarchy choose **GameObject → Wrld City → Traffic Route**.
2. Select the route and click **Open Waypoint Tool**. In the Scene view, hold **N** and click a road surface. The preview line follows your cursor from the last waypoint; each click adds a point to the route. Cyan lines show route order and filled gold lane markers show direction, even while the placement tool is closed. The route Inspector can hide the markers or change their spacing, size, and color. The tool first checks colliders, then readable road meshes, so simple road meshes do not need colliders. Choose the surface layers in the route inspector.
3. Move and rotate individual waypoints as needed so their arrows follow the lane. Add points close together around corners.
4. Set each waypoint's speed limit in metres per second. Add a **Traffic Light** object and assign it to a waypoint at the stop line.
5. Make a car prefab with a Rigidbody, collider, and **Traffic Vehicle** component. Set its vehicle layer in the component's `Vehicle Layers` mask.
6. For legacy waypoint traffic, create a **Traffic Spawner**, keep **Spawn From** set to **Waypoint Route**, assign the route and `TrafficVehicle` prefabs, then tune the interval and vehicle limit. To spawn the road lane graph, set **Spawn From** to **Road Network**, assign the `RoadNetwork` and `RoadGraphVehicle` prefabs, and no `TrafficRoute` is needed. The Road Network inspector can create and preconfigure this spawner for you.
7. On the Traffic Spawner, keep **Reuse Spawned Cars** enabled. **Prewarm Per Car Type** prepares inactive cars before spawning starts; **Maximum Inactive Per Type** caps how many are retained. Lane-graph cars with a destination return to the pool when they arrive. Use **Return Pooled Cars to Spawner** to recycle ambient cars while testing.

## Behavior

Vehicles follow the ordered route, use each waypoint speed limit, slow for vehicles ahead, and stop at red lights. Overtaking checks both sides for nearby vehicles and temporarily steers around the car ahead. Traffic lights cycle green, yellow, red using their configured durations.

## Current boundaries

This first version targets small, low-poly city scenes and uses simple physics sensing. Pooling helps avoid repeated object creation, but does not lower the processing cost of cars that are active at once. Overtaking is a short local avoidance maneuver; use it only on wide, straight roads. Cars on the same route share the same waypoint order; create separate routes for opposing lanes.
