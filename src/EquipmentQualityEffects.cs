using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ValheimNewUI;

[HarmonyPatch]
internal sealed class EquipmentQualityEffects
{
    private enum Slot { Right, Left, RightBack, LeftBack, Shoulder, Chest, Legs, Helmet, Utility, Trinket }
    private const int Red = 1;
    private const int Gold = 2;
    private static readonly int ArmorTiers = "ValheimNewUI.ArmorEffectTiers".GetStableHashCode();
    private static readonly Dictionary<VisEquipment, EquipmentQualityEffects> Active = new();
    private static Material particleMaterial;
    private static Material arcMaterial;
    private static Texture2D particleTexture;

    private sealed class Effect
    {
        internal int Tier;
        internal object Model;
        internal GameObject Root;
        internal Renderer Surface;
    }

    private readonly VisEquipment equipment;
    private readonly Effect[] effects = new Effect[(int)Slot.Trinket + 1];

    private EquipmentQualityEffects(VisEquipment equipment) => this.equipment = equipment;

    private static int Tier(int quality) => quality >= 6 ? Gold : quality == 5 ? Red : 0;
    private static int ArmorTier(int tiers, Slot slot) => (tiers >> ArmorShift(slot)) & 3;
    private static int ArmorShift(Slot slot) => 2 * (slot - Slot.Chest);
    private static int Pack(ItemDrop.ItemData item, Slot slot) => Tier(item?.m_quality ?? 0) << ArmorShift(slot);

    private static bool IsUpgradeHaze(ParticleIntensityScaler scaler) =>
        scaler.name.StartsWith("UpgraderGlow", StringComparison.Ordinal);

    // Both attached and dropped weapons set quality on the native UpgraderGlow scaler.
    [HarmonyPatch(typeof(ParticleIntensityScaler), "EvaluateIntensityColor"), HarmonyPostfix]
    private static void TintUpgradeHaze(ParticleIntensityScaler __instance, float __0,
        int ___lastItemDropLevel, ref Color __result)
    {
        if (___lastItemDropLevel < 5 || __0 <= 0f || !IsUpgradeHaze(__instance)) return;
        var tint = ItemQualityBadge.Tint(___lastItemDropLevel == 5 ? 5 : 6);
        tint.a = __result.a;
        __result = tint;
    }

    [HarmonyPatch(typeof(VisEquipment), "AttachItem"), HarmonyPostfix]
    private static void RestoreHeldUpgradeHaze(VisEquipment __instance, int itemHash, bool backAttach, int quality,
        GameObject __result)
    {
        if (quality < 5 || backAttach || !__result || !__instance.m_isPlayer || __instance.m_isArmorStand) return;
        var blades = __result.GetComponentInChildren<SkinnedMeshRenderer>();
        if (!blades || !blades.sharedMesh || FindUpgradeHaze(__result.transform)) return;

        var prefab = ObjectDB.instance.GetItemPrefab(itemHash);
        if (!prefab) return;
        var template = FindUpgradeHaze(prefab.transform.Find("attach_back"), true)
            ?? FindUpgradeHaze(prefab.transform.Find("attach"), true);
        if (!template) return;

        __result.AddComponent<HeldWeaponHaze>().Initialize(blades, template, quality);
    }

    private static ParticleIntensityScaler FindUpgradeHaze(Transform root, bool includeInactive = false)
    {
        if (!root) return null;
        foreach (var scaler in root.GetComponentsInChildren<ParticleIntensityScaler>(includeInactive))
            if (IsUpgradeHaze(scaler)) return scaler;
        return null;
    }

    // The game already replicates weapon, shield and cape quality. Send only the missing armor tiers.
    [HarmonyPatch(typeof(Player), "SetupVisEquipment"), HarmonyPostfix]
    private static void PublishArmor(Player __instance, VisEquipment __0, ZNetView ___m_nview,
        ItemDrop.ItemData ___m_chestItem, ItemDrop.ItemData ___m_legItem, ItemDrop.ItemData ___m_helmetItem,
        ItemDrop.ItemData ___m_utilityItem, ItemDrop.ItemData ___m_trinketItem)
    {
        if (__0 != __instance.GetVisEquipment() || !___m_nview || !___m_nview.IsOwner()) return;
        var zdo = ___m_nview.GetZDO();
        int tiers = Pack(___m_chestItem, Slot.Chest) | Pack(___m_legItem, Slot.Legs)
            | Pack(___m_helmetItem, Slot.Helmet) | Pack(___m_utilityItem, Slot.Utility)
            | Pack(___m_trinketItem, Slot.Trinket);
        if (tiers != zdo.GetInt(ArmorTiers)) zdo.Set(ArmorTiers, tiers);
    }

