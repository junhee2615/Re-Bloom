using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>컷씬 시작 시 한 번만 곡선 후보와 패널 시야를 평가한다. 환경은 변경하지 않는다.</summary>
public sealed class RootDiscoveryPath : MonoBehaviour
{
    [SerializeField] private RectTransform lineOfSightTarget;
    [SerializeField] private Transform rootSightTarget;
    [SerializeField, Min(0f)] private float minimumClearance = .12f;
    [SerializeField, Min(.5f)] private float detourRange = 8f;
    [SerializeField, Range(1, 5)] private int detourSteps = 4;
    [SerializeField, Range(.05f, .5f)] private float sampleSpacing = .2f;
    [SerializeField] private Transform[] optionalWaypoints = Array.Empty<Transform>();
    [SerializeField] private Renderer[] ignoredRenderers = Array.Empty<Renderer>();
    [SerializeField] private bool checkUncollidedMeshes = true;
    [SerializeField, Min(.1f)] private float minimumOccluderSize = .5f;
    [SerializeField] private bool showDebug = true;

    public sealed class Route
    {
        public string name;
        public Vector3[] points;
        public float[] distances;
        public float travelFraction = 1f;
        public float length, rotationDegrees, peakAngularSlope, occlusion, score;
        public Quaternion startRotation, finalRotation, reachableRotation;
        public Quaternion PlaybackRotation(float time) => startRotation;
        public Vector3 target, control;
        public Vector3 Position(float fraction)
        {
            if (length < .00001f) return points[0];
            float d = Mathf.Clamp01(fraction) * length;
            int low = 0, high = distances.Length - 1;
            while (high - low > 1) { int mid = (low + high) / 2; if (distances[mid] < d) low = mid; else high = mid; }
            float span = distances[high] - distances[low];
            float u = span > 0f ? (d - distances[low]) / span : 1f;
            float t = (low + u) / (points.Length - 1);
            return (1f-t)*(1f-t)*points[0] + 2f*(1f-t)*t*control + t*t*points[points.Length-1];
        }
        public Quaternion Rotation(float fraction)
        {
            return startRotation;
        }
    }

    private struct SightRay { public Vector3 from, to; public bool clear; }
    private readonly List<Bounds> visualBounds = new List<Bounds>();
    private readonly List<Vector3> collisions = new List<Vector3>();
    private readonly List<Vector3> controls = new List<Vector3>();
    private readonly List<SightRay> sightRays = new List<SightRay>();
    private readonly RaycastHit[] hits = new RaycastHit[48];
    private readonly Collider[] overlaps = new Collider[48];
    private readonly Vector3[] targetPoints = new Vector3[5];
    private readonly Vector3[] rootPoints = new Vector3[5];
    private readonly Vector3[] corners = new Vector3[4];
    private Terrain[] terrains;
    private Transform localRig;
    private LayerMask layers;
    private float radius;
    private Vector3 start, end;
    private float travelDuration, movementSpeed, verticalViewTangent, horizontalViewTangent;
    public Route Selected { get; private set; }
    public int ProxyCount => visualBounds.Count;
    public int CandidateCount { get; private set; }
    public int SafeCandidateCount { get; private set; }
    public bool FinalVisible { get; private set; }

    public Vector3 GetFocusPosition(Vector3 fallback)
    {
        if (lineOfSightTarget == null) return fallback;
        Vector3 panelCenter = lineOfSightTarget.TransformPoint(lineOfSightTarget.rect.center);
        return rootSightTarget != null ? Vector3.Lerp(panelCenter, rootSightTarget.position, .25f) : panelCenter;
    }

    private bool Ignore(Transform t)
    {
        return (localRig != null && t.IsChildOf(localRig)) || t.GetComponentInParent<NetworkPlayer>() != null ||
            (lineOfSightTarget != null && t.IsChildOf(lineOfSightTarget));
    }

