using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ValheimNewUI;

internal sealed class EquipmentSparks : MonoBehaviour
{
    private const float ArcDuration = 0.19f;
    private const float MinimumTrailSpeed = 1.7f;
    private const float EffectDistance = 36f;
    private const float GlowDistance = 18f;

    private readonly List<Vector3> vertices = new();
    private Renderer surface;
    private SkinnedMeshRenderer skinned;
    private Mesh bakedMesh;
    private int[] triangles;
    private Bounds fallback;
    private float sampleRadiusSquared;
    private System.Random random;
    private Transform player, anchor;
    private ParticleSystem sparks;
    private LineRenderer arc, arcHalo;
    private Vector3[] arcPoints;
    private Light glow;
    private Color color;
    private bool gold;
    private Vector3 previousPosition, sampleCenter;
    private float sparkCount, nextArc, arcUntil;

    internal void Initialize(Transform player, Transform anchor, Renderer surface, Bounds fallback, float sampleRadius,
        Material sparkMaterial, Material arcMaterial, Color color, bool gold)
    {
        this.player = player;
        this.anchor = anchor;
        this.surface = surface;
        this.fallback = fallback;
        sampleRadiusSquared = sampleRadius * sampleRadius;
        this.color = color;
        this.gold = gold;
        random = new System.Random(GetInstanceID());
        previousPosition = player.position;

        skinned = surface as SkinnedMeshRenderer;
        if (skinned && skinned.sharedMesh)
        {
            bakedMesh = new Mesh { name = "NewUI_EquipmentPose" };
        }
        else if (surface && surface.TryGetComponent<MeshFilter>(out var filter)
            && filter.sharedMesh && filter.sharedMesh.isReadable)
        {
            filter.sharedMesh.GetVertices(vertices);
            triangles = filter.sharedMesh.triangles;
        }

        sparks = CreateParticles(sparkMaterial);
        if (gold)
        {
            arcPoints = new Vector3[7];
            arcHalo = CreateArc("NewUI_ArcHalo", arcMaterial, 0.064f);
            arc = CreateArc("NewUI_ArcCore", arcMaterial, 0.023f);
            nextArc = Time.time + Range(0.08f, 0.72f);
        }

        glow = CreateChild("Glow").AddComponent<Light>();
        glow.type = LightType.Point;
        glow.renderMode = gold ? LightRenderMode.ForcePixel : LightRenderMode.ForceVertex;
        glow.color = color;
        glow.intensity = gold ? 1.65f : 0.42f;
        glow.range = gold ? 1.35f : 0.74f;
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || !anchor) return;
        var position = player.position;
        var movement = position - previousPosition;
        previousPosition = position;
        // Clear the old world trail when a teleport or a network correction relocates the player.
        bool relocated = movement.sqrMagnitude >= 1.8f * 1.8f;
        if (relocated) sparks.Clear(false);
        float rise = Mathf.Abs(movement.y);
        movement.y = 0f;
        float distance = movement.magnitude;

        var camera = GameCamera.instance;
        var view = camera ? camera.transform.position : position + player.forward * 3f;
        float viewDistance = (position - view).sqrMagnitude;
        if (relocated || viewDistance >= EffectDistance * EffectDistance)
        {
            glow.enabled = false;
            if (arc) arc.enabled = arcHalo.enabled = false;
            return;
        }

        sampleCenter = anchor.TransformPoint(fallback.center);
        UpdateGlow(view, viewDistance);

        bool moving = distance >= MinimumTrailSpeed * dt && rise <= distance + 0.04f;
        sparkCount += (gold ? 35f : 3.8f) * dt;
        if (moving) sparkCount += (gold ? 4.5f : 1.6f) * distance;
        int emissions = Mathf.Min((int)sparkCount, 6);
        sparkCount -= (int)sparkCount;

        float now = Time.time;
        bool startArc = arc && now >= nextArc;
        if (emissions > 0 || startArc)
        {
            UpdatePose();
            for (int i = 0; i < emissions; i++) Emit();
            if (startArc) StartArc(now);
        }