    [HarmonyPatch(typeof(VisEquipment), "UpdateEquipmentVisuals"), HarmonyPostfix]
    private static void Refresh(VisEquipment __instance, ZNetView ___m_nview,
        int ___m_currentRightItemQuality, int ___m_currentLeftItemQuality,
        int ___m_currentRightBackItemQuality, int ___m_currentLeftBackItemQuality, int ___m_currentShoulderItemQuality,
        GameObject ___m_rightItemInstance, GameObject ___m_leftItemInstance,
        GameObject ___m_rightBackItemInstance, GameObject ___m_leftBackItemInstance,
        GameObject ___m_helmetItemInstance, List<GameObject> ___m_shoulderItemInstances,
        List<GameObject> ___m_chestItemInstances, List<GameObject> ___m_legItemInstances,
        List<GameObject> ___m_utilityItemInstances, List<GameObject> ___m_trinketItemInstances)
    {
        if (!__instance.m_isPlayer || __instance.m_isArmorStand || !___m_nview) return;
        var zdo = ___m_nview.GetZDO();
        if (zdo == null) return;

        int right = ___m_rightItemInstance ? Tier(___m_currentRightItemQuality) : 0;
        int left = ___m_leftItemInstance ? Tier(___m_currentLeftItemQuality) : 0;
        int rightBack = ___m_rightBackItemInstance ? Tier(___m_currentRightBackItemQuality) : 0;
        int leftBack = ___m_leftBackItemInstance ? Tier(___m_currentLeftBackItemQuality) : 0;
        int shoulder = ___m_shoulderItemInstances?.Count > 0 ? Tier(___m_currentShoulderItemQuality) : 0;
        int armor = zdo.GetInt(ArmorTiers);
        if ((right | left | rightBack | leftBack | shoulder | armor) == 0)
        {
            Forget(__instance);
            return;
        }

        if (!Active.TryGetValue(__instance, out var state))
            Active.Add(__instance, state = new EquipmentQualityEffects(__instance));

        state.UpdateSlot(Slot.Right, right, ___m_rightItemInstance);
        state.UpdateSlot(Slot.Left, left, ___m_leftItemInstance);
        state.UpdateSlot(Slot.RightBack, rightBack, ___m_rightBackItemInstance);
        state.UpdateSlot(Slot.LeftBack, leftBack, ___m_leftBackItemInstance);
        state.UpdateSlot(Slot.Shoulder, shoulder, models: ___m_shoulderItemInstances);
        state.UpdateSlot(Slot.Chest, ArmorTier(armor, Slot.Chest), models: ___m_chestItemInstances);
        state.UpdateSlot(Slot.Legs, ArmorTier(armor, Slot.Legs), models: ___m_legItemInstances);
        state.UpdateSlot(Slot.Helmet, ArmorTier(armor, Slot.Helmet), ___m_helmetItemInstance);
        state.UpdateSlot(Slot.Utility, ArmorTier(armor, Slot.Utility), models: ___m_utilityItemInstances);
        state.UpdateSlot(Slot.Trinket, ArmorTier(armor, Slot.Trinket), models: ___m_trinketItemInstances);
    }

    private void UpdateSlot(Slot slot, int tier, GameObject model = null, List<GameObject> models = null)
    {
        int index = (int)slot;
        var effect = effects[index];
        object source = (object)models ?? model;
        if (effect != null && effect.Tier == tier && ReferenceEquals(effect.Model, source) && effect.Root) return;

        Release(effect);
        effects[index] = null;
        if (tier == 0 || !GetParticleMaterial()) return;

        var fallback = SlotBounds(slot);
        bool weapon = slot <= Slot.LeftBack;
        var anchor = weapon && model ? model.transform : equipment.transform;
        float sampleRadius = weapon ? 1.8f : fallback.extents.magnitude + 0.78f;
        var center = anchor.TransformPoint(fallback.center);

        Renderer surface = null;
        if (models != null)
        {
            foreach (var piece in models) surface = FindSurface(piece, surface, center, sampleRadius);
        }
        else
        {
            surface = FindSurface(model, null, center, sampleRadius);
        }
        effects[index] = new Effect
        {
            Tier = tier, Model = source, Surface = surface, Root = Create(slot, tier, surface, anchor, fallback, sampleRadius)
        };
    }

