using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace WrldCity.Traffic.Editor
{
    [CustomEditor(typeof(TrafficSpawner))]
    public sealed class TrafficSpawnerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            SerializedProperty mode = serializedObject.FindProperty("spawnMode");
            EditorGUILayout.PropertyField(mode, new GUIContent("Spawn From"));
            if ((TrafficSpawnMode)mode.enumValueIndex == TrafficSpawnMode.RoadNetwork)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("roadNetwork"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("laneGraphVehiclePrefabs"), true);
                EditorGUILayout.HelpBox("Vehicles spawn on generated road lanes and follow the lane graph. No Traffic Route is needed.", MessageType.Info);
            }
            else
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("route"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("vehiclePrefabs"), true);
                EditorGUILayout.HelpBox("Legacy waypoint route spawning. Choose Road Network to spawn vehicles on generated lanes.", MessageType.Info);
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty("spawnInterval"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("maximumVehicles"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("spawnOnStart"));
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Object Pooling", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("useObjectPooling"),
                new GUIContent("Reuse Spawned Cars"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("prewarmPerPrefab"),
                new GUIContent("Prewarm Per Car Type"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("maximumPooledPerPrefab"),
                new GUIContent("Maximum Inactive Per Type"));
            EditorGUILayout.HelpBox("Cars are prepared before spawning and reused after they finish a destination route. Cars with no destination keep driving; use the button below to return them to the pool.", MessageType.Info);
            serializedObject.ApplyModifiedProperties();

            if (!Application.isPlaying) EditorGUILayout.HelpBox("Enter Play mode to spawn a test vehicle.", MessageType.None);
            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                if (GUILayout.Button("Spawn Vehicle Now"))
                {
                    TrafficSpawner spawner = (TrafficSpawner)target;
                    if (spawner.spawnMode == TrafficSpawnMode.RoadNetwork) spawner.SpawnLaneGraphVehicle();
                    else spawner.SpawnVehicle();
                }
                if (GUILayout.Button("Return Pooled Cars to Spawner"))
                    ((TrafficSpawner)target).ReturnActiveVehiclesToPool();
            }
        }
    }

    [CustomEditor(typeof(TrafficRoute))]
    public sealed class TrafficRouteEditor : UnityEditor.Editor
    {
        private SerializedProperty waypointSurfaceLayers;

        private void OnEnable()
        {
            waypointSurfaceLayers = serializedObject.FindProperty("waypointSurfaceLayers");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, "m_Script", "waypoints", "waypointSurfaceLayers");
            EditorGUILayout.PropertyField(waypointSurfaceLayers, new GUIContent("Waypoint Surface Layers"));
            serializedObject.ApplyModifiedProperties();

            TrafficRoute route = (TrafficRoute)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"Route contains {route.Count} waypoints", EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Open Waypoint Tool"))
                    ToolManager.SetActiveTool<RouteWaypointEditorTool>();

                if (GUILayout.Button("Undo Last Point") && route.Count > 0)
                {
                    Undo.RecordObject(route, "Remove Last Traffic Waypoint");
                    Undo.DestroyObjectImmediate(route.GetWaypoint(route.Count - 1).gameObject);
                    route.RebuildFromChildren();
                    EditorUtility.SetDirty(route);
                    EditorSceneManager.MarkSceneDirty(route.gameObject.scene);
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Align Directions"))
                    RouteWaypointEditorTool.AlignWaypointDirections(route);

                if (GUILayout.Button("Rebuild from Children"))
                {
                    Undo.RecordObject(route, "Rebuild Traffic Route");
                    route.RebuildFromChildren();
                    EditorUtility.SetDirty(route);
                    EditorSceneManager.MarkSceneDirty(route.gameObject.scene);
                }
            }

            EditorGUILayout.HelpBox(
                "The route line and direction markers remain visible with the Waypoint Tool closed while Scene view Gizmos are enabled. Hold N in the Waypoint Tool to add a point. Align Directions rotates points to follow the route.",
                MessageType.Info);
        }
    }

    [InitializeOnLoad]
    internal static class TrafficRouteGizmoDrawer
    {
        private static readonly Color RouteLineColor = new Color(0.08f, 0.78f, 1f, 0.9f);

        [DrawGizmo(GizmoType.Selected | GizmoType.NonSelected)]
        private static void DrawRoute(TrafficRoute route, GizmoType gizmoType)
        {
            if (route == null || route.Waypoints == null) return;

            Color oldColor = Handles.color;
            Handles.color = RouteLineColor;
            for (int i = 0; i + 1 < route.Count; i++)
            {
                TrafficWaypoint start = route.GetWaypoint(i);
                TrafficWaypoint end = route.GetWaypoint(i + 1);
                if (start == null || end == null) continue;

                Handles.color = RouteLineColor;
                Handles.DrawAAPolyLine(3f, start.Position, end.Position);
                if (route.ShowDirectionMarkers)
                    DrawDirectionMarkers(route, start.Position, end.Position);
            }
            Handles.color = oldColor;
        }

        private static void DrawDirectionMarkers(TrafficRoute route, Vector3 start, Vector3 end)
        {
            Vector3 segment = end - start;
            float segmentLength = segment.magnitude;
            if (segmentLength < 0.05f) return;

            Vector3 forward = segment / segmentLength;
            Vector3 side = Vector3.Cross(Vector3.up, forward);
            if (side.sqrMagnitude < 0.001f)
                side = Vector3.Cross(Vector3.right, forward);
            side.Normalize();

            int count = Mathf.Max(1, Mathf.RoundToInt(segmentLength / route.DirectionMarkerSpacing));
            float markerLength = Mathf.Min(route.DirectionMarkerLength, segmentLength / (count + 1f) * 0.7f);
            float markerWidth = Mathf.Min(route.DirectionMarkerWidth, markerLength * 0.9f);

            Color oldColor = Handles.color;
            Handles.color = route.DirectionMarkerColor;
            for (int i = 0; i < count; i++)
            {
                float t = (i + 0.5f) / count;
                Vector3 center = Vector3.Lerp(start, end, t) + Vector3.up * route.DirectionMarkerLift;
                float halfLength = markerLength * 0.5f;
                float halfWidth = markerWidth * 0.5f;
                float stemHalfWidth = markerWidth * 0.14f;
                Vector3 tip = center + forward * halfLength;
                Vector3 shoulders = center + forward * (halfLength * 0.12f);
                Vector3 tail = center - forward * halfLength;
                Vector3 headLeft = shoulders + side * halfWidth;
                Vector3 headRight = shoulders - side * halfWidth;
                Vector3 stemLeft = shoulders + side * stemHalfWidth;
                Vector3 stemRight = shoulders - side * stemHalfWidth;
                Vector3 tailLeft = tail + side * stemHalfWidth;
                Vector3 tailRight = tail - side * stemHalfWidth;

                Handles.DrawAAConvexPolygon(tip, headLeft, headRight);
                Handles.DrawAAConvexPolygon(stemLeft, tailLeft, tailRight, stemRight);
            }
            Handles.color = oldColor;
        }
    }

    [EditorTool("Traffic Waypoint Tool", typeof(TrafficRoute))]
    public sealed class RouteWaypointEditorTool : EditorTool
    {
        private bool addKeyHeld;
        private bool surfaceFound;
        private Vector3 cursorPoint;
        private Vector3 cursorNormal;

        public override GUIContent toolbarIcon => new GUIContent("WP", "Place traffic route waypoints");

        public override void OnToolGUI(EditorWindow window)
        {
            if (!(window is SceneView)) return;

            TrafficRoute route = target as TrafficRoute;
            if (route == null) return;

            Event currentEvent = Event.current;
            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            if (currentEvent.type == EventType.Layout)
                HandleUtility.AddDefaultControl(controlId);

            DrawRoute(route);
            HandleInput(route, currentEvent);
            UpdateCursor(route, currentEvent.mousePosition);
            DrawCursorPreview(route);
            DrawSceneInstructions();
        }

        public override void OnWillBeDeactivated()
        {
            addKeyHeld = false;
        }

        private void HandleInput(TrafficRoute route, Event currentEvent)
        {
            if (currentEvent.type == EventType.KeyDown && currentEvent.keyCode == KeyCode.N)
            {
                addKeyHeld = true;
                currentEvent.Use();
                SceneView.RepaintAll();
                return;
            }

            if (currentEvent.type == EventType.KeyUp && currentEvent.keyCode == KeyCode.N)
            {
                addKeyHeld = false;
                currentEvent.Use();
                SceneView.RepaintAll();
                return;
            }

            if (currentEvent.type == EventType.MouseDown && currentEvent.button == 0 && addKeyHeld)
            {
                if (TryPickSurface(currentEvent.mousePosition, route.WaypointSurfaceLayers, out Vector3 point, out _))
                {
                    AddWaypoint(route, point);
                    currentEvent.Use();
                }
                else
                {
                    SceneView.lastActiveSceneView?.ShowNotification(
                        new GUIContent("No surface found. Check the layer mask, or add a collider to unreadable meshes."));
                    currentEvent.Use();
                }
            }

            if (currentEvent.type == EventType.MouseMove)
                SceneView.RepaintAll();
        }

        private static void AddWaypoint(TrafficRoute route, Vector3 position)
        {
            Undo.RecordObject(route, "Add Traffic Waypoint");
            var point = new GameObject($"Waypoint {route.Count + 1}");
            Undo.RegisterCreatedObjectUndo(point, "Add Traffic Waypoint");
            Undo.SetTransformParent(point.transform, route.transform, "Parent Traffic Waypoint");
            point.transform.position = position;

            if (route.Count > 0 && route.GetWaypoint(route.Count - 1) != null)
            {
                Transform previous = route.GetWaypoint(route.Count - 1).transform;
                Vector3 direction = position - previous.position;
                direction.y = 0f;
                point.transform.rotation = direction.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(direction.normalized, Vector3.up)
                    : previous.rotation;
            }
            else
            {
                point.transform.rotation = route.transform.rotation;
            }

            Undo.AddComponent<TrafficWaypoint>(point);
            route.RebuildFromChildren();
            AlignWaypointDirections(route);
            EditorUtility.SetDirty(route);
            EditorSceneManager.MarkSceneDirty(route.gameObject.scene);
            SceneView.RepaintAll();
        }

        private static void DrawRoute(TrafficRoute route)
        {
            Color oldColor = Handles.color;
            Handles.color = new Color(0.08f, 0.78f, 1f, 0.95f);

            for (int i = 0; i < route.Count; i++)
            {
                TrafficWaypoint point = route.GetWaypoint(i);
                if (point == null) continue;

                float size = HandleUtility.GetHandleSize(point.Position) * 0.09f;
                Handles.SphereHandleCap(0, point.Position, Quaternion.identity, size, EventType.Repaint);
                Handles.Label(point.Position + Vector3.up * size * 2f, $"{i + 1}");

                EditorGUI.BeginChangeCheck();
                Vector3 moved = Handles.PositionHandle(point.Position, point.transform.rotation);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(point.transform, "Move Traffic Waypoint");
                    point.transform.position = moved;
                    AlignWaypointDirections(route);
                    EditorUtility.SetDirty(point.transform);
                    EditorSceneManager.MarkSceneDirty(route.gameObject.scene);
                }
            }

            Handles.color = oldColor;
        }

        public static void AlignWaypointDirections(TrafficRoute route)
        {
            if (route.Count < 2) return;

            for (int i = 0; i < route.Count; i++)
            {
                TrafficWaypoint current = route.GetWaypoint(i);
                bool hasNext = i + 1 < route.Count;
                TrafficWaypoint neighbor = route.GetWaypoint(hasNext ? i + 1 : i - 1);
                if (current == null || neighbor == null) continue;

                Vector3 direction = hasNext
                    ? neighbor.Position - current.Position
                    : current.Position - neighbor.Position;
                if (direction.sqrMagnitude < 0.001f) continue;

                Undo.RecordObject(current.transform, "Align Traffic Waypoint Direction");
                current.transform.rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
                EditorUtility.SetDirty(current.transform);
            }

            EditorUtility.SetDirty(route);
            EditorSceneManager.MarkSceneDirty(route.gameObject.scene);
            SceneView.RepaintAll();
        }

        private void UpdateCursor(TrafficRoute route, Vector2 mousePosition)
        {
            surfaceFound = TryPickSurface(mousePosition, route.WaypointSurfaceLayers, out cursorPoint, out cursorNormal);
        }

        private void DrawCursorPreview(TrafficRoute route)
        {
            if (!surfaceFound) return;

            Color oldColor = Handles.color;
            Handles.color = addKeyHeld ? Color.green : new Color(0.25f, 0.9f, 1f, 0.8f);
            float size = HandleUtility.GetHandleSize(cursorPoint) * 0.12f;
            Handles.DrawWireDisc(cursorPoint, cursorNormal, size * 2f);

            if (route.Count > 0 && route.GetWaypoint(route.Count - 1) != null)
                Handles.DrawAAPolyLine(addKeyHeld ? 5f : 3f, route.GetWaypoint(route.Count - 1).Position, cursorPoint);

            Handles.color = oldColor;
        }

        private void DrawSceneInstructions()
        {
            Handles.BeginGUI();
            GUILayout.BeginArea(new Rect(12f, 12f, 340f, 54f), EditorStyles.helpBox);
            GUILayout.Label(addKeyHeld ? "N held — click a road to place a waypoint" : "Hold N and click a road to place a waypoint");
            GUILayout.Label(surfaceFound ? "Road surface detected" : "No surface under cursor (check layers / colliders)", EditorStyles.miniLabel);
            GUILayout.EndArea();
            Handles.EndGUI();
        }

        internal static bool TryPickSurface(Vector2 guiPosition, LayerMask layers, out Vector3 point, out Vector3 normal)
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(guiPosition);
            if (Physics.Raycast(ray, out RaycastHit physicsHit, 10000f, layers, QueryTriggerInteraction.Ignore))
            {
                point = physicsHit.point;
                normal = physicsHit.normal;
                return true;
            }

            return TryPickMesh(ray, layers, out point, out normal);
        }

        private static bool TryPickMesh(Ray worldRay, LayerMask layers, out Vector3 point, out Vector3 normal)
        {
            float nearestDistance = float.PositiveInfinity;
            point = default;
            normal = Vector3.up;

            MeshFilter[] meshFilters = RoadMeshCache.MeshFilters;
            foreach (MeshFilter filter in meshFilters)
            {
                if (filter == null || !filter.gameObject.activeInHierarchy ||
                    (layers.value & (1 << filter.gameObject.layer)) == 0) continue;

                MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
                Mesh mesh = filter.sharedMesh;
                if (renderer == null || !renderer.enabled || mesh == null || !mesh.isReadable) continue;
                if (!renderer.bounds.IntersectRay(worldRay)) continue;

                Matrix4x4 localToWorld = filter.transform.localToWorldMatrix;
                Matrix4x4 worldToLocal = filter.transform.worldToLocalMatrix;
                Ray localRay = new Ray(worldToLocal.MultiplyPoint3x4(worldRay.origin), worldToLocal.MultiplyVector(worldRay.direction));
                if (!RoadMeshCache.TryGetGeometry(mesh, out Vector3[] vertices, out int[] triangles)) continue;

                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    Vector3 a = vertices[triangles[i]];
                    Vector3 b = vertices[triangles[i + 1]];
                    Vector3 c = vertices[triangles[i + 2]];
                    if (!RayIntersectsTriangle(localRay, a, b, c, out float distance) || distance < 0f) continue;

                    Vector3 candidate = worldRay.GetPoint(distance);
                    float worldDistance = Vector3.Distance(worldRay.origin, candidate);
                    if (worldDistance >= nearestDistance) continue;

                    nearestDistance = worldDistance;
                    point = candidate;
                    Vector3 localNormal = Vector3.Cross(b - a, c - a).normalized;
                    normal = filter.transform.localToWorldMatrix.inverse.transpose.MultiplyVector(localNormal).normalized;
                }
            }

            return !float.IsPositiveInfinity(nearestDistance);
        }

        private static bool RayIntersectsTriangle(Ray ray, Vector3 a, Vector3 b, Vector3 c, out float distance)
        {
            const float epsilon = 0.000001f;
            Vector3 edge1 = b - a;
            Vector3 edge2 = c - a;
            Vector3 p = Vector3.Cross(ray.direction, edge2);
            float determinant = Vector3.Dot(edge1, p);

            if (Mathf.Abs(determinant) < epsilon)
            {
                distance = 0f;
                return false;
            }

            float inverseDeterminant = 1f / determinant;
            Vector3 fromA = ray.origin - a;
            float u = Vector3.Dot(fromA, p) * inverseDeterminant;
            if (u < 0f || u > 1f)
            {
                distance = 0f;
                return false;
            }

            Vector3 q = Vector3.Cross(fromA, edge1);
            float v = Vector3.Dot(ray.direction, q) * inverseDeterminant;
            if (v < 0f || u + v > 1f)
            {
                distance = 0f;
                return false;
            }

            distance = Vector3.Dot(edge2, q) * inverseDeterminant;
            return distance >= 0f;
        }
    }

    [InitializeOnLoad]
    internal static class RoadMeshCache
    {
        private static MeshFilter[] meshFilters;
        private static readonly System.Collections.Generic.Dictionary<Mesh, (Vector3[] vertices, int[] triangles)> Geometry =
            new System.Collections.Generic.Dictionary<Mesh, (Vector3[], int[])>();

        public static MeshFilter[] MeshFilters
        {
            get
            {
                if (meshFilters == null)
                    meshFilters = Object.FindObjectsByType<MeshFilter>();
                return meshFilters;
            }
        }

        static RoadMeshCache()
        {
            EditorApplication.hierarchyChanged += InvalidateFilters;
            EditorApplication.projectChanged += Geometry.Clear;
        }

        public static bool TryGetGeometry(Mesh mesh, out Vector3[] vertices, out int[] triangles)
        {
            if (Geometry.TryGetValue(mesh, out var data))
            {
                vertices = data.vertices;
                triangles = data.triangles;
                return true;
            }

            if (!mesh.isReadable)
            {
                vertices = null;
                triangles = null;
                return false;
            }

            vertices = mesh.vertices;
            triangles = mesh.triangles;
            Geometry.Add(mesh, (vertices, triangles));
            return true;
        }

        private static void InvalidateFilters()
        {
            meshFilters = null;
        }
    }

    public static class TrafficMenuItems
    {
        [MenuItem("GameObject/Wrld City/Traffic Route", false, 10)]
        private static void CreateRoute()
        {
            var routeObject = new GameObject("Traffic Route");
            Undo.RegisterCreatedObjectUndo(routeObject, "Create Traffic Route");
            routeObject.AddComponent<TrafficRoute>();
            Selection.activeGameObject = routeObject;
        }

        [MenuItem("GameObject/Wrld City/Traffic Spawner", false, 11)]
        private static void CreateSpawner()
        {
            var spawner = new GameObject("Traffic Spawner");
            Undo.RegisterCreatedObjectUndo(spawner, "Create Traffic Spawner");
            spawner.AddComponent<TrafficSpawner>();
            Selection.activeGameObject = spawner;
        }

        [MenuItem("GameObject/Wrld City/Traffic Light", false, 12)]
        private static void CreateLight()
        {
            var light = new GameObject("Traffic Light");
            Undo.RegisterCreatedObjectUndo(light, "Create Traffic Light");
            light.AddComponent<TrafficLightController>();
            Selection.activeGameObject = light;
        }
    }
}
