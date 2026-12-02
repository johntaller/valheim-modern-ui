using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Image = UnityEngine.UI.Image;

namespace ValheimNewUI;

internal sealed class SkillLevelUpCard
{
    private const float BurstDuration = 1.2f;
    private const float CardDelay = 0.16f;
    private const float CardFade = 0.22f;
    private const float FlashDuration = 0.36f;
    private const float FirstBonusDelay = CardDelay + 0.16f;
    private const float BonusInterval = 0.115f;
    private const float BonusFall = 0.26f;
    private readonly RectTransform rect, card;
    private readonly CanvasGroup group, cardGroup;
    private readonly TMP_FontAsset bodyFont;
    private readonly HudSparks sparks;
    private readonly TextMeshProUGUI heading, title, previousLevel, arrow, newLevel;
    private readonly Image flash, flashCore, icon, rule;
    private readonly List<BonusRow> bonuses = new();
    private NotificationHud.Notice current;
    private float width;
    private int bonusCount;
    private bool bonusesSettled;

    internal SkillLevelUpCard(RectTransform parent, Artwork art, TMP_FontAsset font)
    {
        bodyFont = font;
        rect = ItemUi.Rect(parent, "SkillLevelUp");
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1);
        rect.anchoredPosition = new Vector2(0, -173);
        group = rect.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        sparks = HudSparks.Create(rect, "GoldMotes", 480, 246, 46);
        sparks.rectTransform.anchorMin = sparks.rectTransform.anchorMax = new Vector2(0.5f, 1);
        sparks.rectTransform.anchoredPosition = new Vector2(0, -16);
        flash = ItemUi.Image(rect, "GoldFlash", art["glow"]);
        flashCore = ItemUi.Image(rect, "GoldFlashCore", art["glow"]);
        flash.rectTransform.anchorMin = flash.rectTransform.anchorMax =
            flashCore.rectTransform.anchorMin = flashCore.rectTransform.anchorMax = new Vector2(0.5f, 1);
        flash.rectTransform.anchoredPosition = flashCore.rectTransform.anchoredPosition = new Vector2(0, -43);
        flash.enabled = flashCore.enabled = false;

        card = ItemUi.Rect(rect, "SkillCard");
        ItemUi.Stretch(card, Vector2.zero, Vector2.zero);
        cardGroup = card.gameObject.AddComponent<CanvasGroup>();
        var surface = ItemUi.Image(card, "Card", art["item-card"]);
        surface.color = new Color(1, 1, 1, 0.84f);
        ItemUi.Stretch(surface.rectTransform, Vector2.zero, Vector2.zero);