    private static Renderer FindSurface(GameObject model, Renderer largest, Vector3 center, float radius)
    {
        if (!model) return largest;
        foreach (var renderer in model.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled || !(renderer is SkinnedMeshRenderer || renderer is MeshRenderer)) continue;
            if (renderer.GetComponentInParent<ParticleSystem>()) continue;
            var bounds = renderer.bounds;
            if (!(bounds.SqrDistance(center) <= radius * radius && bounds.extents.sqrMagnitude <= 9f)) continue;
            if (!largest || bounds.size.sqrMagnitude > largest.bounds.size.sqrMagnitude)
                largest = renderer;
        }
        return largest;
    }

    private GameObject Create(Slot slot, int tier, Renderer surface, Transform anchor, Bounds fallback, float sampleRadius)
    {
        bool gold = tier == Gold;
        var root = new GameObject("NewUI_EquipmentSparks_" + slot) { layer = equipment.gameObject.layer };
        root.SetActive(false);
        root.transform.SetParent(equipment.transform, false);

        var color = ItemQualityBadge.Tint(gold ? 6 : 5);
        root.AddComponent<EquipmentSparks>().Initialize(equipment.transform, anchor, surface, fallback, sampleRadius,
            particleMaterial, gold ? GetArcMaterial() : null, color, gold);
        root.SetActive(true);
        return root;
    }

    private static Bounds SlotBounds(Slot slot) => slot switch
    {
        Slot.Chest => new Bounds(new Vector3(0f, 1.22f, 0f), new Vector3(0.60f, 0.50f, 0.37f)),
        Slot.Legs => new Bounds(new Vector3(0f, 0.50f, 0f), new Vector3(0.48f, 0.76f, 0.32f)),
        Slot.Shoulder => new Bounds(new Vector3(0f, 1.08f, -0.22f), new Vector3(0.53f, 0.88f, 0.17f)),
        Slot.Helmet => new Bounds(new Vector3(0f, 1.68f, 0f), new Vector3(0.31f, 0.34f, 0.33f)),
        Slot.Utility => new Bounds(new Vector3(0f, 0.98f, 0f), new Vector3(0.49f, 0.22f, 0.35f)),
        Slot.Trinket => new Bounds(new Vector3(0f, 1.37f, 0.13f), new Vector3(0.27f, 0.24f, 0.18f)),
        _ => new Bounds(Vector3.zero, Vector3.one * 0.35f),
    };

    internal static Vector3 ShieldContact(Player player, Vector3 hitPoint, Vector3 outward)
    {
        if (!Active.TryGetValue(player.GetVisEquipment(), out var state)) return hitPoint;
        var shield = state.effects[(int)Slot.Left]?.Surface;
        if (!shield || !shield.enabled || !shield.gameObject.activeInHierarchy) return hitPoint;

        var center = shield.bounds.center;
        if (!((center - player.transform.position - Vector3.up).sqrMagnitude <= 4f)) return hitPoint;
        var offset = Vector3.ProjectOnPlane(hitPoint - center, outward);
        return center + Vector3.ClampMagnitude(offset, 0.20f) + outward * 0.09f;
    }

    internal static Material GetArcMaterial()
    {
        if (!arcMaterial)
            arcMaterial = new Material(GetParticleMaterial().shader) { name = "NewUI_EquipmentArc" };
        return arcMaterial;
    }

    internal static Material GetParticleMaterial()
    {
        if (particleMaterial) return particleMaterial;
        var shader = Shader.Find("Sprites/Default");
        if (!shader) return null;

        const int size = 32;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float radius = new Vector2((x + 0.5f) * 2f / size - 1f, (y + 0.5f) * 2f / size - 1f).magnitude;
            float radiusSquared = radius * radius;
            float alpha = (0.72f * Mathf.Exp(-21f * radiusSquared) + 0.30f * Mathf.Exp(-4f * radiusSquared))
                * Mathf.Clamp01((1f - radius) * 4f);
            pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255 * Mathf.Clamp01(alpha)));
        }
        particleTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "NewUI_EquipmentSpark", wrapMode = TextureWrapMode.Clamp
        };
        particleTexture.SetPixels32(pixels);
        particleTexture.Apply(false, true);
        particleMaterial = new Material(shader) { name = "NewUI_EquipmentSparks", mainTexture = particleTexture };
        return particleMaterial;
    }

    private static void Release(Effect effect)
    {
        if (effect == null || !effect.Root) return;
        effect.Root.SetActive(false);
        Object.Destroy(effect.Root);
    }

    [HarmonyPatch(typeof(VisEquipment), "OnDisable"), HarmonyPostfix]
    private static void Forget(VisEquipment __instance)
    {
        if (!Active.Remove(__instance, out var state)) return;
        foreach (var effect in state.effects) Release(effect);
    }

    internal static void Dispose()
    {
        foreach (var state in Active.Values)
        foreach (var effect in state.effects)
            Release(effect);
        Active.Clear();
        if (particleMaterial) Object.Destroy(particleMaterial);
        if (arcMaterial) Object.Destroy(arcMaterial);
        if (particleTexture) Object.Destroy(particleTexture);
        particleMaterial = null;
        arcMaterial = null;
        particleTexture = null;
    }
}
