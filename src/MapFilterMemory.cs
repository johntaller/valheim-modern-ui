using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace ValheimNewUI;

// Valheim forgets which marker types were hidden on the large map (right-click on a legend icon)
// whenever the map is rebuilt. Keep the choice in the character's custom data and apply it on spawn.
internal static class MapFilterMemory
{
    private const string Key = "valheimnewui_hidden_pins";
    internal static readonly AccessTools.FieldRef<Minimap, List<Minimap.PinData>> Pins =
        AccessTools.FieldRefAccess<Minimap, List<Minimap.PinData>>("m_pins");
    internal static readonly AccessTools.FieldRef<Minimap, bool[]> Visible =
        AccessTools.FieldRefAccess<Minimap, bool[]>("m_visibleIconTypes");
    private static readonly Action<Minimap, Minimap.PinType> Toggle =
        AccessTools.MethodDelegate<Action<Minimap, Minimap.PinType>>(AccessTools.Method(typeof(Minimap), "ToggleIconFilter"));
    private static bool restoring;

    internal static Minimap.PinData FindLastDeathPin(List<Minimap.PinData> pins)
    {
        var profile = Game.instance ? Game.instance.GetPlayerProfile() : null;
        if (pins == null || profile == null || !profile.HaveDeathPoint()) return null;

        Vector3 death = profile.GetDeathPoint();
        for (int i = pins.Count - 1; i >= 0; i--)
        {
            var pin = pins[i];
            if (pin.m_type != Minimap.PinType.Death || pin.m_ownerID != 0 || pin.m_shouldDelete) continue;
            if (Utils.DistanceXZ(pin.m_pos, death) < 1) return pin;
        }
        return null;
    }

    [HarmonyPatch(typeof(Minimap), nameof(Minimap.AddPin))]
    private static class PreserveDeathFilter
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var toggle = AccessTools.Method(typeof(Minimap), "ToggleIconFilter");
            var showAddedType = AccessTools.Method(typeof(PreserveDeathFilter), nameof(ShowAddedType));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(toggle)) instruction.operand = showAddedType;
                yield return instruction;
            }
        }

        private static void ShowAddedType(Minimap map, Minimap.PinType type)
        {
            // AddPin normally unhides the entire type. Keep the death filter and let rendering
            // show the latest pin on its own. Manual toggles still go through ToggleIconFilter.
            if (type != Minimap.PinType.Death) Toggle(map, type);
        }
    }

    [HarmonyPatch(typeof(Minimap), "UpdatePins")]
    private static class ShowLatestDeathPin
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = new List<CodeInstruction>(instructions);
            var visibleTypes = AccessTools.Field(typeof(Minimap), "m_visibleIconTypes");
            var pinType = AccessTools.Field(typeof(Minimap.PinData), nameof(Minimap.PinData.m_type));
            var visibleLookup = new CodeMatcher(code).MatchStartForward(
                new CodeMatch(OpCodes.Ldfld, visibleTypes),
                new CodeMatch(instruction => instruction.IsLdloc()),
                new CodeMatch(OpCodes.Ldfld, pinType),
                new CodeMatch(OpCodes.Ldelem_U1));
            if (!visibleLookup.IsValid)
            {
                Debug.LogWarning("Valheim Modern UI: could not find the map pin visibility check.");
                return code;
            }

            var loadPin = code[visibleLookup.Pos + 1];
            var latestPin = generator.DeclareLocal(typeof(Minimap.PinData));
            // Change the visibility decision for just one pin. Keep Valheim's bounds check,
            // marker creation and removal, and the original filter state and legend color.
            code.InsertRange(visibleLookup.Pos + 4, new[]
            {
                new CodeInstruction(loadPin.opcode, loadPin.operand),
                new CodeInstruction(OpCodes.Ldloc, latestPin),
                CodeInstruction.Call(typeof(ShowLatestDeathPin), nameof(IsVisible))
            });
            code.InsertRange(0, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                CodeInstruction.Call(typeof(ShowLatestDeathPin), nameof(FindHiddenLatest)),
                new CodeInstruction(OpCodes.Stloc, latestPin)
            });
            return code;
        }

        private static Minimap.PinData FindHiddenLatest(Minimap map) =>
            Visible(map)[(int)Minimap.PinType.Death] ? null : FindLastDeathPin(Pins(map));

        private static bool IsVisible(bool visible, Minimap.PinData pin, Minimap.PinData latestPin) =>
            visible || pin == latestPin;
    }

    [HarmonyPatch(typeof(Minimap), "ToggleIconFilter")]
    private static class Remember
    {
        private static void Postfix(Minimap __instance)
        {
            var player = Player.m_localPlayer;
            var visible = Visible(__instance);
            if (restoring || !player || visible == null) return;
            var hidden = new List<string>();
            for (int i = 0; i < visible.Length; i++)
                if (!visible[i]) hidden.Add(i.ToString());
            // Custom data rather than a unique key: changing a unique key refreshes the world rates,
            // and that resets the open large map to the small one.
            if (hidden.Count > 0) player.m_customData[Key] = string.Join(",", hidden);
            else player.m_customData.Remove(Key);
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.OnSpawned))]
    private static class Restore
    {
        private static void Postfix(Player __instance)
        {
            var map = Minimap.instance;
            var visible = map ? Visible(map) : null;
            if (__instance != Player.m_localPlayer || visible == null) return;
            var hidden = new bool[visible.Length];
            // Earlier versions kept the choice in a unique key; move it over once.
            if (!__instance.m_customData.ContainsKey(Key) && __instance.TryGetUniqueKeyValue(Key, out var legacy))
                __instance.m_customData[Key] = legacy;
            if (__instance.TryGetUniqueKeyValue(Key, out _)) __instance.RemoveUniqueKeyValue(Key);
            if (__instance.m_customData.TryGetValue(Key, out var stored))
                foreach (var part in stored.Split(','))
                    if (int.TryParse(part, out int type) && type >= 0 && type < hidden.Length) hidden[type] = true;
            restoring = true;
            try
            {
                // The native toggle also greys the legend icon and refreshes the pins.
                for (int i = 0; i < visible.Length; i++)
                    if (visible[i] == hidden[i]) Toggle(map, (Minimap.PinType)i);
            }
            finally { restoring = false; }
        }
    }
}
