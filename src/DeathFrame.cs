using System;
using TMPro;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace ValheimNewUI;

internal sealed class DeathFrame : IDisposable
{
    private const int MaxCaptureDimension = 960;
    private readonly GameObject overlay;
    private readonly RawImage photo;
    private readonly Image backing, flash, black;
    private readonly RectTransform captions, spinner;
    private readonly ScreenAnnouncement announcement;
    private Texture2D texture;
    internal float PhotoReadyAt { get; private set; }
    private bool closed;

    internal DeathFrame(Artwork art, TMP_FontAsset font, NotificationHud.Notice notice)
    {
        overlay = new GameObject("NewUI_DeathFrame", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        var canvas = overlay.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;
        var scaler = overlay.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);

        backing = ItemUi.Image(canvas.transform, "Backdrop");
        backing.color = Color.black;
        ItemUi.Stretch(backing.rectTransform, Vector2.zero, Vector2.zero);

        photo = ItemUi.Rect(canvas.transform, "Photo").gameObject.AddComponent<RawImage>();
        photo.raycastTarget = false;
        photo.enabled = false;
        if (SystemInfo.graphicsUVStartsAtTop) photo.uvRect = new Rect(0f, 1f, 1f, -1f);
        ItemUi.Stretch(photo.rectTransform, Vector2.zero, Vector2.zero);

        flash = ItemUi.Image(canvas.transform, "Flash");
        ItemUi.Stretch(flash.rectTransform, Vector2.zero, Vector2.zero);
        flash.enabled = false;

        captions = ItemUi.Rect(canvas.transform, "Captions");
        ItemUi.Stretch(captions, Vector2.zero, Vector2.zero);
        announcement = new ScreenAnnouncement(captions, art, font, deathOverlay: true);
        announcement.ShowOverPhoto(notice);

        var label = ItemUi.Text(captions, "Loading", font, 19, ItemUi.Ink);
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.text = Localization.instance.Localize("$menu_loading");
        float labelWidth = Mathf.Ceil(label.preferredWidth) + 2;
        HudStyle.Center(label.rectTransform, 16, -80, labelWidth, 32);
        var indicator = ItemUi.Rect(captions, "LoadingSpinner").gameObject.AddComponent<ProgressRing>();
        indicator.raycastTarget = false;
        indicator.Set(0.7f);
        spinner = indicator.rectTransform;
        HudStyle.Center(spinner, -labelWidth * 0.5f, -80, 36, 36);
        spinner.localScale = Vector3.one * 0.55f;

        black = ItemUi.Image(canvas.transform, "Fade");
        ItemUi.Stretch(black.rectTransform, Vector2.zero, Vector2.zero);
        black.enabled = false;
    }

    internal void Capture()
    {
        RenderTexture screen = null, reduced = null;
        var previous = RenderTexture.active;
        try
        {
            int width = Screen.width, height = Screen.height;
            if (width <= 0 || height <= 0) return;
            float scale = Mathf.Min(1f, (float)MaxCaptureDimension / Mathf.Max(width, height));
            int photoWidth = Mathf.Max(1, Mathf.RoundToInt(width * scale));
            int photoHeight = Mathf.Max(1, Mathf.RoundToInt(height * scale));

            // Downsample on the GPU before reading pixels back for monochrome conversion.
            screen = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(screen);
            if (photoWidth != width || photoHeight != height)
            {
                reduced = RenderTexture.GetTemporary(photoWidth, photoHeight, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(screen, reduced);
            }

            var source = reduced ? reduced : screen;
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                var capturedScreen = screen;
                var capturedReduced = reduced;
                AsyncGPUReadback.Request(source, 0, TextureFormat.RGBA32,
                    result => FinishReadback(result, source, capturedScreen, capturedReduced));
                screen = reduced = null;
                return;
            }

            ReadSynchronously(source);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"Valheim Modern UI could not capture the death frame: {ex.Message}");
        }
        finally
        {
            RenderTexture.active = previous;
            if (reduced) RenderTexture.ReleaseTemporary(reduced);
            if (screen) RenderTexture.ReleaseTemporary(screen);
        }
    }

    private void FinishReadback(AsyncGPUReadbackRequest result, RenderTexture source, RenderTexture screen, RenderTexture reduced)
    {
        try
        {
            if (closed) return;
            if (result.hasError)
            {
                ReadSynchronously(source);
                return;
            }
            texture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            ShowMonochrome(result.GetData<Color32>());
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"Valheim Modern UI could not read the death frame: {ex.Message}");
        }
        finally
        {
            if (reduced) RenderTexture.ReleaseTemporary(reduced);
            RenderTexture.ReleaseTemporary(screen);
        }
    }

    private void ReadSynchronously(RenderTexture source)
    {
        var previous = RenderTexture.active;
        try
        {
            RenderTexture.active = source;
            texture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            texture.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0, false);
            ShowMonochrome(texture.GetRawTextureData<Color32>());
        }
        finally
        {
            RenderTexture.active = previous;
        }
    }

    private void ShowMonochrome(NativeArray<Color32> source)
    {
        var pixels = texture.GetRawTextureData<Color32>();
        for (int i = 0; i < pixels.Length; i++)
        {
            var pixel = source[i];
            byte gray = (byte)((54 * pixel.r + 183 * pixel.g + 19 * pixel.b + 128) >> 8);
            pixels[i] = new Color32(gray, gray, gray, 255);
        }
        texture.Apply(false, true);
        photo.texture = texture;
        PhotoReadyAt = Time.unscaledTime;
        photo.enabled = true;
    }

    internal void Animate(float age)
    {
        float flashAlpha = 0.52f * (1f - Mathf.Clamp01(age / 0.13f));
        flash.enabled = flashAlpha > 0f;
        flash.color = new Color(1f, 1f, 1f, flashAlpha);
        spinner.localRotation = Quaternion.Euler(0f, 0f, -age * 260f);
    }

    internal void SetDarkness(float opacity)
    {
        black.enabled = true;
        black.color = new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, opacity));
    }

    internal void Reveal()
    {
        closed = true;
        SetDarkness(1f);
        photo.enabled = false;
        backing.enabled = false;
        flash.enabled = false;
        captions.gameObject.SetActive(false);
    }

    public void Dispose()
    {
        closed = true;
        announcement.Dispose();
        if (overlay)
        {
            overlay.SetActive(false);
            UnityEngine.Object.Destroy(overlay);
        }
        if (texture) UnityEngine.Object.Destroy(texture);
    }
}