        heading = MenuStyle.Label(card, "Heading", font, "", 17, ItemUi.Muted, TextAlignmentOptions.Midline);
        heading.overflowMode = TextOverflowModes.Overflow;
        var norse = HudStyle.BrandFont(font);
        title = MenuStyle.Label(card, "Skill", norse, "", 33, ItemUi.Ink);
        previousLevel = MenuStyle.Label(card, "PreviousLevel", norse, "", 33, ItemUi.Accent);
        arrow = MenuStyle.Label(card, "LevelArrow", font, "→", 25, ItemUi.Accent);
        newLevel = MenuStyle.Label(card, "NewLevel", norse, "", 33, ItemUi.Accent);
        previousLevel.overflowMode = arrow.overflowMode = newLevel.overflowMode = TextOverflowModes.Overflow;
        heading.textWrappingMode = title.textWrappingMode = TextWrappingModes.NoWrap;
        previousLevel.textWrappingMode = arrow.textWrappingMode = newLevel.textWrappingMode = TextWrappingModes.NoWrap;
        icon = ItemUi.Image(card, "SkillIcon");
        icon.preserveAspect = true;
        rule = ItemUi.Image(card, "Divider");
        rule.color = new Color32(192, 157, 97, 155);
        rect.gameObject.SetActive(false);
    }

    internal void Show(NotificationHud.Notice notice, float now, float available)
    {
        float cardWidth = Mathf.Min(416, available - 32);
        bool visible = notice != null && now < notice.Expires && cardWidth >= 120;
        if (rect.gameObject.activeSelf != visible) rect.gameObject.SetActive(visible);
        if (!visible) return;

        if (current != notice || width != cardWidth)
        {
            current = notice;
            width = cardWidth;
            Layout(notice);
        }
        group.alpha = Mathf.Clamp01((notice.Expires - now) / 0.55f);
        float elapsed = now - notice.Created;
        cardGroup.alpha = Mathf.SmoothStep(0, 1, (elapsed - CardDelay) / CardFade);
        AnimateFlash(elapsed);
        AnimateBonuses(elapsed);
        float burstTime = elapsed - CardDelay;
        bool bursting = burstTime >= 0 && burstTime < BurstDuration;
        if (sparks.enabled != bursting) sparks.enabled = bursting;
        if (bursting)
            sparks.AnimateBurst(burstTime, new Color32(255, 195, 84, 255), width * 0.55f, 104);
    }

    private void AnimateFlash(float elapsed)
    {
        bool visible = elapsed < FlashDuration;
        if (flash.enabled != visible) flash.enabled = flashCore.enabled = visible;
        if (!visible) return;

        const float peak = 0.075f;
        float brightness = Mathf.SmoothStep(0, 1, elapsed / peak) *
            (1 - Mathf.SmoothStep(0, 1, (elapsed - peak) / (FlashDuration - peak)));
        float expansion = Mathf.SmoothStep(0, 1, elapsed / FlashDuration);
        flash.color = new Color(1f, 0.68f, 0.20f, brightness * 0.90f);
        flashCore.color = new Color(1f, 0.90f, 0.59f, brightness * brightness * 0.95f);
        flash.rectTransform.sizeDelta = new Vector2(width * Mathf.Lerp(0.55f, 1.43f, expansion),
            Mathf.Lerp(72, 152, expansion));
        flashCore.rectTransform.sizeDelta = new Vector2(width * Mathf.Lerp(0.32f, 1.1f, expansion), 35);
    }

    private void AnimateBonuses(float elapsed)
    {
        if (bonusesSettled) return;
        for (int i = 0; i < bonusCount; i++)
        {
            float progress = Mathf.Clamp01((elapsed - FirstBonusDelay - i * BonusInterval) / BonusFall);
            bonuses[i].Show(progress);
        }
        bonusesSettled = bonusCount == 0 || elapsed >= FirstBonusDelay + (bonusCount - 1) * BonusInterval + BonusFall;
    }

    private void Layout(NotificationHud.Notice notice)
    {
        const float padding = 18, iconSize = 36, gap = 10, numberGap = 4, mainHeight = 42;
        bool structured = notice.SkillLevel > 0;
        heading.enabled = previousLevel.enabled = arrow.enabled = newLevel.enabled = structured;
        heading.text = structured ? Localization.instance.Localize("$msg_skillup").TrimEnd(':', ' ') : "";
        title.text = notice.Title;
        previousLevel.text = structured ? (notice.SkillLevel - 1).ToString() : "";
        newLevel.text = structured ? notice.SkillLevel.ToString() : "";
        icon.sprite = notice.Icon;
        icon.enabled = notice.Icon;
        float inner = width - padding * 2;
        float iconWidth = icon.enabled ? iconSize + gap : 0;
        float previousWidth = Mathf.Ceil(previousLevel.GetPreferredValues().x) + 2;
        float arrowWidth = Mathf.Ceil(arrow.GetPreferredValues().x) + 2;
        float newWidth = Mathf.Ceil(newLevel.GetPreferredValues().x) + 2;
        float levelWidth = structured ? previousWidth + arrowWidth + newWidth + numberGap * 2 : 0;
        float levelGap = structured ? gap : 0;
        float titleWidth = Mathf.Clamp(Mathf.Ceil(title.GetPreferredValues().x) + 2, 1,
            Mathf.Max(1, inner - iconWidth - levelGap - levelWidth));
        float left = (width - iconWidth - titleWidth - levelGap - levelWidth) * 0.5f;
        float mainTop = structured ? 34 : 10;
        ItemUi.TopLeft(heading.rectTransform, padding, 9, inner, 26);
        ItemUi.TopLeft(icon.rectTransform, left, mainTop + (mainHeight - iconSize) * 0.5f, iconSize, iconSize);
        ItemUi.TopLeft(title.rectTransform, left + iconWidth, mainTop, titleWidth, mainHeight);
        if (structured)
        {
            float levelLeft = left + iconWidth + titleWidth + levelGap;
            ItemUi.TopLeft(previousLevel.rectTransform, levelLeft, mainTop, previousWidth, mainHeight);
            levelLeft += previousWidth + numberGap;
            ItemUi.TopLeft(arrow.rectTransform, levelLeft, mainTop, arrowWidth, mainHeight);
            levelLeft += arrowWidth + numberGap;
            ItemUi.TopLeft(newLevel.rectTransform, levelLeft, mainTop, newWidth, mainHeight);
        }

        string[] lines = notice.Subtitle.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        bonusCount = lines.Length;
        bonusesSettled = false;
        rule.enabled = bonusCount != 0;
        float bottom = mainTop + mainHeight;
        if (rule.enabled)
        {
            float ruleWidth = Mathf.Min(120, inner);
            ItemUi.TopLeft(rule.rectTransform, (width - ruleWidth) * 0.5f, bottom + 6, ruleWidth, 1);
            bottom += 16;
            for (int i = 0; i < bonusCount; i++)
            {
                if (i == bonuses.Count) bonuses.Add(new BonusRow(card, bodyFont));
                bottom += bonuses[i].Layout(lines[i].TrimEnd('\r'), padding, bottom, inner) + 2;
            }
        }
        for (int i = bonusCount; i < bonuses.Count; i++) bonuses[i].Hide();
        rect.sizeDelta = new Vector2(width, bottom + 11);
    }

    private sealed class BonusRow
    {
        private readonly TextMeshProUGUI label;
        private readonly RectTransform rect;
        private readonly CanvasGroup group;
        private Vector2 restingPosition;

        internal BonusRow(Transform parent, TMP_FontAsset font)
        {
            label = MenuStyle.Label(parent, "Bonus", font, "", 18, ItemUi.Muted, TextAlignmentOptions.Top);
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Overflow;
            label.lineSpacing = 3;
            rect = label.rectTransform;
            group = rect.gameObject.AddComponent<CanvasGroup>();
        }

        internal float Layout(string text, float x, float y, float width)
        {
            rect.gameObject.SetActive(true);
            label.text = text;
            float height = Mathf.Ceil(label.GetPreferredValues(text, width, Mathf.Infinity).y);
            ItemUi.TopLeft(rect, x, y, width, height);
            restingPosition = rect.anchoredPosition;
            return height;
        }

        internal void Show(float progress)
        {
            float remaining = 1 - progress;
            rect.anchoredPosition = restingPosition + Vector2.up * (12 * remaining * remaining);
            group.alpha = Mathf.SmoothStep(0, 1, progress * 1.5f);
        }

        internal void Hide() => rect.gameObject.SetActive(false);
    }

    internal static NotificationHud.Notice CreateNotice(string original, string skillMessage, Sprite icon, bool force)
    {
        // Read the native skill token and level before localization changes their text.
        const string skillToken = "$skill_";
        int separator = skillMessage.LastIndexOf(": ", StringComparison.Ordinal);
        var locale = Localization.instance;
        if (!skillMessage.StartsWith(skillToken, StringComparison.Ordinal) || separator <= skillToken.Length ||
            !int.TryParse(skillMessage.Substring(separator + 2), out int level) || level is < 1 or > 100)
            return new NotificationHud.Notice(locale.Localize(original), "", icon, 0, NotificationHud.Kind.Skill, force, 5);

        string name = locale.Localize(skillMessage.Substring(0, separator));
        string effects = Enum.TryParse(skillMessage.Substring(skillToken.Length, separator - skillToken.Length), true,
            out Skills.SkillType type) ? SkillLevelUpEffects.Describe(type, level - 1, level) : "";
        return new NotificationHud.Notice(name, effects, icon, 0, NotificationHud.Kind.Skill, force, 6, level);
    }
}