    private void Prepare(Vector3 from, Vector3 destination, Transform rig, LayerMask mask, float cameraRadius, float duration = 6.5f, float speed = 9f, float angularSpeed = 60f)
    {
        start = from; end = destination; localRig = rig; layers = mask;
        radius = cameraRadius + minimumClearance;
        terrains = Terrain.activeTerrains;
        visualBounds.Clear(); collisions.Clear(); controls.Clear(); sightRays.Clear();
        if (lineOfSightTarget != null)
        {
            lineOfSightTarget.GetWorldCorners(corners);
            targetPoints[0] = (corners[0] + corners[2]) * .5f;
            for (int i = 0; i < 4; i++) targetPoints[i + 1] = Vector3.Lerp(targetPoints[0], corners[i], .65f);
        }
        else for (int i = 0; i < targetPoints.Length; i++) targetPoints[i] = destination;
        if (rootSightTarget != null)
        {
            // Sample the sparkle's perimeter, not only the center inside the stump.
            ParticleSystem particles = rootSightTarget.GetComponent<ParticleSystem>();
            Vector3 half = particles != null ? particles.shape.scale * .5f : new Vector3(.5f, .1f, .5f);
            rootPoints[0] = rootSightTarget.position + Vector3.up * .2f;
            rootPoints[1] = rootSightTarget.TransformPoint(new Vector3(half.x, .2f, 0f));
            rootPoints[2] = rootSightTarget.TransformPoint(new Vector3(-half.x, .2f, 0f));
            rootPoints[3] = rootSightTarget.TransformPoint(new Vector3(0f, .2f, half.z));
            rootPoints[4] = rootSightTarget.TransformPoint(new Vector3(0f, .2f, -half.z));
        }
        if (!checkUncollidedMeshes) return;
        Bounds region = new Bounds(from, Vector3.zero); region.Encapsulate(destination); region.Encapsulate(targetPoints[0]);
        region.Expand(detourRange * 4f + 2f);
        foreach (MeshRenderer renderer in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (!renderer.enabled || Ignore(renderer.transform) || (layers.value & (1 << renderer.gameObject.layer)) == 0 ||
                renderer.GetComponentInParent<Canvas>(true) != null || Array.IndexOf(ignoredRenderers, renderer) >= 0) continue;
            Bounds b = renderer.bounds;
            if (!region.Intersects(b) || b.size.magnitude < minimumOccluderSize || b.size.magnitude > 100f) continue;
            bool opaque = false;
            foreach (Material material in renderer.sharedMaterials)
                if (material != null && material.renderQueue <= 2500 && !material.shader.name.Contains("Depth Prime")) opaque = true;
            if (!opaque) continue;
            MeshFilter mesh = renderer.GetComponent<MeshFilter>();
            bool covered = false;
            foreach (Collider c in renderer.GetComponentsInParent<Collider>())
            {
                if (!c.enabled || c.isTrigger) continue;
                MeshCollider mc = c as MeshCollider;
                if ((mc != null && mesh != null && mc.sharedMesh == mesh.sharedMesh) ||
                    (c is BoxCollider && c.bounds.Contains(b.min) && c.bounds.Contains(b.max))) { covered = true; break; }
            }
            if (!covered) visualBounds.Add(b);
        }
    }

    public bool PositionBlocked(Vector3 p)
    {
        if (terrains != null) foreach (Terrain terrain in terrains)
        {
            if (terrain == null || !terrain.isActiveAndEnabled) continue;
            Vector3 local = p - terrain.transform.position; Vector3 size = terrain.terrainData.size;
            if (local.x >= 0 && local.x <= size.x && local.z >= 0 && local.z <= size.z &&
                p.y < terrain.SampleHeight(p) + terrain.transform.position.y + radius) return true;
        }
        int count = Physics.OverlapSphereNonAlloc(p, radius, overlaps, layers, QueryTriggerInteraction.Ignore);
        if (count == overlaps.Length) return true;
        for (int i = 0; i < count; i++) if (!Ignore(overlaps[i].transform)) return true;
        foreach (Bounds b in visualBounds) { Bounds expanded = b; expanded.Expand(radius * 2f); if (expanded.Contains(p)) return true; }
        return false;
    }

    public bool SegmentBlocked(Vector3 a, Vector3 b)
    {
        if (PositionBlocked(a) || PositionBlocked(b)) return true;
        Vector3 delta = b - a; float distance = delta.magnitude;
        if (distance < .00001f) return false;
        int count = Physics.SphereCastNonAlloc(a, radius, delta / distance, hits, distance, layers, QueryTriggerInteraction.Ignore);
        if (count == hits.Length) return true;
        for (int i = 0; i < count; i++) if (!Ignore(hits[i].transform)) return true;
        return BoundsHit(a, b, radius);
    }

    private bool BoundsHit(Vector3 a, Vector3 b, float expansion)
    {
        float distance = Vector3.Distance(a, b);
        if (distance < .00001f) return false;
        Ray ray = new Ray(a, (b - a) / distance);
        foreach (Bounds bounds in visualBounds)
        {
            Bounds test = bounds; test.Expand(expansion * 2f);
            if (test.Contains(a) || (test.IntersectRay(ray, out float d) && d < distance)) return true;
        }
        return false;
    }

    private bool ClearRay(Vector3 a, Vector3 b)
    {
        float distance = Vector3.Distance(a, b);
        if (distance < .001f) return true;
        int count = Physics.RaycastNonAlloc(a, (b - a) / distance, hits, Mathf.Max(0f, distance - .03f), layers, QueryTriggerInteraction.Ignore);
        if (count == hits.Length) return false;
        for (int i = 0; i < count; i++) if (!Ignore(hits[i].transform)) return false;
        return !BoundsHit(a, b, 0f);
    }

