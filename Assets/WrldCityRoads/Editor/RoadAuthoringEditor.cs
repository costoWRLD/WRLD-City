using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEngine;
using WrldCity.Traffic;
using WrldCity.Traffic.Editor;

namespace WrldCity.Roads.Editor
{
    [InitializeOnLoad]
    internal static class RoadJunctionModeMigration
    {
        static RoadJunctionModeMigration()
        {
            EditorApplication.delayCall += MigrateLoadedJunctions;
        }

        private static void MigrateLoadedJunctions()
        {
            foreach (RoadJunction junction in Object.FindObjectsByType<RoadJunction>())
            {
                if (junction == null || junction.ControlModeConfigured ||
                    junction.GetComponent<RoadJunctionController>() == null) continue;
                junction.EnsureControllerModeDefault();
                EditorSceneManager.MarkSceneDirty(junction.gameObject.scene);
            }
        }
    }

    [CustomEditor(typeof(RoadNetwork))]
    public sealed class RoadNetworkEditor : UnityEditor.Editor
    {
        private RoadLane routeStart;
        private RoadLane routeDestination;
        private RoadVehicleClass routeVehicleClass = RoadVehicleClass.Passenger;
        private RoadRoutePlan inspectedRoute;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            RoadNetwork network = (RoadNetwork)target;
            EditorGUILayout.Space();
            DrawRouteCheck(network);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Create Road Segment")) CreateSegment(network);
                if (GUILayout.Button("Create Junction")) CreateJunction(network);
            }

            if (GUILayout.Button("Create Lane Graph Spawner"))
            {
                var spawnerObject = new GameObject("Lane Graph Traffic Spawner");
                Undo.RegisterCreatedObjectUndo(spawnerObject, "Create Lane Graph Spawner");
                Undo.SetTransformParent(spawnerObject.transform, network.transform, "Parent Traffic Spawner");
                TrafficSpawner spawner = Undo.AddComponent<TrafficSpawner>(spawnerObject);
                spawner.spawnMode = TrafficSpawnMode.RoadNetwork;
                spawner.roadNetwork = network;
                EditorUtility.SetDirty(spawner);
                Selection.activeGameObject = spawnerObject;
            }

            if (network.GetComponent<RoadSignalCoordinator>() == null &&
                GUILayout.Button("Add City Signal Coordinator"))
            {
                Undo.AddComponent<RoadSignalCoordinator>(network.gameObject);
                EditorSceneManager.MarkSceneDirty(network.gameObject.scene);
            }

            if (GUILayout.Button("Regenerate All Segment Lanes"))
            {
                foreach (RoadSegment segment in network.GetSegments())
                    if (segment != null) segment.RebuildLanes();
                EditorSceneManager.MarkSceneDirty(network.gameObject.scene);
                SceneView.RepaintAll();
            }

