using System.Collections.Generic;
using UnityEngine;

namespace ValheimNewUI;

internal sealed class HeldWeaponHaze : MonoBehaviour
{
    // Keep the smoke sprites close to the size of the sword's native haze.
    private const float EmitterWorldScale = 0.32f;
    private readonly List<Mesh> meshes = new(2);
    private readonly List<ParticleIntensityScaler> emitters = new(2);
    private readonly List<ParticleSystem> systems = new(2);

    internal void Initialize(SkinnedMeshRenderer blades, ParticleIntensityScaler template, int quality)
    {
        var bones = blades.bones;
        var weights = blades.sharedMesh.boneWeights;
        if (weights.Length == 0) return;

        // The imported equipment meshes can be unreadable. Bake once to get their posed vertices.
        var pose = new Mesh();
        blades.BakeMesh(pose, true);
        var vertices = pose.vertices;
        var indices = pose.triangles;
        Destroy(pose);
        if (weights.Length != vertices.Length) return;

        var meshToWorld = blades.transform.localToWorldMatrix;
        for (int boneIndex = 0; boneIndex < bones.Length; boneIndex++)
        {
            var hand = bones[boneIndex];
            if (!hand || hand.name is not ("LeftHand" or "RightHand")) continue;
            float handScale = Mathf.Abs(hand.lossyScale.x);
            if (handScale <= Mathf.Epsilon) continue;

            float emitterScale = EmitterWorldScale / handScale;
            var meshToHand = hand.worldToLocalMatrix * meshToWorld;
            var shapeMesh = CreateBladeMesh(vertices, indices, weights, meshToHand, boneIndex, emitterScale);
            if (!shapeMesh) continue;
            meshes.Add(shapeMesh);
            CreateEmitter(template, hand, shapeMesh, emitterScale, quality);
        }
    }

    private static Mesh CreateBladeMesh(Vector3[] sourceVertices, int[] sourceIndices, BoneWeight[] weights,
        Matrix4x4 meshToHand, int hand, float emitterScale)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        var mapped = new int[sourceVertices.Length];
        for (int i = 0; i < sourceVertices.Length; i++)
        {
            if (weights[i].boneIndex0 != hand || weights[i].weight0 < 0.99f) continue;
            // Both blades share a skinned mesh, but each blade is rigidly weighted to one hand.
            mapped[i] = vertices.Count + 1;
            vertices.Add(meshToHand.MultiplyPoint3x4(sourceVertices[i]) / emitterScale);
        }

        for (int i = 0; i < sourceIndices.Length; i += 3)
        {
            int a = mapped[sourceIndices[i]];
            int b = mapped[sourceIndices[i + 1]];
            int c = mapped[sourceIndices[i + 2]];
            if (a == 0 || b == 0 || c == 0) continue;
            triangles.Add(a - 1);
            triangles.Add(b - 1);
            triangles.Add(c - 1);
        }
        if (triangles.Count == 0) return null;

        var mesh = new Mesh { name = "NewUI_HazeBlade" };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        return mesh;
    }

    private void CreateEmitter(ParticleIntensityScaler template, Transform hand, Mesh mesh, float emitterScale, int quality)
    {
        var emitter = Instantiate(template, hand, false);
        emitters.Add(emitter);
        emitter.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        emitter.transform.localScale = Vector3.one * emitterScale;
        foreach (var light in emitter.GetComponentsInChildren<Light>())
            light.enabled = false;
        foreach (var field in emitter.GetComponentsInChildren<ParticleSystemForceField>())
            field.enabled = false;

        var emitterSystems = emitter.GetComponentsInChildren<ParticleSystem>();
        foreach (var particles in emitterSystems)
        {
            particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            particles.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            particles.transform.localScale = Vector3.one;
            var shape = particles.shape;
            shape.shapeType = ParticleSystemShapeType.Mesh;
            shape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
            shape.mesh = mesh;
            shape.position = Vector3.zero;
            shape.rotation = Vector3.zero;
            shape.scale = Vector3.one;
            var main = particles.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            var forces = particles.externalForces;
            forces.enabled = false;
            var lights = particles.lights;
            lights.enabled = false;
            systems.Add(particles);
        }
        emitter.SetQuality(quality);
        foreach (var particles in emitterSystems)
            particles.Play(false);
    }

    private void OnEnable()
    {
        foreach (var particles in systems)
            if (particles) particles.Play(false);
    }

    private void OnDisable()
    {
        foreach (var particles in systems)
            if (particles) particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    private void OnDestroy()
    {
        foreach (var emitter in emitters)
            if (emitter) Destroy(emitter.gameObject);
        foreach (var mesh in meshes)
            if (mesh) Destroy(mesh);
    }
}
