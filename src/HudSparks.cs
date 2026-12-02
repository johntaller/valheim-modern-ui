using UnityEngine;
using UnityEngine.UI;

namespace ValheimNewUI;

internal sealed class HudSparks : MaskableGraphic
{
    private float elapsed, spread, rise;
    private int count;
    private bool burst;

    internal static HudSparks Create(Transform parent, string name, float width, float height, int count)
    {
        var rect = ItemUi.Rect(parent, name);
        HudStyle.Center(rect, 0, 0, width, height);
        var sparks = rect.gameObject.AddComponent<HudSparks>();
        sparks.raycastTarget = false;
        sparks.count = count;
        return sparks;
    }

    internal void Animate(float time, Color tint, float horizontalSpread, float lift)
    {
        SetFrame(time, tint, horizontalSpread, lift, false);
    }

    internal void AnimateBurst(float time, Color tint, float horizontalSpread, float lift)
    {
        SetFrame(time, tint, horizontalSpread, lift, true);
    }

    private void SetFrame(float time, Color tint, float horizontalSpread, float lift, bool isBurst)
    {
        elapsed = time;
        color = tint;
        spread = horizontalSpread;
        rise = lift;
        burst = isBurst;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        for (int i = 0; i < count; i++)
        {
            float seed = Mathf.Repeat((i + 1) * 0.618034f, 1);
            if (burst)
            {
                DrawBurstMote(mesh, i, seed);
                continue;
            }
            float phase = Mathf.Repeat(elapsed * (0.48f + seed * 0.37f) + i * 0.3117f, 1);
            float x = (seed * 2 - 1) * spread + Mathf.Sin(i * 4.11f + phase * 4) * 7;
            float y = -rise + phase * (rise * 2 + 9 * seed);
            float radius = (0.85f + 1.55f * seed) * (1 - phase * 0.45f);
            Color tint = color;
            tint.a *= Mathf.Sin(phase * Mathf.PI) * (0.34f + seed * 0.52f);
            AddMote(mesh, x, y, radius, radius * 1.4f, tint);
        }
    }

    private void DrawBurstMote(VertexHelper mesh, int index, float seed)
    {
        float chance = Mathf.Repeat((index + 1) * 0.754878f, 1);
        float phase = (elapsed - chance * 0.14f) / (0.58f + seed * 0.48f);
        if (phase <= 0 || phase >= 1) return;

        float travel = phase * (2 - phase);
        float direction = Mathf.Repeat((index + 1) * 0.414214f, 1) * 2 - 1;
        float x = direction * spread * (0.14f + travel * 0.86f);
        float y = Mathf.Lerp(-9, rise * (0.47f + chance * 0.53f), travel);
        float radius = (1.2f + chance * 2.45f) * (1 - 0.45f * phase);
        Color tint = Color.Lerp(color, new Color32(255, 239, 177, 255), seed * 0.75f);
        tint.a *= Mathf.Min(1, phase * 14) * (1 - phase * phase);
        AddMote(mesh, x, y, radius, radius * (1.55f + seed * (1 - phase)), tint);
    }

    private static void AddMote(VertexHelper mesh, float x, float y, float radius, float height, Color tint)
    {
        int first = mesh.currentVertCount;
        mesh.AddVert(new Vector2(x, y + height), tint, Vector2.zero);
        mesh.AddVert(new Vector2(x - radius, y), tint, Vector2.zero);
        mesh.AddVert(new Vector2(x, y - height), tint, Vector2.zero);
        mesh.AddVert(new Vector2(x + radius, y), tint, Vector2.zero);
        mesh.AddTriangle(first, first + 1, first + 2);
        mesh.AddTriangle(first, first + 2, first + 3);
    }
}