    public int VisiblePoints(Vector3 position, bool record = false)
    {
        int visible = 0;
        for (int i = 0; i < targetPoints.Length; i++)
        {
            bool clear = ClearRay(position, targetPoints[i]);
            if (clear) visible++;
            if (record) sightRays.Add(new SightRay { from = position, to = targetPoints[i], clear = clear });
        }
        return visible;
    }

    public bool FinalSightClear(Vector3 position)
    {
        return ClearRay(position, targetPoints[0]) && VisiblePoints(position) >= 4;
    }

    private bool InView(Vector3 position, Quaternion rotation, Vector3 target)
    {
        Vector3 view = Quaternion.Inverse(rotation) * (target - position);
        return view.z > .03f && Mathf.Abs(view.x) <= view.z * horizontalViewTangent &&
            Mathf.Abs(view.y) <= view.z * verticalViewTangent;
    }

    public int VisiblePointsInView(Vector3 position, Quaternion rotation)
    {
        int visible = 0;
        foreach (Vector3 target in targetPoints)
            if (InView(position, rotation, target) && ClearRay(position, target)) visible++;
        return visible;
    }

    public bool RootVisibleInView(Vector3 position, Quaternion rotation)
    {
        if (rootSightTarget == null) return true;
        foreach (Vector3 target in rootPoints)
            if (InView(position, rotation, target) && ClearRay(position, target)) return true;
        return false;
    }

    private Route Build(string name, Vector3 control, Quaternion initialRotation, Quaternion finalRotation)
    {
        CandidateCount++;
        controls.Add(control);
        int count = Mathf.Clamp(Mathf.CeilToInt((Vector3.Distance(start, control) + Vector3.Distance(control, end)) / sampleSpacing), 16, 256);
        Route route = new Route { name = name, points = new Vector3[count + 1], distances = new float[count + 1],
            startRotation = initialRotation, finalRotation = finalRotation, target = targetPoints[0], control = control };
        for (int i = 0; i <= count; i++)
        {
            float t = (float)i / count;
            Vector3 p = (1f - t) * (1f - t) * start + 2f * (1f - t) * t * control + t * t * end;
            route.points[i] = p;

            if (i > 0) route.length += Vector3.Distance(route.points[i - 1], p);
            route.distances[i] = route.length;
        }

        route.travelFraction = Mathf.Min(1f, movementSpeed * travelDuration / (1.5f * Mathf.Max(.00001f, route.length)));
        // Approaching the authored end can move the panel off screen with a fixed
        // heading. Prefer the furthest equally visible safe point on this same curve.
        float budgetFraction = route.travelFraction;
        float bestVisibilityCost = float.PositiveInfinity;
        for (int i = 1; i <= 12; i++)
        {
            float fraction = budgetFraction * i / 12f;
            Vector3 p = route.Position(fraction);
            if (PositionBlocked(p)) continue;
            float cost = (5 - VisiblePointsInView(p, initialRotation)) * 8f +
                (RootVisibleInView(p, initialRotation) ? 0f : 8f);
            if (cost <= bestVisibilityCost)
            {
                bestVisibilityCost = cost;
                route.travelFraction = fraction;
            }
        }
        Vector3 reachable = route.Position(route.travelFraction);
        Vector3 previousPosition = start;
        int samples = Mathf.Max(16, Mathf.CeilToInt(route.length * route.travelFraction / sampleSpacing));
        for (int i = 1; i <= samples; i++)
        {
            Vector3 p = route.Position(route.travelFraction * i / samples);
            if (SegmentBlocked(previousPosition, p)) { collisions.Add(p); return null; }
            previousPosition = p;
        }
        SafeCandidateCount++;
        route.reachableRotation = initialRotation;
        // Score what is actually on screen with a fixed heading, including the root
        // carrying the sparkle. Side views are acceptable; no panel-normal alignment.
        float lateral = 0f, height = 0f, bending = 0f;
        Vector3 previousDirection = Vector3.zero;
        for (int i = 1; i <= 12; i++)
        {
            float q = i / 12f;
            Vector3 p = route.Position(route.travelFraction * q);
            route.occlusion += (5 - VisiblePointsInView(p, initialRotation)) / 5f * (.25f + q);
            if (!RootVisibleInView(p, initialRotation)) route.occlusion += (.25f + q) * .5f;
            Vector3 corridor = end - start;
            float along = corridor.sqrMagnitude > .00001f ?
                Mathf.Clamp01(Vector3.Dot(p - start, corridor) / corridor.sqrMagnitude) : 0f;
            Vector3 chordPoint = Vector3.Lerp(start, end, along);
            lateral = Mathf.Max(lateral, Vector3.ProjectOnPlane(p - chordPoint, Vector3.up).magnitude);
            height = Mathf.Max(height, Mathf.Abs(p.y - chordPoint.y));
            Vector3 step = p - route.Position(route.travelFraction * (i - 1) / 12f);
            if (previousDirection.sqrMagnitude > .00001f && step.sqrMagnitude > .00001f)
                bending += Vector3.Angle(previousDirection, step);
            previousDirection = step;
        }
        float travelled = route.length * route.travelFraction;
        float excessLength = Mathf.Max(0f, travelled - Vector3.Distance(start, reachable));
        float fullDetour = Mathf.Max(0f, route.length - Vector3.Distance(start, end));
        route.score = route.length + excessLength * 1.5f + fullDetour * .75f + lateral * 2f + bending * .05f + height * 6f +
            route.occlusion * 2f + (5 - VisiblePointsInView(reachable, initialRotation)) * 8f +
            (RootVisibleInView(reachable, initialRotation) ? 0f : 8f);
        return route;
    }