        if (!arc || !arc.enabled) return;
        float fade = Mathf.Clamp01((arcUntil - now) / ArcDuration);
        arc.enabled = arcHalo.enabled = fade > 0f;
        arc.widthMultiplier = 0.023f * fade;
        arcHalo.widthMultiplier = 0.064f * fade;
        var halo = color;
        halo.a = 0.48f * fade;
        arcHalo.startColor = arcHalo.endColor = halo;
    }

    private void UpdateGlow(Vector3 view, float viewDistance)
    {
        var bounds = surface ? surface.bounds : new Bounds(sampleCenter, fallback.size);
        glow.enabled = viewDistance < GlowDistance * GlowDistance && IsNearEquipment(bounds.center)
            && (!surface || (surface.enabled && surface.gameObject.activeInHierarchy));
        if (!glow.enabled) return;

        // A light inside the mesh barely reaches its outward-facing surfaces.
        float offset = Mathf.Clamp(bounds.extents.magnitude * 0.63f, 0.16f, 0.40f);
        glow.transform.position = bounds.center + (view - bounds.center).normalized * offset;
    }

    private void UpdatePose()
    {
        if (!skinned || !bakedMesh || !skinned.enabled || !skinned.gameObject.activeInHierarchy) return;
        // Valheim's equipment renderers use import scale on their transforms. The compensated
        // bake lets TransformPoint apply that scale once, along with rotation and translation.
        skinned.BakeMesh(bakedMesh, true);
        bakedMesh.GetVertices(vertices);
        triangles ??= bakedMesh.triangles;
    }

    private bool TrySample(out Vector3 point, out Vector3 normal)
    {
        point = normal = default;
        if (surface && (!surface.enabled || !surface.gameObject.activeInHierarchy)) return false;
        if (surface && triangles is { Length: >= 3 } && vertices.Count > 0)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (TrySampleTriangle(out point, out normal)) return true;
            }
            return false;
        }
        if (skinned) return false;

        // Texture-only equipment has no model. An unreadable rigid mesh can use its own bounds.
        var fromCenter = new Vector3(Range(-1f, 1f), Range(-1f, 1f), Range(-1f, 1f)).normalized;
        var frame = surface ? surface.transform : anchor;
        var box = surface ? surface.localBounds : fallback;
        normal = (frame.TransformPoint(box.center + fromCenter) - frame.TransformPoint(box.center)).normalized;
        point = frame.TransformPoint(box.center + Vector3.Scale(box.extents, fromCenter));
        return IsNearEquipment(point);
    }

    private bool TrySampleTriangle(out Vector3 point, out Vector3 normal)
    {
        int triangle = random.Next(triangles.Length / 3) * 3;
        var frame = surface.transform;
        var a = vertices[triangles[triangle]];
        var edge1 = vertices[triangles[triangle + 1]] - a;
        var edge2 = vertices[triangles[triangle + 2]] - a;
        float u = Range(0f, 1f), v = Range(0f, 1f);
        if (u + v > 1f)
        {
            u = 1f - u;
            v = 1f - v;
        }

        point = frame.TransformPoint(a + edge1 * u + edge2 * v);
        normal = Vector3.Cross(frame.TransformVector(edge1), frame.TransformVector(edge2)).normalized;
        if (Vector3.Dot(point - sampleCenter, normal) < 0f) normal = -normal;
        return IsNearEquipment(point);
    }

    private bool IsNearEquipment(Vector3 point) =>
        (point - sampleCenter).sqrMagnitude <= sampleRadiusSquared &&
        (point - player.position - Vector3.up).sqrMagnitude <= 2.5f * 2.5f;

    private void Emit()
    {
        if (!TrySample(out var point, out var normal)) return;
        sparks.Emit(new ParticleSystem.EmitParams
        {
            position = point + normal * 0.025f,
            velocity = normal * Range(0.06f, gold ? 0.20f : 0.14f) + Vector3.up * 0.10f,
        }, 1);
    }

    private void StartArc(float now)
    {
        nextArc = now + Range(0.42f, 0.90f);
        if (!TrySample(out var start, out var normal) || !TrySample(out var target, out _)) return;
        var end = target - start;
        if (end.sqrMagnitude < 0.04f) end += Vector3.up * 0.18f + normal * 0.12f;
        end = Vector3.ClampMagnitude(end, 0.62f);
        var side = Vector3.Cross(end, normal).normalized;
        for (int i = 0; i < arcPoints.Length; i++)
        {
            float t = i / (arcPoints.Length - 1f);
            float peak = Mathf.Sin(t * Mathf.PI);
            var offset = (side * Range(-0.09f, 0.09f) + normal * Range(0.02f, 0.13f)) * peak;
            arcPoints[i] = start + end * t + offset;
        }
        arc.SetPositions(arcPoints);
        arcHalo.SetPositions(arcPoints);
        arc.enabled = arcHalo.enabled = true;
        arcUntil = now + ArcDuration;
    }

    private ParticleSystem CreateParticles(Material material)
    {
        var system = gameObject.AddComponent<ParticleSystem>();
        var main = system.main;
        main.playOnAwake = false;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Shape;
        main.maxParticles = gold ? 48 : 12;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.38f, gold ? 0.70f : 0.57f);
        main.startSize = gold ? new ParticleSystem.MinMaxCurve(0.060f, 0.132f)
            : new ParticleSystem.MinMaxCurve(0.067f, 0.102f);
        var highlight = Color.Lerp(color, new Color(1f, 0.96f, 0.76f), gold ? 0.68f : 0.28f);
        main.startColor = new ParticleSystem.MinMaxGradient(color, highlight);

        var emission = system.emission;
        emission.enabled = false;
        var shape = system.shape;
        shape.enabled = false;
        var size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.15f));
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0.36f, 0f), new GradientAlphaKey(1f, 0.14f),
                new GradientAlphaKey(0.92f, 0.52f), new GradientAlphaKey(0f, 1f) });
        var overLife = system.colorOverLifetime;
        overLife.enabled = true;
        overLife.color = fade;

        var renderer = GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return system;
    }

    private LineRenderer CreateArc(string name, Material material, float width)
    {
        var line = CreateChild(name).AddComponent<LineRenderer>();
        line.sharedMaterial = material;
        line.positionCount = arcPoints.Length;
        line.useWorldSpace = true;
        line.widthMultiplier = width;
        line.widthCurve = new AnimationCurve(new Keyframe(0f, 0.10f), new Keyframe(0.24f, 1f),
            new Keyframe(0.76f, 1f), new Keyframe(1f, 0.08f));
        line.startColor = line.endColor = new Color(1f, 0.98f, 0.78f);
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.enabled = false;
        return line;
    }

    private GameObject CreateChild(string name)
    {
        var child = new GameObject(name) { layer = gameObject.layer };
        child.transform.SetParent(transform, false);
        return child;
    }

    private float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);

    private void OnEnable() => sparks.Play(false);

    private void OnDestroy()
    {
        if (bakedMesh) Destroy(bakedMesh);
    }
}