            if (GUILayout.Button("Validate Lane Graph"))
            {
                List<string> issues = network.ValidateNetwork();
                if (issues.Count == 0)
                    EditorUtility.DisplayDialog("Road Network", "No graph errors found.", "OK");
                else
                    EditorUtility.DisplayDialog("Road Network", string.Join("\n\n", issues), "OK");
            }
        }

        private void DrawRouteCheck(RoadNetwork network)
        {
            EditorGUILayout.LabelField("Route Planner Check", EditorStyles.boldLabel);
            routeStart = (RoadLane)EditorGUILayout.ObjectField("Start lane", routeStart, typeof(RoadLane), true);
            routeDestination = (RoadLane)EditorGUILayout.ObjectField("Destination lane", routeDestination, typeof(RoadLane), true);
            routeVehicleClass = (RoadVehicleClass)EditorGUILayout.EnumPopup("Vehicle class", routeVehicleClass);
            if (GUILayout.Button("Calculate Route"))
                inspectedRoute = network.PlanRoute(routeStart, routeDestination, routeVehicleClass);
            if (inspectedRoute == null) return;
            if (!inspectedRoute.IsReachable)
            {
                EditorGUILayout.HelpBox(inspectedRoute.FailureReason ?? "No legal path was found.", MessageType.Warning);
                return;
            }

            EditorGUILayout.HelpBox($"Route found: {inspectedRoute.Lanes.Count} lanes, " +
                $"{inspectedRoute.Movements.Count} junction movements, estimated {inspectedRoute.TotalCost:0.0} seconds.",
                MessageType.Info);
            for (int i = 0; i < inspectedRoute.Lanes.Count; i++)
            {
                RoadLane lane = inspectedRoute.Lanes[i];
                EditorGUILayout.LabelField(i == 0 ? "Start" : $"Lane {i + 1}", lane != null ? lane.name : "<missing>");
                if (i < inspectedRoute.Movements.Count)
                {
                    RoadLaneConnection movement = inspectedRoute.Movements[i];
                    EditorGUI.indentLevel++;
                    EditorGUILayout.LabelField("Then move", movement != null ? movement.name : "<missing movement>");
                    EditorGUI.indentLevel--;
                }
            }
        }

        private static void CreateSegment(RoadNetwork network)
        {
            var segmentObject = new GameObject($"Road Segment {network.GetSegments().Length + 1:00}");
            Undo.RegisterCreatedObjectUndo(segmentObject, "Create Road Segment");
            Undo.SetTransformParent(segmentObject.transform, network.transform, "Parent Road Segment");
            segmentObject.transform.localPosition = Vector3.zero;
            segmentObject.AddComponent<RoadSegment>();
            Selection.activeGameObject = segmentObject;
            EditorToolActivation.ActivateAfterSelection<RoadSegmentTool>(segmentObject);
        }

        private static void CreateJunction(RoadNetwork network)
        {
            var junctionObject = new GameObject($"Road Junction {network.GetJunctions().Length + 1:00}");
            Undo.RegisterCreatedObjectUndo(junctionObject, "Create Road Junction");
            Undo.SetTransformParent(junctionObject.transform, network.transform, "Parent Road Junction");
            junctionObject.transform.localPosition = Vector3.zero;
            junctionObject.AddComponent<RoadJunction>();
            Selection.activeGameObject = junctionObject;
        }
    }

    internal static class EditorToolActivation
    {
        internal static void ActivateAfterSelection<TTool>(GameObject selectedObject) where TTool : EditorTool
        {
            EditorApplication.delayCall += () =>
            {
                if (selectedObject == null) return;
                Selection.activeGameObject = selectedObject;
                ToolManager.SetActiveTool<TTool>();
                SceneView.lastActiveSceneView?.Repaint();
            };
        }
    }

    public static class RoadAuthoringMenu
    {
        [MenuItem("GameObject/Wrld City/Road Network", false, 20)]
        private static void CreateRoadNetwork()
        {
            var networkObject = new GameObject("Road Network");
            Undo.RegisterCreatedObjectUndo(networkObject, "Create Road Network");
            networkObject.AddComponent<RoadNetwork>();
            Selection.activeGameObject = networkObject;
        }

        [MenuItem("GameObject/Wrld City/Mark Selected as Junction", false, 21)]
        private static void AddJunctionToSelection()
        {
            if (Selection.activeGameObject == null) return;
            if (Selection.activeGameObject.GetComponent<RoadJunction>() != null) return;
            Undo.AddComponent<RoadJunction>(Selection.activeGameObject);
        }

        [MenuItem("GameObject/Wrld City/Mark Selected as Junction", true)]
        private static bool CanAddJunctionToSelection() =>
            Selection.activeGameObject != null && Selection.activeGameObject.GetComponent<RoadJunction>() == null;
    }

    [CustomEditor(typeof(RoadSegment))]
    public sealed class RoadSegmentEditor : UnityEditor.Editor
    {
        private SerializedProperty centerlineKnots;

        private void OnEnable()
        {
            centerlineKnots = serializedObject.FindProperty("centerlineKnots");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, "m_Script", "centerlineKnots");
            EditorGUILayout.PropertyField(centerlineKnots, new GUIContent("Centerline Knots"), true);
            serializedObject.ApplyModifiedProperties();

            RoadSegment segment = (RoadSegment)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"Spline length: {segment.ApproximateLength():0.0} m", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"Generated lanes: {segment.GetLanes().Length}");
            if (segment.LaneDataIsStale)
                EditorGUILayout.HelpBox("Lane data is out of date. Regenerate lanes after changing the spline or lane settings.", MessageType.Warning);
            if (segment.SurfaceIsStale)
                EditorGUILayout.HelpBox("Generated surface mesh is out of date.", MessageType.Warning);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Edit Centerline"))
                    EditorToolActivation.ActivateAfterSelection<RoadSegmentTool>(segment.gameObject);
                if (GUILayout.Button("Generate Lanes"))
                    RebuildLanes(segment);
            }

            if (GUILayout.Button("Refresh Generated Lane Names"))
            {
                foreach (RoadLane lane in segment.GetLanes())
                {
                    if (lane == null) continue;
                    Undo.RecordObject(lane.gameObject, "Refresh Generated Lane Name");
                    lane.RefreshDisplayName();
                    EditorUtility.SetDirty(lane.gameObject);
                }
                EditorSceneManager.MarkSceneDirty(segment.gameObject.scene);
                SceneView.RepaintAll();
            }
            EditorGUILayout.HelpBox("Lane names include this road segment, travel direction, and lane number. Refresh names after renaming the road segment.", MessageType.None);

            if (GUILayout.Button("Remove Last Centerline Point"))
            {
                Undo.RecordObject(segment, "Remove Centerline Point");
                segment.RemoveLastCenterlineKnot();
                segment.RebuildLanes();
                EditorUtility.SetDirty(segment);
                EditorSceneManager.MarkSceneDirty(segment.gameObject.scene);
                SceneView.RepaintAll();
            }

            if (GUILayout.Button("Generate Road Surface Mesh"))
                RebuildSurface(segment);

            EditorGUILayout.HelpBox(
                "The centerline is a smooth centripetal spline. Hold N and click to append a point; hold I and click near the spline to insert one; drag knot handles to shape the road; press Backspace to remove the last point. Lane paths regenerate as you edit.",
                MessageType.Info);
        }

        private static void RebuildLanes(RoadSegment segment)
        {
            if (segment.CenterlineKnots.Count < 2)
            {
                EditorUtility.DisplayDialog("Generate Lanes", "Add at least two centerline knots first.", "OK");
                return;
            }

            segment.RebuildLanes();
            EditorSceneManager.MarkSceneDirty(segment.gameObject.scene);
            SceneView.RepaintAll();
        }

        private static void RebuildSurface(RoadSegment segment)
        {
            if (segment.RoadSurfaceMaterial == null)
            {
                Material defaultMaterial = GetOrCreateDefaultRoadMaterial();
                if (defaultMaterial == null)
                {
                    EditorUtility.DisplayDialog("Generate Road Surface", "No compatible road shader was found. Assign a road material in the Inspector.", "OK");
                    return;
                }
                segment.SetRoadSurfaceMaterial(defaultMaterial);
            }

            Mesh mesh = segment.BuildSurfaceMesh();
            if (mesh == null)
            {
                EditorUtility.DisplayDialog("Generate Road Surface", "Add at least two centerline knots first.", "OK");
                return;
            }

            const string folder = "Assets/WrldCityRoads/Generated";
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder("Assets/WrldCityRoads", "Generated");

            string id = string.IsNullOrEmpty(segment.SurfaceAssetId)
                ? System.Guid.NewGuid().ToString("N")
                : segment.SurfaceAssetId;
            string assetPath = $"{folder}/RoadSurface_{id}.asset";
            Mesh existing = segment.GeneratedSurfaceMesh;

            if (existing != null && AssetDatabase.Contains(existing))
            {
                EditorUtility.CopySerialized(mesh, existing);
                DestroyImmediate(mesh);
                mesh = existing;
            }
            else
            {
                if (AssetDatabase.LoadAssetAtPath<Mesh>(assetPath) != null)
                {
                    id = System.Guid.NewGuid().ToString("N");
                    assetPath = $"{folder}/RoadSurface_{id}.asset";
                }
                AssetDatabase.CreateAsset(mesh, assetPath);
            }

            Undo.RecordObject(segment, "Generate Road Surface");
            segment.SetGeneratedSurface(mesh, id);
            EditorUtility.SetDirty(segment);
            EditorSceneManager.MarkSceneDirty(segment.gameObject.scene);
            AssetDatabase.SaveAssets();
            SceneView.RepaintAll();
        }

        private static Material GetOrCreateDefaultRoadMaterial()
        {
            const string folder = "Assets/WrldCityRoads/Generated";
            const string path = folder + "/Default Asphalt.mat";
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) return null;

            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder("Assets/WrldCityRoads", "Generated");

            var material = new Material(shader)
            {
                name = "Default Asphalt",
                color = new Color(0.19f, 0.2f, 0.21f, 1f)
            };
            AssetDatabase.CreateAsset(material, path);
            return material;
        }
    }

    [EditorTool("Road Centerline Tool", typeof(RoadSegment))]
    public sealed class RoadSegmentTool : EditorTool
    {
        private bool addKeyHeld;
        private bool insertKeyHeld;
        private bool surfaceFound;
        private Vector3 cursorPosition;

        public override GUIContent toolbarIcon => new GUIContent("Road", "Edit a road centerline spline");

        public override void OnToolGUI(EditorWindow window)
        {
            if (!(window is SceneView)) return;
            RoadSegment segment = target as RoadSegment;
            if (segment == null) return;

            Event currentEvent = Event.current;
            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            if (currentEvent.type == EventType.Layout)
                HandleUtility.AddDefaultControl(controlId);

            DrawSplineAndHandles(segment);
            HandleInput(segment, currentEvent);
            UpdateCursor(segment, currentEvent.mousePosition);
            DrawPlacementPreview(segment);
            DrawInstructions(segment);
        }

        public override void OnWillBeDeactivated()
        {
            addKeyHeld = false;
            insertKeyHeld = false;
        }

        private static float FindClosestSplineParameter(RoadSegment segment, Vector3 localPoint)
        {
            const int samples = 256;
            float bestT = 0f;
            float bestDistance = float.PositiveInfinity;
            for (int i = 0; i <= samples; i++)
            {
                float t = i / (float)samples;
                float distance = (segment.EvaluateCenterline(t) - localPoint).sqrMagnitude;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                bestT = t;
            }
            return bestT;
        }

        private void HandleInput(RoadSegment segment, Event currentEvent)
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

            if (currentEvent.type == EventType.KeyDown && currentEvent.keyCode == KeyCode.I)
            {
                insertKeyHeld = true;
                currentEvent.Use();
                SceneView.RepaintAll();
                return;
            }

            if (currentEvent.type == EventType.KeyUp && currentEvent.keyCode == KeyCode.I)
            {
                insertKeyHeld = false;
                currentEvent.Use();
                SceneView.RepaintAll();
                return;
            }

            if (currentEvent.type == EventType.KeyDown && currentEvent.keyCode == KeyCode.Backspace)
            {
                if (segment.CenterlineKnots.Count > 0)
                {
                    Undo.RecordObject(segment, "Remove Centerline Point");
                    segment.RemoveLastCenterlineKnot();
                    segment.RebuildLanes();
                    EditorUtility.SetDirty(segment);
                    EditorSceneManager.MarkSceneDirty(segment.gameObject.scene);
                    SceneView.RepaintAll();
                }
                currentEvent.Use();
                return;
            }

            if (currentEvent.type == EventType.MouseDown && currentEvent.button == 0 && addKeyHeld)
            {
                RoadNetwork network = segment.GetComponentInParent<RoadNetwork>();
                LayerMask layers = network != null ? network.SurfaceLayers : ~0;
                if (RouteWaypointEditorTool.TryPickSurface(currentEvent.mousePosition, layers,
                        out Vector3 point, out _))
                {
                    Undo.RecordObject(segment, insertKeyHeld ? "Insert Road Centerline Knot" : "Add Road Centerline Knot");
                    if (insertKeyHeld && segment.CenterlineKnots.Count >= 2)
                    {
                        Vector3 localPoint = segment.transform.InverseTransformPoint(point);
                        float splineT = FindClosestSplineParameter(segment, localPoint);
                        int insertIndex = Mathf.Clamp(Mathf.FloorToInt(splineT * (segment.CenterlineKnots.Count - 1)) + 1,
                            1, segment.CenterlineKnots.Count - 1);
                        segment.InsertCenterlineKnot(insertIndex, segment.EvaluateCenterline(splineT));
                    }
                    else
                    {
                        segment.AddCenterlineKnot(segment.transform.InverseTransformPoint(point));
                    }
                    EditorUtility.SetDirty(segment);
                    if (segment.CenterlineKnots.Count >= 2) segment.RebuildLanes();
                    EditorSceneManager.MarkSceneDirty(segment.gameObject.scene);
                    currentEvent.Use();
                    SceneView.RepaintAll();
                }
                else
                {
                    SceneView.lastActiveSceneView?.ShowNotification(new GUIContent(
                        "No road surface found. Check surface layers or mesh collider/readability."));
                    currentEvent.Use();
                }
            }

            if (currentEvent.type == EventType.MouseMove)
                SceneView.RepaintAll();
        }

        private static void DrawSplineAndHandles(RoadSegment segment)
        {
            Color previousColor = Handles.color;
            if (segment.CenterlineKnots.Count > 1)
            {
                const int samplesPerKnot = 24;
                int sampleCount = (segment.CenterlineKnots.Count - 1) * samplesPerKnot + 1;
                var splinePoints = new Vector3[sampleCount];
                for (int i = 0; i < sampleCount; i++)
                {
                    float t = i / (float)(sampleCount - 1);
                    splinePoints[i] = segment.transform.TransformPoint(segment.EvaluateCenterline(t));
                }
                Handles.color = new Color(0.1f, 0.8f, 1f, 1f);
                Handles.DrawAAPolyLine(4f, splinePoints);

                foreach (RoadLane lane in segment.GetLanes())
                    DrawLane(lane);
            }

            for (int i = 0; i < segment.CenterlineKnots.Count; i++)
            {
                Vector3 worldPosition = segment.transform.TransformPoint(segment.CenterlineKnots[i]);
                EditorGUI.BeginChangeCheck();
                Vector3 moved = Handles.PositionHandle(worldPosition, Quaternion.identity);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(segment, "Move Road Centerline Knot");
                    segment.SetCenterlineKnot(i, segment.transform.InverseTransformPoint(moved));
                    EditorUtility.SetDirty(segment);
                    if (segment.CenterlineKnots.Count >= 2) segment.RebuildLanes();
                    EditorSceneManager.MarkSceneDirty(segment.gameObject.scene);
                }
                Handles.Label(worldPosition + Vector3.up * HandleUtility.GetHandleSize(worldPosition) * 0.15f,
                    $"Knot {i + 1}");
            }

            Handles.color = previousColor;
        }

        internal static void DrawLane(RoadLane lane)
        {
            if (lane == null || !lane.IsActive || lane.Waypoints.Count < 2) return;
            Handles.color = lane.Direction == RoadLaneDirection.AlongCenterline
                ? new Color(0.1f, 1f, 0.45f, 0.9f)
                : new Color(1f, 0.55f, 0.1f, 0.9f);

            Vector2 lastArrowScreenPosition = Vector2.zero;
            bool hasArrowOnScreen = false;
            for (int i = 0; i + 1 < lane.Waypoints.Count; i++)
            {
                Vector3 start = lane.GetWorldPosition(i);
                Vector3 end = lane.GetWorldPosition(i + 1);
                Handles.DrawAAPolyLine(2.5f, start, end);
                Vector3 forward = (end - start).normalized;
                Vector3 center = Vector3.Lerp(start, end, 0.65f) + Vector3.up * 0.08f;
                float pickSize = HandleUtility.GetHandleSize(center) * 0.07f;
                bool selected = Handles.Button(center, Quaternion.identity, pickSize * 0.5f,
                    pickSize * 1.5f, InvisibleLanePickCap);
                Vector2 screenPosition = HandleUtility.WorldToGUIPoint(center);
                float arrowSpacing = Mathf.Lerp(22f, 64f,
                    Mathf.InverseLerp(12f, 80f, HandleUtility.GetHandleSize(center)));
                if (!hasArrowOnScreen || Vector2.Distance(lastArrowScreenPosition, screenPosition) >= arrowSpacing)
                {
                    DrawDirectionArrow(center, forward, Handles.color);
                    lastArrowScreenPosition = screenPosition;
                    hasArrowOnScreen = true;
                }
                if (selected)
                    RoadLaneEditor.SelectLane(lane);
            }
        }

        private static void InvisibleLanePickCap(int controlId, Vector3 position, Quaternion rotation,
            float size, EventType eventType)
        {
            if (eventType == EventType.Layout)
                HandleUtility.AddControl(controlId,
                    HandleUtility.DistanceToCircle(position, HandleUtility.GetHandleSize(position) * 0.08f));
        }

        internal static void DrawDirectionArrow(Vector3 center, Vector3 forward, Color color)
        {
            if (forward.sqrMagnitude < 0.0001f) return;
            forward.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, forward).normalized;
            if (side.sqrMagnitude < 0.0001f) side = Vector3.Cross(Vector3.forward, forward).normalized;
            Handles.color = color;
            float size = Mathf.Min(HandleUtility.GetHandleSize(center) * 0.08f, 0.5f);
            Handles.DrawAAConvexPolygon(center + forward * size,
                center - forward * size * 0.72f + side * size * 0.58f,
                center - forward * size * 0.72f - side * size * 0.58f);
        }

        private void UpdateCursor(RoadSegment segment, Vector2 mousePosition)
        {
            RoadNetwork network = segment.GetComponentInParent<RoadNetwork>();
            LayerMask layers = network != null ? network.SurfaceLayers : ~0;
            surfaceFound = RouteWaypointEditorTool.TryPickSurface(mousePosition, layers, out cursorPosition, out _);
        }

        private void DrawPlacementPreview(RoadSegment segment)
        {
            if (!surfaceFound) return;
            Color previousColor = Handles.color;
            Handles.color = addKeyHeld ? Color.green : insertKeyHeld ? new Color(1f, 0.7f, 0.1f, 1f) : new Color(0.2f, 0.9f, 1f, 0.7f);
            float size = HandleUtility.GetHandleSize(cursorPosition) * 0.12f;
            Handles.DrawWireDisc(cursorPosition, Vector3.up, size);
            if (segment.CenterlineKnots.Count > 0)
            {
                Vector3 last = segment.transform.TransformPoint(segment.CenterlineKnots[segment.CenterlineKnots.Count - 1]);
                Handles.DrawAAPolyLine(addKeyHeld ? 5f : 3f, last, cursorPosition);
            }
            Handles.color = previousColor;
        }

        private void DrawInstructions(RoadSegment segment)
        {
            Handles.BeginGUI();
            GUILayout.BeginArea(new Rect(12f, 12f, 410f, 76f), EditorStyles.helpBox);
            GUILayout.Label(addKeyHeld ? "N held — click to append a centerline point"
                : insertKeyHeld ? "I held — click near the spline to insert a point"
                : "Hold N to append or I to insert a centerline point");
            GUILayout.Label("Drag knot handles to shape the road. Backspace removes the last point.", EditorStyles.miniLabel);
            GUILayout.Label($"Points: {segment.CenterlineKnots.Count}    Lanes: {segment.GetLanes().Length}", EditorStyles.miniLabel);
            GUILayout.EndArea();
            Handles.EndGUI();
        }
    }

    [EditorTool("Lane Connection Tool", typeof(RoadJunction))]
    public sealed class RoadLaneConnectionTool : EditorTool
    {
        private RoadLane fromLane;
        private int fromWaypointIndex;
        private RoadLane toLane;
        private int toWaypointIndex;
        private static readonly Color SourceColor = new Color(0.1f, 1f, 0.45f, 1f);
        private static readonly Color TargetColor = new Color(0.1f, 0.8f, 1f, 1f);
        private static readonly Color ConnectionColor = new Color(0.85f, 0.25f, 1f, 1f);

        public override GUIContent toolbarIcon => new GUIContent("Link", "Connect two lane endpoints at a junction");

        public override void OnToolGUI(EditorWindow window)
        {
            if (!(window is SceneView)) return;
            RoadJunction junction = target as RoadJunction;
            if (junction == null) return;
            RoadNetwork network = junction.Network;
            if (network == null)
            {
                DrawToolMessage("No Road Network found. Assign this junction to a network first.");
                return;
            }
            if (network.GetLanes().Length == 0)
            {
                DrawToolMessage("This Road Network has no generated lanes yet.");
                return;
            }
            Event currentEvent = Event.current;
            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            if (currentEvent.type == EventType.Layout) HandleUtility.AddDefaultControl(controlId);

            SceneView sceneView = (SceneView)window;
            Vector3 center = GetAuthoringCenter(junction, sceneView);
            int endpointCount = DrawEndpointChoices(junction, sceneView, center);
            DrawSelectedSource();
            if (endpointCount == 0)
                DrawToolMessage("No lane waypoints found here. Center the Scene view on the intersection or move the junction there.");
            else
                DrawToolInstructions(center != junction.transform.position);
            if (currentEvent.type == EventType.KeyDown && currentEvent.keyCode == KeyCode.Escape)
            {
                ClearSelection();
                currentEvent.Use();
                SceneView.RepaintAll();
            }
        }

        public override void OnWillBeDeactivated() => ClearSelection();

        private Vector3 GetAuthoringCenter(RoadJunction junction, SceneView sceneView)
        {
            if (junction.HasLaneWaypointsWithin(junction.transform.position)) return junction.transform.position;
            Vector3 pivot = sceneView.pivot;
            if (junction.HasLaneWaypointsWithin(pivot)) return pivot;
            return junction.transform.position;
        }

        private int DrawEndpointChoices(RoadJunction junction, SceneView sceneView, Vector3 center)
        {
            int count = 0;
            Camera sceneCamera = sceneView.camera;
            foreach (RoadLane lane in junction.Network.GetLanes())
            {
                if (lane == null || !lane.IsActive || lane.Waypoints.Count < 2) continue;
                int candidateIndex = FindWaypointNearJunction(lane, junction, center);
                if (candidateIndex < 0) continue;
                if (DrawEndpoint(junction, lane, candidateIndex, center, sceneCamera)) count++;
            }
            return count;
        }

        private int FindWaypointNearJunction(RoadLane lane, RoadJunction junction, Vector3 center)
        {
            int bestIndex = -1;
            float bestDistance = junction.ConnectionRadius * junction.ConnectionRadius;
            for (int i = 0; i < lane.Waypoints.Count; i++)
            {
                float distance = (lane.GetWorldPosition(i) - center).sqrMagnitude;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                bestIndex = i;
            }
            return bestIndex;
        }

        private bool DrawEndpoint(RoadJunction junction, RoadLane lane, int waypointIndex, Vector3 center, Camera sceneCamera)
        {
            Vector3 endpoint = lane.GetWorldPosition(waypointIndex) + Vector3.up * 0.16f;
            if (sceneCamera != null)
            {
                Vector3 viewportPosition = sceneCamera.WorldToViewportPoint(endpoint);
                if (viewportPosition.z <= 0f || viewportPosition.x < 0f || viewportPosition.x > 1f ||
                    viewportPosition.y < 0f || viewportPosition.y > 1f) return false;
            }
            Vector3 towardJunction = center - endpoint;
            towardJunction.y = 0f;
            Vector3 laneForward = lane.GetWorldForward(waypointIndex);
            laneForward.y = 0f;
            float direction = Vector3.Dot(laneForward.normalized, towardJunction.normalized);
            bool canEnterJunction = direction > 0.25f;
            bool canLeaveJunction = direction < -0.25f;
            Color color = canEnterJunction ? SourceColor : canLeaveJunction ? TargetColor : new Color(1f, 0.85f, 0.15f, 1f);
            float size = HandleUtility.GetHandleSize(endpoint) * 0.16f;
            Handles.color = color;
            Handles.DrawSolidDisc(endpoint, Vector3.up, size * 0.62f);
            Handles.DrawWireDisc(endpoint, Vector3.up, size * 0.9f);
            Handles.Label(endpoint + Vector3.up * size * 1.25f,
                $"{(canEnterJunction ? "FROM" : canLeaveJunction ? "TO" : "TURN")}: {lane.name}");
            if (Handles.Button(endpoint, Quaternion.identity, size, size * 1.3f, Handles.SphereHandleCap))
            {
                if (canEnterJunction)
                {
                    fromLane = lane;
                    fromWaypointIndex = waypointIndex;
                }
                else if (canLeaveJunction)
                {
                    toLane = lane;
                    toWaypointIndex = waypointIndex;
                }
                else
                {
                    SceneView.lastActiveSceneView?.ShowNotification(new GUIContent("This point is not directed into or out of the junction."));
                    return true;
                }
                TryCompleteConnection(junction);
                SceneView.RepaintAll();
            }
            return true;
        }

        private void TryCompleteConnection(RoadJunction junction)
        {
            if (fromLane == null || toLane == null) return;
            if (fromLane == toLane)
                SceneView.lastActiveSceneView?.ShowNotification(new GUIContent("Choose two different lanes."));
            else if (junction.HasLaneConnection(fromLane, fromWaypointIndex, toLane, toWaypointIndex))
                SceneView.lastActiveSceneView?.ShowNotification(new GUIContent("That lane movement already exists."));
            else
                CreateSceneConnection(junction, fromLane, fromWaypointIndex, toLane, toWaypointIndex);
            ClearSelection();
        }

        private void ClearSelection()
        {
            fromLane = null;
            fromWaypointIndex = 0;
            toLane = null;
            toWaypointIndex = 0;
        }

        private void DrawSelectedSource()
        {
            if (fromLane != null && fromLane.Waypoints.Count > 0)
            {
                Vector3 start = fromLane.GetWorldPosition(fromWaypointIndex) + Vector3.up * 0.18f;
                Vector3 direction = fromLane.GetWorldForward(fromWaypointIndex);
                Handles.color = ConnectionColor;
                Handles.DrawAAPolyLine(4f, start, start + direction * 1.5f);
                RoadSegmentTool.DrawDirectionArrow(start + direction * 1.2f, direction, ConnectionColor);
            }
            if (toLane != null && toLane.Waypoints.Count > 0)
            {
                Vector3 target = toLane.GetWorldPosition(toWaypointIndex) + Vector3.up * 0.18f;
                Handles.color = ConnectionColor;
                Handles.DrawWireDisc(target, Vector3.up, HandleUtility.GetHandleSize(target) * 0.12f);
            }
        }

        private void DrawToolInstructions(bool usingSceneViewCenter)
        {
            Handles.BeginGUI();
            GUILayout.BeginArea(new Rect(12f, 12f, 460f, 84f), EditorStyles.helpBox);
            GUILayout.Label(fromLane == null && toLane == null
                ? "Click a lane END and a lane START, in either order"
                : $"From: {(fromLane != null ? fromLane.name : "choose lane END")}    To: {(toLane != null ? toLane.name : "choose lane START")}");
            GUILayout.Label("The tool stays active after each connection. Press Esc to clear selections.", EditorStyles.miniLabel);
            if (usingSceneViewCenter)
                GUILayout.Label("Markers use the Scene view center because the junction is not near lane waypoints.", EditorStyles.miniLabel);
            GUILayout.EndArea();
            Handles.EndGUI();
        }

        private static void DrawToolMessage(string message)
        {
            Handles.BeginGUI();
            GUILayout.BeginArea(new Rect(12f, 12f, 430f, 44f), EditorStyles.helpBox);
            GUILayout.Label(message);
            GUILayout.EndArea();
            Handles.EndGUI();
        }

        internal static void CreateSceneConnection(RoadJunction junction, RoadLane fromLane, int fromIndex,
            RoadLane toLane, int toIndex)
        {
            GameObject connectionObject = new GameObject($"Lane Movement - {fromLane.name} to {toLane.name}");
            Undo.RegisterCreatedObjectUndo(connectionObject, "Create Lane Connection");
            Undo.SetTransformParent(connectionObject.transform, junction.transform, "Parent Lane Connection");
            connectionObject.transform.localPosition = Vector3.zero;
            connectionObject.transform.localRotation = Quaternion.identity;
            connectionObject.transform.localScale = Vector3.one;
            RoadLaneConnection connection = Undo.AddComponent<RoadLaneConnection>(connectionObject);
            Undo.RecordObject(connection, "Assign Lane Connection Endpoints");
            connection.SetLanes(fromLane, fromIndex, toLane, toIndex);
            connection.GenerateConnector();
            EditorUtility.SetDirty(connection);
            EditorSceneManager.MarkSceneDirty(junction.gameObject.scene);
        }
    }

    [InitializeOnLoad]
    internal static class RoadLaneConnectionSceneMode
    {
        private static RoadJunction activeJunction;
        private static RoadLane fromLane;
        private static int fromIndex;
        private static RoadLane toLane;
        private static int toIndex;

        static RoadLaneConnectionSceneMode()
        {
            SceneView.duringSceneGui -= DrawScene;
            SceneView.duringSceneGui += DrawScene;
        }

        internal static bool IsActiveFor(RoadJunction junction) => activeJunction == junction;

        internal static void Toggle(RoadJunction junction)
        {
            if (activeJunction == junction)
            {
                Stop();
                return;
            }
            activeJunction = junction;
            fromLane = null;
            toLane = null;
            Selection.activeGameObject = junction.gameObject;
            SceneView.lastActiveSceneView?.Focus();
            SceneView.RepaintAll();
        }

        private static void Stop()
        {
            activeJunction = null;
            fromLane = null;
            toLane = null;
            SceneView.RepaintAll();
        }

        private static void DrawScene(SceneView sceneView)
        {
            RoadJunction junction = activeJunction;
            if (junction == null || junction.Network == null) return;

            Event currentEvent = Event.current;
            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            if (currentEvent.type == EventType.Layout) HandleUtility.AddDefaultControl(controlId);

            int visibleCount = 0;
            foreach (RoadLane lane in junction.Network.GetLanes())
            {
                if (lane == null || !lane.IsActive || lane.Waypoints.Count < 2) continue;
                DrawLaneEnd(junction, lane, 0, true, sceneView.camera, ref visibleCount);
                DrawLaneEnd(junction, lane, lane.Waypoints.Count - 1, false, sceneView.camera, ref visibleCount);
            }

            DrawOverlay(visibleCount);
            if (currentEvent.type == EventType.KeyDown && currentEvent.keyCode == KeyCode.Escape)
            {
                if (fromLane != null || toLane != null)
                {
                    fromLane = null;
                    toLane = null;
                }
                else Stop();
                currentEvent.Use();
                SceneView.RepaintAll();
            }
        }

        private static void DrawLaneEnd(RoadJunction junction, RoadLane lane, int index, bool isStart,
            Camera camera, ref int visibleCount)
        {
            Vector3 point = lane.GetWorldPosition(index) + Vector3.up * 0.2f;
            if (camera != null)
            {
                Vector3 viewport = camera.WorldToViewportPoint(point);
                if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f)
                    return;
            }

            bool isOutgoing = isStart;
            Color color = isOutgoing ? new Color(0.1f, 0.8f, 1f, 1f)
                : new Color(0.1f, 1f, 0.45f, 1f);
            float size = HandleUtility.GetHandleSize(point) * 0.14f;
            Handles.color = color;
            Handles.DrawSolidDisc(point, Vector3.up, size * 0.55f);
            Handles.DrawWireDisc(point, Vector3.up, size * 0.9f);
            if ((!isOutgoing && fromLane == lane && fromIndex == index) ||
                (isOutgoing && toLane == lane && toIndex == index))
            {
                Handles.color = new Color(0.9f, 0.2f, 1f, 1f);
                Handles.DrawWireDisc(point, Vector3.up, size * 1.35f);
            }
            Handles.Label(point + Vector3.up * size, $"{(isOutgoing ? "START / TO" : "END / FROM")}  {lane.name}");
            visibleCount++;

            if (!Handles.Button(point, Quaternion.identity, size, size * 1.2f, Handles.SphereHandleCap)) return;
            if (!isOutgoing)
            {
                fromLane = lane;
                fromIndex = index;
            }
            else
            {
                toLane = lane;
                toIndex = index;
            }

            if (fromLane != null && toLane != null)
            {
                if (junction.HasLaneConnection(fromLane, fromIndex, toLane, toIndex))
                    ShowSceneNotification("This lane movement already exists.");
                else
                    RoadLaneConnectionTool.CreateSceneConnection(junction, fromLane, fromIndex, toLane, toIndex);
                fromLane = null;
                toLane = null;
            }
            SceneView.RepaintAll();
        }

        private static void ShowSceneNotification(string message) =>
            SceneView.lastActiveSceneView?.ShowNotification(new GUIContent(message));

        private static void DrawOverlay(int visibleCount)
        {
            Handles.BeginGUI();
            GUILayout.BeginArea(new Rect(12f, 12f, 440f, 74f), EditorStyles.helpBox);
            GUILayout.Label(visibleCount == 0
                ? "Lane linking active: no lane endpoints are visible. Frame a road segment end in the Scene view."
                : "Lane linking active — click a green END / FROM and a blue START / TO endpoint.");
            GUILayout.Label($"Visible lane endpoints: {visibleCount}    No junction radius filter", EditorStyles.miniLabel);
            GUILayout.Label("After each link the tool remains active. Esc clears a selection; Esc again exits.", EditorStyles.miniLabel);
            GUILayout.EndArea();
            Handles.EndGUI();
        }
    }

    [CustomEditor(typeof(RoadJunction))]
    public sealed class RoadJunctionEditor : UnityEditor.Editor
    {
        private bool showMovementList = true;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            SerializedProperty controlMode = serializedObject.FindProperty("controlMode");
            int previousControlMode = controlMode != null ? controlMode.enumValueIndex : 0;
            DrawPropertiesExcluding(serializedObject, "m_Script", "connectionRadius", "maximumEndpointGap",
                "movementConflicts", "conflictClearance", "conflictGeometryHash", "conflictModelVersion");
            serializedObject.ApplyModifiedProperties();
            RoadJunction junction = (RoadJunction)target;
            serializedObject.Update();
            controlMode = serializedObject.FindProperty("controlMode");
            if (controlMode != null && controlMode.enumValueIndex != previousControlMode)
            {
                junction.SetControlMode((RoadJunctionControlMode)controlMode.enumValueIndex);
                EditorUtility.SetDirty(junction);
            }
            EditorGUILayout.Space();

            DrawMovementList(junction);
            RoadMovementConflictInspector.Draw(junction);
            if (GUILayout.Button("Validate Junction Movements"))
            {
                List<string> issues = junction.ValidateJunction();
                EditorUtility.DisplayDialog("Junction Movement Validation",
                    issues.Count == 0 ? "All junction movements and nearby lane endpoints are valid."
                        : string.Join("\n\n", issues), "OK");
            }

            RoadJunctionController controller = junction.GetComponent<RoadJunctionController>();
            if (controller == null)
            {
                if (GUILayout.Button("Add Junction Traffic Controller"))
                {
                    RoadJunctionController newController = Undo.AddComponent<RoadJunctionController>(junction.gameObject);
                    Undo.RecordObject(newController, "Use Automatic Approach Signals");
                    newController.SetSignalPlanMode(RoadJunctionSignalPlanMode.OneIncomingApproachAtATime);
                    EditorUtility.SetDirty(newController);
                    Undo.RecordObject(junction, "Set Junction Signal Control");
                    junction.SetControlMode(RoadJunctionControlMode.TrafficLights);
                    EditorUtility.SetDirty(junction);
                    EditorSceneManager.MarkSceneDirty(junction.gameObject.scene);
                }
            }
            else
            {
                if (controller.SignalPlanMode != RoadJunctionSignalPlanMode.OneIncomingApproachAtATime &&
                    GUILayout.Button("Use Simple Approach Signals"))
                {
                    Undo.RecordObject(controller, "Use One Green Per Road Approach");
                    controller.SetSignalPlanMode(RoadJunctionSignalPlanMode.OneIncomingApproachAtATime);
                    EditorUtility.SetDirty(controller);
                    Undo.RecordObject(junction, "Enable Junction Traffic Lights");
                    junction.SetControlMode(RoadJunctionControlMode.TrafficLights);
                    EditorUtility.SetDirty(junction);
                    EditorSceneManager.MarkSceneDirty(junction.gameObject.scene);
                }
                EditorGUILayout.HelpBox(
                    "Simple approach signals give one incoming road direction green at a time. Parallel lanes traveling into the junction the same way share that green; each car takes its chosen connected exit.",
                    MessageType.Info);
                if (GUILayout.Button("Create Signal Head Group"))
                {
                    GameObject headObject = new GameObject("Signal Head Group");
                    Undo.RegisterCreatedObjectUndo(headObject, "Create Junction Signal Head");
                    Undo.SetTransformParent(headObject.transform, junction.transform, "Parent Junction Signal Head");
                    RoadJunctionSignalHead head = Undo.AddComponent<RoadJunctionSignalHead>(headObject);
                    head.SetController(controller);
                    EditorUtility.SetDirty(head);
                    EditorSceneManager.MarkSceneDirty(junction.gameObject.scene);
                    Selection.activeGameObject = headObject;
                }
                if (GUILayout.Button("Validate Traffic Phases"))
                {
                    List<string> issues = controller.ValidateConfiguration(junction);
                    EditorUtility.DisplayDialog("Junction Traffic Control",
                        issues.Count == 0 ? "Traffic phases are configured without duplicate movement assignments."
                            : string.Join("\n\n", issues), "OK");
                }
            }

            if (GUILayout.Button("Remove All Lane Connections"))
            {
                if (EditorUtility.DisplayDialog("Remove Junction Connections",
                        "Remove every lane connection under this junction? This can be undone.", "Remove", "Cancel"))
                {
                    foreach (RoadLaneConnection connection in junction.GetConnections())
                        if (connection != null) Undo.DestroyObjectImmediate(connection.gameObject);
                    EditorSceneManager.MarkSceneDirty(junction.gameObject.scene);
                    SceneView.RepaintAll();
                }
            }

            bool linkingActive = RoadLaneConnectionSceneMode.IsActiveFor(junction);
            if (GUILayout.Button(linkingActive ? "Stop Connecting Lanes" : "Connect Lanes in Scene"))
            {
                RoadNetwork resolvedNetwork = ResolveNetwork(junction);
                if (resolvedNetwork == null)
                    EditorUtility.DisplayDialog("Lane Connection Tool", "Assign this junction to a Road Network that contains generated lanes.", "OK");
                else
                    RoadLaneConnectionSceneMode.Toggle(junction);
            }

            RoadNetwork network = junction.Network;
            if (network != null && !junction.transform.IsChildOf(network.transform) &&
                !System.Array.Exists(network.GetJunctions(), item => item == junction))
            {
                if (GUILayout.Button("Register Junction with Road Network"))
                {
                    Undo.RecordObject(network, "Register Road Junction");
                    Undo.RecordObject(junction, "Assign Road Network");
                    network.RegisterJunction(junction);
                    junction.SetNetwork(network);
                    EditorUtility.SetDirty(network);
                    EditorUtility.SetDirty(junction);
                    EditorSceneManager.MarkSceneDirty(network.gameObject.scene);
                }
            }

            EditorGUILayout.HelpBox(
                "This node groups directed lane movements through a corner, intersection, merge, or split. Choose a control mode for signal, priority, stop, give-way, roundabout, or zipper rules. Use Connect Lanes in Scene to author each movement.",
                MessageType.Info);
        }

        private void DrawMovementList(RoadJunction junction)
        {
            RoadLaneConnection[] movements = junction.GetConnections();
            showMovementList = EditorGUILayout.Foldout(showMovementList,
                $"Lane Movements ({movements.Length})", true, EditorStyles.foldoutHeader);
            if (!showMovementList) return;
            if (movements.Length == 0)
            {
                EditorGUILayout.HelpBox("No lane movements yet. Use Connect Lanes in Scene to link lane endpoints.",
                    MessageType.Info);
                return;
            }

            foreach (RoadLaneConnection movement in movements)
            {
                if (movement == null) continue;
                EditorGUILayout.BeginHorizontal();
                EditorGUI.BeginChangeCheck();
                bool enabled = EditorGUILayout.Toggle(new GUIContent(string.Empty,
                    "Enable or disable this movement component. The GameObject active state is controlled in the Hierarchy."),
                    movement.enabled, GUILayout.Width(18f));
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(movement, "Enable or Disable Lane Movement");
                    movement.enabled = enabled;
                    EditorUtility.SetDirty(movement);
                    EditorSceneManager.MarkSceneDirty(movement.gameObject.scene);
                    SceneView.RepaintAll();
                }

                string fromName = movement.FromLane != null ? movement.FromLane.DisplayName : "<missing from lane>";
                string toName = movement.ToLane != null ? movement.ToLane.DisplayName : "<missing to lane>";
                EditorGUILayout.LabelField($"{fromName}  →  {toName}", EditorStyles.miniLabel);
                EditorGUILayout.LabelField(movement.MovementType.ToString(), GUILayout.Width(62f));
                List<string> validation = movement.ValidateMovement(junction.Network);
                string status = !movement.gameObject.activeInHierarchy ? "Object off" :
                    !movement.enabled ? "Disabled" : movement.ConnectorIsStale ? "Stale" :
                    movement.NeedsGenerationSnapshot ? "Untracked" : !movement.HasGeneratedConnector ? "No path" :
                    validation.Count > 0 ? "Review" : "Ready";
                EditorGUILayout.LabelField(status, GUILayout.Width(54f));
                if (GUILayout.Button("Select", GUILayout.Width(48f)))
                {
                    Selection.activeGameObject = movement.gameObject;
                    EditorGUIUtility.PingObject(movement.gameObject);
                }
                EditorGUILayout.EndHorizontal();
            }
        }

        private static RoadNetwork ResolveNetwork(RoadJunction junction)
        {
            RoadNetwork network = junction.Network;
            if (network == null)
            {
                RoadNetwork[] networks = Object.FindObjectsByType<RoadNetwork>();
                float closestDistance = float.PositiveInfinity;
                foreach (RoadNetwork candidate in networks)
                {
                    float distance = (candidate.transform.position - junction.transform.position).sqrMagnitude;
                    if (distance >= closestDistance) continue;
                    closestDistance = distance;
                    network = candidate;
                }
            }
            if (network == null) return null;

            Undo.RecordObject(junction, "Assign Junction Road Network");
            junction.SetNetwork(network);
            if (!junction.transform.IsChildOf(network.transform))
            {
                Undo.RecordObject(network, "Register Road Junction");
                network.RegisterJunction(junction);
                EditorUtility.SetDirty(network);
            }
            EditorUtility.SetDirty(junction);
            return network;
        }
    }

    [CustomEditor(typeof(RoadJunctionController))]
    public sealed class RoadJunctionControllerEditor : UnityEditor.Editor
    {
        private int selectedPhase;

        public override void OnInspectorGUI()
        {
            RoadJunctionController controller = (RoadJunctionController)target;
            serializedObject.Update();
            SerializedProperty phases = serializedObject.FindProperty("phases");
            SerializedProperty startOnFirst = serializedObject.FindProperty("startOnFirstPhase");
            EditorGUILayout.PropertyField(startOnFirst, new GUIContent("Start on first phase"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("coordinationOffsetSeconds"),
                new GUIContent("Coordination offset (seconds)"));
            RoadJunctionSignalPlanMode previousPlan = controller.SignalPlanMode;
            RoadJunctionSignalPlanMode selectedPlan = (RoadJunctionSignalPlanMode)EditorGUILayout.EnumPopup(
                "Signal plan", previousPlan);
            if (selectedPlan != previousPlan)
            {
                serializedObject.ApplyModifiedProperties();
                Undo.RecordObject(controller, "Change Junction Signal Plan");
                controller.SetSignalPlanMode(selectedPlan);
                EditorUtility.SetDirty(controller);
                EditorSceneManager.MarkSceneDirty(controller.gameObject.scene);
            }
            else
                serializedObject.ApplyModifiedProperties();
            serializedObject.Update();
            EditorGUILayout.Space();

            RoadJunction junction = controller.GetComponent<RoadJunction>();
            if (junction == null)
                EditorGUILayout.HelpBox("Add this controller to a Road Junction so it can control that junction's movements.", MessageType.Error);

            if (controller.SignalPlanMode == RoadJunctionSignalPlanMode.OneIncomingApproachAtATime)
            {
                DrawAutomaticApproachPlan(controller, junction);
                return;
            }

            RoadMovementConflictInspector.Draw(junction);
            EditorGUILayout.Space();

            phases = serializedObject.FindProperty("phases");

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Signal phases", EditorStyles.boldLabel);
                if (GUILayout.Button("+ Add Phase", GUILayout.Width(100f)))
                {
                    serializedObject.ApplyModifiedProperties();
                    Undo.RecordObject(controller, "Add Junction Signal Phase");
                    controller.AddDefaultPhase();
                    selectedPhase = controller.Phases.Count - 1;
                    EditorUtility.SetDirty(controller);
                    serializedObject.Update();
                    phases = serializedObject.FindProperty("phases");
                }
            }

            if (controller.Phases.Count == 0)
                EditorGUILayout.HelpBox("No phases exist. Add a phase to enable this signal-controlled junction.", MessageType.Warning);
            else
            {
                selectedPhase = Mathf.Clamp(selectedPhase, 0, controller.Phases.Count - 1);
                string[] phaseNames = new string[controller.Phases.Count];
                for (int i = 0; i < phaseNames.Length; i++)
                {
                    RoadJunctionPhase phaseData = controller.Phases[i];
                    phaseNames[i] = phaseData == null || string.IsNullOrWhiteSpace(phaseData.phaseName)
                        ? $"Phase {i + 1}" : phaseData.phaseName;
                }
                selectedPhase = EditorGUILayout.Popup("Edit phase", selectedPhase, phaseNames);
                SerializedProperty phaseProperty = phases.GetArrayElementAtIndex(selectedPhase);
                if (phaseProperty != null)
                {
                    EditorGUILayout.PropertyField(phaseProperty.FindPropertyRelative("phaseName"));
                    EditorGUILayout.PropertyField(phaseProperty.FindPropertyRelative("greenSeconds"));
                    EditorGUILayout.PropertyField(phaseProperty.FindPropertyRelative("yellowSeconds"));
                    EditorGUILayout.PropertyField(phaseProperty.FindPropertyRelative("allRedSeconds"));
                    SerializedProperty movements = phaseProperty.FindPropertyRelative("movements");
                    EditorGUILayout.LabelField("Assigned movements", movements != null ? movements.arraySize.ToString() : "0");

                    RoadJunctionPhaseSceneMode.DrawButton(controller, selectedPhase);
                    RoadJunctionPhaseSceneMode.DrawPermittedButton(controller, selectedPhase);
                    if (movements != null)
                    {
                        movements.isExpanded = EditorGUILayout.Foldout(movements.isExpanded,
                            "Manual movement list", true);
                        if (movements.isExpanded) EditorGUILayout.PropertyField(movements, GUIContent.none, true);
                    }
                    SerializedProperty permitted = phaseProperty.FindPropertyRelative("permittedMovements");
                    if (permitted != null)
                    {
                        permitted.isExpanded = EditorGUILayout.Foldout(permitted.isExpanded,
                            "Permitted turns (share green, yield)", true);
                        if (permitted.isExpanded)
                            EditorGUILayout.PropertyField(permitted, GUIContent.none, true);
                    }
                }

                if (GUILayout.Button("Remove Selected Phase"))
                {
                    serializedObject.ApplyModifiedProperties();
                    Undo.RecordObject(controller, "Remove Junction Signal Phase");
                    controller.RemovePhaseAt(selectedPhase);
                    selectedPhase = Mathf.Max(0, selectedPhase - 1);
                    EditorUtility.SetDirty(controller);
                    serializedObject.Update();
                    phases = serializedObject.FindProperty("phases");
                }
            }

            serializedObject.ApplyModifiedProperties();
            if (Application.isPlaying)
            {
                EditorGUILayout.LabelField($"Signal state: {controller.State}    Time left: {controller.TimeRemaining:0.0}s");
                if (controller.ActivePhaseIndex >= 0 && controller.ActivePhaseIndex < controller.Phases.Count)
                    EditorGUILayout.LabelField("Current approach", controller.Phases[controller.ActivePhaseIndex].phaseName);
            }

            if (GUILayout.Button("Validate Junction Setup"))
            {
                List<string> issues = controller.ValidateConfiguration(junction);
                EditorUtility.DisplayDialog("Junction Validation",
                    issues.Count == 0 ? "No missing assignments or conflicting greens found." : string.Join("\n\n", issues), "OK");
            }

            EditorGUILayout.HelpBox("Choose a phase, then click lane-movement curves in the Scene view to add or remove them. Assigned movements share green. Keep crossing movements protected in separate phases, or mark a turn as permitted so it yields to protected traffic. Conflicting permitted cars are admitted one at a time by the junction.", MessageType.Info);
            RoadJunction junctionForSignals = controller.GetComponent<RoadJunction>();
            if (junctionForSignals != null && junctionForSignals.Network != null &&
                junctionForSignals.Network.GetComponent<RoadSignalCoordinator>() != null)
                EditorGUILayout.HelpBox("This network has a City Signal Coordinator. All junctions share its clock; use identical phase timings and adjust this offset to stagger the local cycle.", MessageType.Info);
        }

        private void DrawAutomaticApproachPlan(RoadJunctionController controller, RoadJunction junction)
        {
            SerializedProperty automaticPhases = serializedObject.FindProperty("automaticApproachPhases");
            EditorGUILayout.LabelField("Incoming approach cycle", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("The controller gives one road approach green at a time. All parallel lanes on that road travelling in the same direction share green, and each car can take any connected exit selected by its route. Every other approach stays red.", MessageType.Info);

            if (automaticPhases == null || automaticPhases.arraySize == 0)
            {
                EditorGUILayout.HelpBox("No connected incoming lanes found. Create lane connections first; this list updates automatically.", MessageType.Warning);
            }
            else
            {
                for (int i = 0; i < automaticPhases.arraySize; i++)
                {
                    SerializedProperty phase = automaticPhases.GetArrayElementAtIndex(i);
                    SerializedProperty movements = phase.FindPropertyRelative("movements");
                    SerializedProperty incomingLanes = phase.FindPropertyRelative("incomingLanes");
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    EditorGUILayout.LabelField($"{i + 1}. {phase.FindPropertyRelative("phaseName").stringValue}", EditorStyles.boldLabel);
                    if (incomingLanes != null)
                    {
                        incomingLanes.isExpanded = EditorGUILayout.Foldout(incomingLanes.isExpanded,
                            $"Incoming lanes ({incomingLanes.arraySize})", true);
                        if (incomingLanes.isExpanded)
                        {
                            EditorGUI.indentLevel++;
                            for (int laneIndex = 0; laneIndex < incomingLanes.arraySize; laneIndex++)
                            {
                                RoadLane lane = incomingLanes.GetArrayElementAtIndex(laneIndex).objectReferenceValue as RoadLane;
                                if (lane != null) EditorGUILayout.LabelField(lane.DisplayName, EditorStyles.miniLabel);
                            }
                            EditorGUI.indentLevel--;
                        }
                    }
                    if (movements != null)
                    {
                        movements.isExpanded = EditorGUILayout.Foldout(movements.isExpanded,
                            $"Connected exits ({movements.arraySize})", true);
                        if (movements.isExpanded)
                        {
                            EditorGUI.indentLevel++;
                            for (int routeIndex = 0; routeIndex < movements.arraySize; routeIndex++)
                            {
                                RoadLaneConnection route = movements.GetArrayElementAtIndex(routeIndex).objectReferenceValue as RoadLaneConnection;
                                if (route == null) continue;
                                string destination = route.ToLane != null ? route.ToLane.DisplayName : "<missing outgoing lane>";
                                EditorGUILayout.LabelField($"{route.MovementType} → {destination}", EditorStyles.miniLabel);
                            }
                            EditorGUI.indentLevel--;
                        }
                    }
                    EditorGUILayout.PropertyField(phase.FindPropertyRelative("greenSeconds"), new GUIContent("Green seconds"));
                    EditorGUILayout.PropertyField(phase.FindPropertyRelative("yellowSeconds"), new GUIContent("Yellow seconds"));
                    EditorGUILayout.PropertyField(phase.FindPropertyRelative("allRedSeconds"), new GUIContent("All red seconds"));
                    EditorGUILayout.EndVertical();
                }
            }

            serializedObject.ApplyModifiedProperties();
            if (Application.isPlaying)
            {
                EditorGUILayout.LabelField($"Signal state: {controller.State}    Time left: {controller.TimeRemaining:0.0}s");
                if (controller.ActivePhaseIndex >= 0 && controller.ActivePhaseIndex < controller.Phases.Count)
                    EditorGUILayout.LabelField("Current approach", controller.Phases[controller.ActivePhaseIndex].phaseName);
            }
            if (GUILayout.Button("Refresh from Connected Approaches"))
            {
                Undo.RecordObject(controller, "Refresh Automatic Junction Signals");
                controller.RefreshAutomaticApproachPhases();
                EditorUtility.SetDirty(controller);
                EditorSceneManager.MarkSceneDirty(controller.gameObject.scene);
                serializedObject.Update();
            }
            if (GUILayout.Button("Validate Junction Setup"))
            {
                List<string> issues = controller.ValidateConfiguration(junction);
                EditorUtility.DisplayDialog("Junction Validation",
                    issues.Count == 0 ? "No missing assignments or conflicting greens found." : string.Join("\n\n", issues), "OK");
            }
            if (GUILayout.Button("Create Signal Controls For Approaches"))
                CreateIncomingApproachSignalHeads(controller, junction);
        }

        private static void CreateIncomingApproachSignalHeads(RoadJunctionController controller, RoadJunction junction)
        {
            if (junction == null) return;
            int created = 0;
            for (int phaseIndex = 0; phaseIndex < controller.Phases.Count; phaseIndex++)
            {
                RoadJunctionPhase phase = controller.Phases[phaseIndex];
                RoadLane representativeLane = phase?.incomingLane;
                if (representativeLane == null) continue;
                bool exists = false;
                foreach (RoadJunctionSignalHead head in junction.GetComponentsInChildren<RoadJunctionSignalHead>(true))
                    if (head != null && head.FollowsIncomingApproach && head.IncomingLane != null &&
                        controller.GetAutomaticApproachIndex(head.IncomingLane) == phaseIndex)
                    {
                        exists = true;
                        break;
                    }
                if (exists) continue;

                var signalObject = new GameObject($"Signal - {phase.phaseName}");
                Undo.RegisterCreatedObjectUndo(signalObject, "Create Incoming Lane Signal");
                Undo.SetTransformParent(signalObject.transform, junction.transform, "Parent Incoming Lane Signal");
                RoadJunctionSignalHead signalHead = Undo.AddComponent<RoadJunctionSignalHead>(signalObject);
                signalHead.ConfigureIncomingApproach(controller, representativeLane);
                EditorUtility.SetDirty(signalHead);
                created++;
            }

            EditorUtility.SetDirty(controller);
            EditorSceneManager.MarkSceneDirty(junction.gameObject.scene);
            EditorUtility.DisplayDialog("Incoming Lane Signals",
                created == 0 ? "Signal controls already exist for every incoming approach." :
                    $"Created {created} signal control object(s). Assign red, yellow, and green visuals on each object if you have signal models.", "OK");
        }

    }

    internal static class RoadMovementConflictInspector
    {
        internal static void Draw(RoadJunction junction)
        {
            if (junction == null) return;
            var junctionData = new SerializedObject(junction);
            junctionData.Update();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Movement conflicts", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(junctionData.FindProperty("conflictClearance"),
                new GUIContent("Vehicle clearance", "How close paths can pass before the junction treats them as using the same space."));
            EditorGUILayout.HelpBox("This information belongs to the junction, so it also protects corners and uncontrolled intersections without traffic lights.", MessageType.Info);
            if (GUILayout.Button("Rebuild Movement Conflicts"))
            {
                junctionData.ApplyModifiedProperties();
                Undo.RecordObject(junction, "Rebuild Junction Movement Conflicts");
                junction.RebuildConflictData();
                EditorUtility.SetDirty(junction);
                EditorSceneManager.MarkSceneDirty(junction.gameObject.scene);
                SceneView.RepaintAll();
                junctionData.Update();
            }

            SerializedProperty conflicts = junctionData.FindProperty("movementConflicts");
            conflicts.isExpanded = EditorGUILayout.Foldout(conflicts.isExpanded,
                $"Conflict pairs ({conflicts.arraySize})", true);
            if (conflicts.isExpanded)
            {
                EditorGUI.indentLevel++;
                for (int i = 0; i < conflicts.arraySize; i++)
                    EditorGUILayout.PropertyField(conflicts.GetArrayElementAtIndex(i),
                        new GUIContent($"Pair {i + 1}"), true);
                EditorGUI.indentLevel--;
            }
            EditorGUILayout.HelpBox("Set a pair to Compatible to allow it to run together, or Conflict to keep it separated. Rebuilding refreshes detected pairs and keeps overrides for pairs that still conflict geometrically.", MessageType.None);
            junctionData.ApplyModifiedProperties();
        }
    }

    [InitializeOnLoad]
    internal static class RoadJunctionPhaseSceneMode
    {
        private static RoadJunctionController activeController;
        private static int activePhaseIndex;
        private static bool editingPermittedMovements;

        static RoadJunctionPhaseSceneMode()
        {
            SceneView.duringSceneGui -= DrawScene;
            SceneView.duringSceneGui += DrawScene;
        }

        internal static void DrawButton(RoadJunctionController controller, int phaseIndex)
        {
            bool active = activeController == controller && activePhaseIndex == phaseIndex;
            if (!GUILayout.Button(active ? "Stop Editing Movements" : "Edit Movements in Scene")) return;
            activeController = active ? null : controller;
            activePhaseIndex = phaseIndex;
            editingPermittedMovements = false;
            if (activeController != null) Selection.activeGameObject = controller.gameObject;
            SceneView.lastActiveSceneView?.Focus();
            SceneView.RepaintAll();
        }

        internal static void DrawPermittedButton(RoadJunctionController controller, int phaseIndex)
        {
            bool active = activeController == controller && activePhaseIndex == phaseIndex && editingPermittedMovements;
            if (!GUILayout.Button(active ? "Stop Editing Permitted Turns" : "Edit Permitted Turns in Scene")) return;
            activeController = active ? null : controller;
            activePhaseIndex = phaseIndex;
            editingPermittedMovements = !active;
            if (activeController != null) Selection.activeGameObject = controller.gameObject;
            SceneView.lastActiveSceneView?.Focus();
            SceneView.RepaintAll();
        }

        private static void DrawScene(SceneView sceneView)
        {
            RoadJunctionController controller = activeController;
            if (controller == null || activePhaseIndex >= controller.Phases.Count)
            {
                activeController = null;
                return;
            }
            RoadJunction junction = controller.GetComponent<RoadJunction>();
            if (junction == null) return;

            Event currentEvent = Event.current;
            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            if (currentEvent.type == EventType.Layout) HandleUtility.AddDefaultControl(controlId);
            int visible = 0;
            foreach (RoadLaneConnection movement in junction.GetConnections())
            {
                if (movement == null || movement.Waypoints.Count < 2) continue;
                DrawMovement(controller, movement, ref visible);
            }
            DrawOverlay(controller, visible);

            if (currentEvent.type == EventType.KeyDown && currentEvent.keyCode == KeyCode.Escape)
            {
                activeController = null;
                currentEvent.Use();
                SceneView.RepaintAll();
            }
        }

        private static void DrawMovement(RoadJunctionController controller, RoadLaneConnection movement, ref int visible)
        {
            Vector3[] points = new Vector3[movement.Waypoints.Count];
            for (int i = 0; i < points.Length; i++) points[i] = movement.GetWorldPosition(i) + Vector3.up * 0.12f;
            if (!movement.IsMovementEnabled)
            {
                Handles.color = new Color(0.55f, 0.55f, 0.55f, 0.45f);
                Handles.DrawAAPolyLine(2f, points);
                visible++;
                return;
            }
            bool selected = editingPermittedMovements
                ? controller.IsPermittedMovement(activePhaseIndex, movement)
                : controller.IsMovementInPhase(activePhaseIndex, movement);
            bool unsafeMovement = controller.IsMovementUnsafe(movement);
            Handles.color = unsafeMovement ? new Color(1f, 0.2f, 0.18f, 1f) :
                selected ? editingPermittedMovements ? new Color(1f, 0.72f, 0.12f, 1f) :
                    new Color(0.15f, 1f, 0.45f, 1f) : new Color(0.8f, 0.35f, 1f, 0.8f);
            Handles.DrawAAPolyLine(selected ? 5f : 3f, points);
            Vector3 marker = points[points.Length / 2];
            float size = HandleUtility.GetHandleSize(marker) * 0.12f;
            Handles.DrawSolidDisc(marker, Vector3.up, size * 0.65f);
            Handles.DrawWireDisc(marker, Vector3.up, size);
            visible++;

            if (!Handles.Button(marker, Quaternion.identity, size, size * 1.2f, Handles.SphereHandleCap)) return;
            Undo.RecordObject(controller, "Assign Junction Movement to Phase");
            if (editingPermittedMovements) controller.TogglePermittedMovement(activePhaseIndex, movement);
            else controller.ToggleMovementInPhase(activePhaseIndex, movement);
            EditorUtility.SetDirty(controller);
            EditorSceneManager.MarkSceneDirty(junctionScene(controller));
            SceneView.RepaintAll();
        }

        private static UnityEngine.SceneManagement.Scene junctionScene(RoadJunctionController controller) =>
            controller.gameObject.scene;

        private static void DrawOverlay(RoadJunctionController controller, int visible)
        {
            string phaseName = controller.Phases[activePhaseIndex]?.phaseName ?? $"Phase {activePhaseIndex + 1}";
            int assigned = controller.Phases[activePhaseIndex]?.movements?.Count ?? 0;
            Handles.BeginGUI();
            GUILayout.BeginArea(new Rect(12f, 12f, 500f, 78f), EditorStyles.helpBox);
            GUILayout.Label(editingPermittedMovements
                ? $"Editing permitted movements in {phaseName} — yellow paths share green, yield to protected traffic, and wait for a safe entry."
                : $"Editing {phaseName} — click a connector path to toggle it.");
            GUILayout.Label($"Visible: {visible}    Assigned: {assigned}    Red = conflicting protected paths; green = protected; yellow = permitted.", EditorStyles.miniLabel);
            GUILayout.Label("Esc exits movement editing. Select a movement in the Junction list for its name and details.", EditorStyles.miniLabel);
            GUILayout.EndArea();
            Handles.EndGUI();
        }
    }

    [CustomEditor(typeof(RoadJunctionSignalHead))]
    public sealed class RoadJunctionSignalHeadEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, "m_Script", "controlledMovements", "incomingLane");
            SerializedProperty followLane = serializedObject.FindProperty("followIncomingLane");
            if (followLane.boolValue)
                EditorGUILayout.PropertyField(serializedObject.FindProperty("incomingLane"),
                    new GUIContent("Representative lane for approach"));
            else
                EditorGUILayout.PropertyField(serializedObject.FindProperty("controlledMovements"), true);
            serializedObject.ApplyModifiedProperties();
            RoadJunctionSignalHead head = (RoadJunctionSignalHead)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Current indication", head.GetDisplayedState().ToString());
            if (head.FollowsIncomingApproach)
                EditorGUILayout.HelpBox("This signal follows every connected movement from the selected approach, including parallel same-direction lanes.", MessageType.Info);
            else
            {
                if (GUILayout.Button(RoadJunctionSignalHeadSceneMode.IsActiveFor(head)
                        ? "Stop Editing Signal Group" : "Edit Signal Group in Scene"))
                    RoadJunctionSignalHeadSceneMode.Toggle(head);
                EditorGUILayout.HelpBox("Assign the three visual states, then select the movements represented by this signal group. Keep every movement in a group on the same phase plan.", MessageType.Info);
            }
        }
    }

    [InitializeOnLoad]
    internal static class RoadJunctionSignalHeadSceneMode
    {
        private static RoadJunctionSignalHead activeHead;

        static RoadJunctionSignalHeadSceneMode()
        {
            SceneView.duringSceneGui -= DrawScene;
            SceneView.duringSceneGui += DrawScene;
        }

        internal static bool IsActiveFor(RoadJunctionSignalHead head) => activeHead == head;

        internal static void Toggle(RoadJunctionSignalHead head)
        {
            activeHead = activeHead == head ? null : head;
            if (activeHead != null) Selection.activeGameObject = activeHead.gameObject;
            SceneView.lastActiveSceneView?.Focus();
            SceneView.RepaintAll();
        }

        private static void DrawScene(SceneView sceneView)
        {
            RoadJunctionSignalHead head = activeHead;
            if (head == null || head.Controller == null)
            {
                activeHead = null;
                return;
            }
            RoadJunction junction = head.Controller.GetComponent<RoadJunction>();
            if (junction == null) return;

            Event currentEvent = Event.current;
            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            if (currentEvent.type == EventType.Layout) HandleUtility.AddDefaultControl(controlId);
            int count = 0;
            foreach (RoadLaneConnection movement in junction.GetConnections())
            {
                if (movement == null || movement.Waypoints.Count < 2) continue;
                Vector3[] points = new Vector3[movement.Waypoints.Count];
                for (int i = 0; i < points.Length; i++) points[i] = movement.GetWorldPosition(i) + Vector3.up * 0.14f;
                bool selected = head.ControlledMovements.Contains(movement);
                Handles.color = selected ? new Color(0.2f, 1f, 0.9f, 1f) : new Color(0.75f, 0.75f, 0.8f, 0.65f);
                Handles.DrawAAPolyLine(selected ? 5f : 2.5f, points);
                Vector3 marker = points[points.Length / 2];
                float size = HandleUtility.GetHandleSize(marker) * 0.11f;
                Handles.DrawSolidDisc(marker, Vector3.up, size * 0.6f);
                Handles.Label(marker + Vector3.up * size * 1.3f, head.FollowsIncomingApproach
                    ? $"AUTO APPROACH: {movement.FromLane?.DisplayName} → {movement.ToLane?.DisplayName}"
                    : $"{(selected ? "SIGNAL GROUP" : "ADD")}: {movement.FromLane?.DisplayName} → {movement.ToLane?.DisplayName}");
                count++;
                if (head.FollowsIncomingApproach) continue;
                if (!Handles.Button(marker, Quaternion.identity, size, size * 1.2f, Handles.SphereHandleCap)) continue;
                Undo.RecordObject(head, "Assign Movement to Signal Head");
                head.ToggleMovement(movement);
                EditorUtility.SetDirty(head);
                EditorSceneManager.MarkSceneDirty(head.gameObject.scene);
                SceneView.RepaintAll();
            }

            Handles.BeginGUI();
            GUILayout.BeginArea(new Rect(12f, 12f, 440f, 64f), EditorStyles.helpBox);
            GUILayout.Label("Editing signal group — click connector curves to add or remove movements.");
            GUILayout.Label($"Visible movements: {count}. Esc exits.", EditorStyles.miniLabel);
            GUILayout.EndArea();
            Handles.EndGUI();
            if (currentEvent.type == EventType.KeyDown && currentEvent.keyCode == KeyCode.Escape)
            {
                activeHead = null;
                currentEvent.Use();
                SceneView.RepaintAll();
            }
        }
    }

    [CustomEditor(typeof(RoadLaneConnection))]
    public sealed class RoadLaneConnectionEditor : UnityEditor.Editor
    {
        private SerializedProperty waypoints;

        private void OnEnable()
        {
            waypoints = serializedObject.FindProperty("connectorPoints");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, "m_Script", "connectorPoints", "legacyWaypoints");
            serializedObject.ApplyModifiedProperties();

            RoadLaneConnection connection = (RoadLaneConnection)target;
            EditorGUILayout.LabelField("Lane Movement", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Movement type", connection.MovementType.ToString());
            EditorGUILayout.LabelField($"Connector points: {connection.Waypoints.Count}");
            List<string> movementIssues = connection.ValidateMovement(
                connection.GetComponentInParent<RoadJunction>()?.Network);
            if (movementIssues.Count > 0)
                EditorGUILayout.HelpBox(string.Join("\n", movementIssues), MessageType.Warning);
            if (connection.NeedsGenerationSnapshot && GUILayout.Button("Track Current Lane Geometry"))
            {
                Undo.RecordObject(connection, "Track Connected Lane Geometry");
                connection.CaptureLaneStateSnapshot();
                EditorSceneManager.MarkSceneDirty(connection.gameObject.scene);
                SceneView.RepaintAll();
            }
            if (connection.NeedsGenerationSnapshot)
                EditorGUILayout.HelpBox("Tracking records the current connected-lane geometry as a baseline. It does not move or regenerate this hand-shaped connector.", MessageType.Info);
            if (connection.ConnectorIsStale && GUILayout.Button("Accept Current Lane Geometry"))
            {
                Undo.RecordObject(connection, "Accept Connected Lane Geometry");
                connection.CaptureLaneStateSnapshot();
                EditorSceneManager.MarkSceneDirty(connection.gameObject.scene);
                SceneView.RepaintAll();
            }
            if (connection.ConnectorIsStale)
                EditorGUILayout.HelpBox("After reviewing or reshaping this connector, accept the new lane geometry to clear the stale warning without rebuilding its path.", MessageType.Info);
            if (GUILayout.Button("Generate / Refresh Connector"))
            {
                Undo.RecordObject(connection, "Generate Lane Connector");
                connection.GenerateConnector();
                EditorSceneManager.MarkSceneDirty(connection.gameObject.scene);
                SceneView.RepaintAll();
            }
            EditorGUILayout.HelpBox("Generate / Refresh rebuilds the connector from its lane endpoints. This replaces the current interior curve; use it only when you want a fresh generated shape.", MessageType.None);

            EditorGUILayout.HelpBox("Connector endpoints stay attached to their source and destination lane endpoints. Move those lane waypoints to reposition the connection ends; drag the interior handles to shape the connector.", MessageType.Info);

            waypoints.isExpanded = EditorGUILayout.Foldout(waypoints.isExpanded, "Generated Path", true);
            if (waypoints.isExpanded)
            {
                for (int i = 0; i < waypoints.arraySize; i++)
                {
                    SerializedProperty point = waypoints.GetArrayElementAtIndex(i);
                    SerializedProperty position = point.FindPropertyRelative("localPosition");
                    if (position != null)
                        EditorGUILayout.PropertyField(position, new GUIContent($"Point {i + 1}"));
                }
            }
            serializedObject.ApplyModifiedProperties();
        }

        private void OnSceneGUI()
        {
            RoadLaneConnection connection = (RoadLaneConnection)target;
            for (int i = 0; i < connection.Waypoints.Count; i++)
            {
                Vector3 worldPoint = connection.GetWorldPosition(i);
                float size = HandleUtility.GetHandleSize(worldPoint) * 0.08f;
                Handles.color = new Color(0.85f, 0.25f, 1f, 1f);
                bool endpoint = i == 0 || i == connection.Waypoints.Count - 1;
                Handles.Label(worldPoint + Vector3.up * size * 1.5f,
                    endpoint ? (i == 0 ? "From lane" : "To lane") : $"Connector {i + 1}");
                if (endpoint) continue;
                EditorGUI.BeginChangeCheck();
                Vector3 movedPoint = Handles.PositionHandle(worldPoint, Quaternion.identity);
                if (!EditorGUI.EndChangeCheck()) continue;

                Undo.RecordObject(connection, "Move Lane Connector Waypoint");
                connection.SetWaypointPosition(i, connection.transform.InverseTransformPoint(movedPoint));
                EditorUtility.SetDirty(connection);
                EditorSceneManager.MarkSceneDirty(connection.gameObject.scene);
            }
        }
    }

    [CustomEditor(typeof(RoadLane))]
    public sealed class RoadLaneEditor : UnityEditor.Editor
    {
        private static RoadLane activeLane;
        private static int activeWaypointIndex = -1;

        internal static void FocusWaypoint(RoadLane lane, int waypointIndex)
        {
            activeLane = lane;
            activeWaypointIndex = waypointIndex;
            Selection.activeGameObject = lane != null ? lane.gameObject : null;
            SceneView.RepaintAll();
        }

        internal static void SelectLane(RoadLane lane)
        {
            activeLane = lane;
            activeWaypointIndex = -1;
            Selection.activeGameObject = lane != null ? lane.gameObject : null;
            SceneView.RepaintAll();
        }

        private void OnEnable()
        {
            RoadLane lane = (RoadLane)target;
            if (activeLane != lane)
            {
                activeLane = lane;
                activeWaypointIndex = -1;
            }
        }

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            RoadLane lane = (RoadLane)target;
            EditorGUILayout.LabelField("Generated lane points", lane.Waypoints.Count.ToString());
            EditorGUILayout.HelpBox(activeWaypointIndex >= 0
                ? $"Editing waypoint {activeWaypointIndex + 1}. Drag its Scene view position handle. Regenerating the lane replaces manual edits."
                : "Click a lane direction pointer in the Scene view. Only the selected waypoint gets a position handle.",
                MessageType.Info);
            if (GUILayout.Button("Select First Waypoint for Editing") && lane.Waypoints.Count > 0)
                FocusWaypoint(lane, 0);
            if (lane.Segment != null && GUILayout.Button("Select Road Segment"))
                Selection.activeGameObject = lane.Segment.gameObject;
        }

        private void OnSceneGUI()
        {
            RoadLane lane = (RoadLane)target;
            if (activeLane != lane || lane.Waypoints.Count == 0) return;

            for (int i = 0; i < lane.Waypoints.Count; i++)
            {
                Vector3 worldPoint = lane.GetWorldPosition(i);
                float size = HandleUtility.GetHandleSize(worldPoint) * 0.065f;
                Handles.color = i == activeWaypointIndex
                    ? new Color(1f, 0.35f, 0.95f, 1f)
                    : new Color(1f, 0.9f, 0.25f, 0.8f);
                float buttonSize = i == activeWaypointIndex ? size * 1.3f : size * 0.65f;
                if (Handles.Button(worldPoint, Quaternion.identity, buttonSize * 0.28f, buttonSize * 1.35f,
                        Handles.DotHandleCap))
                {
                    activeWaypointIndex = i;
                    Repaint();
                    SceneView.RepaintAll();
                }
                if (i != activeWaypointIndex) continue;

                Handles.Label(worldPoint + Vector3.up * size * 1.5f, $"Waypoint {i + 1}");
                EditorGUI.BeginChangeCheck();
                Vector3 movedPoint = Handles.PositionHandle(worldPoint, Quaternion.identity);
                if (!EditorGUI.EndChangeCheck()) continue;

                Undo.RecordObject(lane, "Move Lane Waypoint");
                lane.SetWaypointPosition(i, lane.transform.InverseTransformPoint(movedPoint));
                EditorUtility.SetDirty(lane);
                EditorSceneManager.MarkSceneDirty(lane.gameObject.scene);
                SceneView.RepaintAll();
            }
        }
    }

    internal static class RoadNetworkGizmos
    {
        [DrawGizmo(GizmoType.Selected | GizmoType.NonSelected)]
        private static void DrawSegment(RoadSegment segment, GizmoType gizmoType)
        {
            Color previousColor = Handles.color;
            if (segment.CenterlineKnots.Count > 1)
            {
                var splinePoints = new Vector3[64];
                for (int i = 0; i < splinePoints.Length; i++)
                    splinePoints[i] = segment.transform.TransformPoint(segment.EvaluateCenterline(i / (float)(splinePoints.Length - 1)));
                Handles.color = new Color(0.05f, 0.65f, 1f, 0.85f);
                Handles.DrawAAPolyLine(3f, splinePoints);

                foreach (RoadLane lane in segment.GetLanes())
                    RoadSegmentTool.DrawLane(lane);
            }
            Handles.color = previousColor;
        }

        [DrawGizmo(GizmoType.Selected | GizmoType.NonSelected)]
        private static void DrawConnection(RoadLaneConnection connection, GizmoType gizmoType)
        {
            if (connection.Waypoints.Count < 2) return;
            RoadJunction junction = connection.GetComponentInParent<RoadJunction>();
            if (junction == null || !junction.ShowMovementPaths) return;

            Color oldColor = Handles.color;
            RoadJunctionController controller = junction != null ? junction.GetComponent<RoadJunctionController>() : null;
            if (!connection.IsMovementEnabled)
                Handles.color = new Color(0.55f, 0.55f, 0.55f, 0.5f);
            else if (connection.ConnectorIsStale || !connection.HasGeneratedConnector)
                Handles.color = new Color(1f, 0.55f, 0.12f, 0.95f);
            else if (controller != null && junction.ControlMode == RoadJunctionControlMode.TrafficLights && Application.isPlaying)
            {
                Handles.color = controller.GetStateFor(connection) switch
                {
                    TrafficSignalState.Green => new Color(0.15f, 1f, 0.4f, 0.95f),
                    TrafficSignalState.Yellow => new Color(1f, 0.8f, 0.12f, 0.95f),
                    _ => new Color(1f, 0.25f, 0.22f, 0.9f)
                };
            }
            else if (controller != null && junction.ControlMode == RoadJunctionControlMode.TrafficLights &&
                     controller.GetAssignedPhaseIndex(connection) >= 0)
                Handles.color = new Color(0.15f, 0.85f, 0.45f, 0.9f);
            else
            {
                Handles.color = new Color(0.65f, 0.4f, 0.95f, 0.72f);
            }
            for (int i = 0; i + 1 < connection.Waypoints.Count; i++)
            {
                Vector3 start = connection.GetWorldPosition(i);
                Vector3 end = connection.GetWorldPosition(i + 1);
                Handles.DrawAAPolyLine(3f, start, end);
                if (i % 2 == 0)
                {
                    Vector3 forward = (end - start).normalized;
                    Vector3 center = Vector3.Lerp(start, end, 0.7f) + Vector3.up * 0.06f;
                    RoadSegmentTool.DrawDirectionArrow(center, forward, Handles.color);
                }
            }
            Handles.color = oldColor;
        }

        [DrawGizmo(GizmoType.Selected)]
        private static void DrawJunction(RoadJunction junction, GizmoType gizmoType)
        {
            Color oldColor = Handles.color;
            Handles.color = new Color(1f, 0.5f, 0.05f, 0.5f);
            Handles.DrawWireDisc(junction.transform.position, Vector3.up, junction.ConnectionRadius);
            foreach (RoadMovementConflict conflict in junction.MovementConflicts)
            {
                if (conflict == null || conflict.rule != RoadMovementConflictRule.Conflict ||
                    conflict.first == null || conflict.second == null) continue;
                Vector3 center = conflict.zoneCenter + Vector3.up * 0.2f;
                float size = HandleUtility.GetHandleSize(center);
                Handles.color = new Color(1f, 0.18f, 0.12f, 0.9f);
                Handles.DrawWireDisc(center, Vector3.up, Mathf.Max(0.55f, size * 0.08f));
                Handles.DrawSolidDisc(center, Vector3.up, Mathf.Max(0.12f, size * 0.025f));
            }
            Handles.color = oldColor;
        }

        [DrawGizmo(GizmoType.Selected)]
        private static void DrawJunctionSignal(RoadJunctionController controller, GizmoType gizmoType)
        {
            Color color = controller.State switch
            {
                WrldCity.Traffic.TrafficSignalState.Green => Color.green,
                WrldCity.Traffic.TrafficSignalState.Yellow => Color.yellow,
                _ => Color.red
            };
            Vector3 labelPosition = controller.transform.position + Vector3.up * 2f;
            Handles.color = color;
            Handles.SphereHandleCap(0, labelPosition, Quaternion.identity,
                HandleUtility.GetHandleSize(labelPosition) * 0.18f, EventType.Repaint);
            string phase = controller.ActivePhaseIndex >= 0 &&
                           controller.ActivePhaseIndex < controller.Phases.Count
                ? controller.Phases[controller.ActivePhaseIndex]?.phaseName ?? "Phase"
                : "No phases";
            Handles.Label(labelPosition + Vector3.up * HandleUtility.GetHandleSize(labelPosition) * 0.2f,
                $"{phase}: {controller.State}");
        }
    }
}