    public Route Plan(Vector3 from, Quaternion initialRotation, Vector3 destination, Quaternion finalRotation,
        Transform rig, LayerMask mask, float cameraRadius, float duration = 6.5f, float speed = 9f, float angularSpeed = 60f,
        float verticalFov = 60f, float aspect = 1.5f)
    {
        travelDuration = Mathf.Max(.1f, duration); movementSpeed = Mathf.Max(.01f, speed);
        verticalViewTangent = Mathf.Tan(Mathf.Clamp(verticalFov, 1f, 179f) * .5f * Mathf.Deg2Rad) * .95f;
        horizontalViewTangent = verticalViewTangent * Mathf.Max(.01f, aspect);
        Prepare(from, destination, rig, mask, cameraRadius);
        Selected = null; CandidateCount = SafeCandidateCount = 0;
        FinalVisible = FinalSightClear(destination);

        Vector3 middle = (from + destination) * .5f;
        Vector3 direction = Vector3.ProjectOnPlane(destination - from, Vector3.up).normalized;
        if (direction.sqrMagnitude < .01f) direction = Vector3.forward;
        Vector3 side = Vector3.Cross(Vector3.up, direction);
        var candidates = new List<Route> { Build("Straight", middle, initialRotation, finalRotation) };
        if (detourRange / detourSteps > 1f)
        {
            candidates.Add(Build("Left Close", middle - side * 1.5f, initialRotation, finalRotation));
            candidates.Add(Build("Right Close", middle + side * 1.5f, initialRotation, finalRotation));
        }
        for (int i = 1; i <= detourSteps; i++)
        {
            float offset = 2f * detourRange * i / detourSteps;
            candidates.Add(Build("Left " + i, middle - side * offset, initialRotation, finalRotation));
            candidates.Add(Build("Right " + i, middle + side * offset, initialRotation, finalRotation));
        }
        foreach (Transform waypoint in optionalWaypoints)
            if (waypoint != null) candidates.Add(Build(waypoint.name, 2f * waypoint.position - middle, initialRotation, finalRotation));
        foreach (Route candidate in candidates)
            if (candidate != null && (Selected == null || candidate.score < Selected.score)) Selected = candidate;
        if (Selected != null)
            for (int i = 0; i <= 8; i++) VisiblePoints(Selected.Position(Selected.travelFraction * i / 8f), true);
        return Selected;
    }

    private void OnDrawGizmosSelected()
    {
#if UNITY_EDITOR
        if (!showDebug || UnityEditor.SceneView.currentDrawingSceneView == null) return;
        Gizmos.color = Color.cyan; Gizmos.DrawWireSphere(start, .15f);
        Gizmos.color = Color.magenta; Gizmos.DrawWireSphere(end, .15f);
        Gizmos.color = Color.yellow; foreach (Vector3 control in controls) Gizmos.DrawWireSphere(control, .1f);
        Gizmos.color = Color.red; foreach (Vector3 p in collisions) Gizmos.DrawWireSphere(p, radius);
        Gizmos.color = new Color(1f,.7f,0f,.25f); foreach (Bounds b in visualBounds) Gizmos.DrawWireCube(b.center,b.size);
        if (Selected != null) { Gizmos.color = Color.green; for (int i=1;i<Selected.points.Length;i++) Gizmos.DrawLine(Selected.points[i-1],Selected.points[i]); }
        foreach (SightRay ray in sightRays) { Gizmos.color=ray.clear?new Color(0,1,0,.3f):new Color(1,0,0,.3f); Gizmos.DrawLine(ray.from,ray.to); }
#endif
    }
}
