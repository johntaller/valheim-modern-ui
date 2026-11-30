using System;
using System.IO;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace ValheimNewUI;

[BepInPlugin("local.valheimnewui.vitals", "Valheim New UI", "0.2.2")]
public sealed class Plugin : BaseUnityPlugin
{
    private string themePath, lastContent, lastReadError;
    private Theme theme;
    private float nextRead;
    private Hud owner, failedHud;
    private Artwork artwork;
    private PlayerCardSync playerCards;
    private InterfaceSkin skin;
    private SettingsMenu settingsMenu;
    private SelectionMenus selectionMenus;
    private UpdateNotice updateNotice;
    private Coroutine updateCheck;
    private Settings failedSettings;
    private FejdStartup failedStartup;
    private Harmony harmony;
    private bool quitting;

    private void Awake()
    {
        themePath = Path.Combine(Paths.ConfigPath, "ValheimNewUI", "theme.json");
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("ValheimNewUI.theme.json");
        using var reader = new StreamReader(stream);
        string defaults = reader.ReadToEnd();
        theme = new Theme(defaults);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(themePath));
            if (!File.Exists(themePath)) File.WriteAllText(themePath, defaults);
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Could not create {themePath}: {ex.Message}");
        }
        Logger.LogInfo($"HUD theme file: {themePath}");
        artwork = new Artwork(Path.Combine(Path.GetDirectoryName(themePath), "artwork"), Logger);
        DeathRespawn.Configure(Config, artwork);
        harmony = new Harmony("local.valheimnewui.patches");
        try
        {
            harmony.PatchAll(typeof(Plugin).Assembly);
        }
        catch (Exception ex)
        {
            harmony.UnpatchSelf();
            harmony = null;
            Logger.LogError($"Could not install UI hooks: {ex}");
        }
        ReloadTheme();
        playerCards = new PlayerCardSync(transform);
        try
        {
            updateNotice = new UpdateNotice(Config, artwork, Logger);
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Could not initialize update notices: {ex.Message}");
        }
    }

    private void Start()
    {
        if (updateNotice != null) updateCheck = StartCoroutine(updateNotice.Check());
    }

    private void ReloadTheme()
    {
        string content;
        try
        {
            content = File.ReadAllText(themePath);
            lastReadError = null;
        }
        catch (Exception ex)
        {
            if (lastReadError != ex.Message) Logger.LogWarning($"Cannot read theme; keeping current settings. {ex.Message}");
            lastReadError = ex.Message;
            return;
        }
        if (content == lastContent) return;
        lastContent = content;
        try
        {
            theme = new Theme(content);
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Invalid theme; keeping current settings. {ex.Message}");
            return;
        }
        NativeMessagePatch.SetEnabled(theme.Enabled && harmony != null);
        if (theme.Enabled) skin?.Apply(theme);
        else
        {
            InventoryTooltipPopup.Restore();
            ReleaseMenus();
            Release();
        }
        failedHud = null;
        failedSettings = null;
        failedStartup = null;
        Logger.LogInfo($"Theme applied (enabled={theme.Enabled}).");
    }

    private void Update()
    {
        if (Time.unscaledTime >= nextRead)
        {
            nextRead = Time.unscaledTime + 0.75f;
            ReloadTheme();
        }
        playerCards?.Refresh(theme.Enabled && harmony != null);
        if (harmony != null) EquipmentInventory.Refresh(theme.Enabled && !failedHud);
        if (harmony != null) QuickSlotKeys.EnsureDefaults();
    }

    private void BeforeCanvasRender()
    {
        if (theme.Enabled) PrepareMenus();
        updateNotice?.Refresh();
        var hud = Hud.instance;
        if (skin != null && (!hud || owner != hud)) Release();
        if (!theme.Enabled || !hud || !hud.m_rootObject || failedHud == hud) return;
        try
        {
            if (skin == null)
            {
                skin = new InterfaceSkin(hud, artwork, playerCards);
                owner = hud;
                NativeMessagePatch.SetEnabled(harmony != null);
                Logger.LogInfo("HUD attached.");
            }
            skin.PrepareForRender(theme);
        }
        catch (Exception ex)
        {
            Release();
            NativeMessagePatch.SetEnabled(false);
            failedHud = hud;
            Logger.LogError($"Could not prepare interface; restored original graphics. {ex}");
        }
    }

    private void PrepareMenus()
    {
        var settings = Settings.instance;
        if (settingsMenu != null && settingsMenu.Owner != settings)
        {
            settingsMenu.Dispose();
            settingsMenu = null;
        }
        if (settings && settings != failedSettings)
        {
            try
            {
                settingsMenu ??= new SettingsMenu(settings, artwork);
                settingsMenu.Refresh();
            }
            catch (Exception ex)
            {
                settingsMenu?.Dispose();
                settingsMenu = null;
                failedSettings = settings;
                Logger.LogError($"Could not prepare settings: {ex}");
            }
        }

        var startup = FejdStartup.instance;
        if (selectionMenus != null && selectionMenus.Owner != startup)
        {
            selectionMenus.Dispose();
            selectionMenus = null;
        }
        if (startup && startup != failedStartup)
        {
            try
            {
                selectionMenus ??= new SelectionMenus(startup, artwork);
                selectionMenus.Refresh();
            }
            catch (Exception ex)
            {
                selectionMenus?.Dispose();
                selectionMenus = null;
                failedStartup = startup;
                Logger.LogError($"Could not prepare character and world selection: {ex}");
            }
        }
    }

    private void ReleaseMenus()
    {
        settingsMenu?.Dispose();
        settingsMenu = null;
        selectionMenus?.Dispose();
        selectionMenus = null;
    }

    private void Release()
    {
        // The scene may already have destroyed the native HUD objects.
        var previousSkin = skin;
        skin = null;
        owner = null;
        try
        {
            previousSkin?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.LogError($"Could not release interface: {ex}");
        }
    }

    private void OnDestroy()
    {
        NativeMessagePatch.SetEnabled(false);
        harmony?.UnpatchSelf();
        playerCards?.Dispose();
        artwork?.Dispose();
    }

    private void OnEnable() => Canvas.preWillRenderCanvases += BeforeCanvasRender;
    private void OnApplicationQuit() => quitting = true;

    private void OnDisable()
    {
        NativeMessagePatch.SetEnabled(false);
        Canvas.preWillRenderCanvases -= BeforeCanvasRender;
        if (updateCheck != null) StopCoroutine(updateCheck);
        updateCheck = null;
        updateNotice?.Dispose();
        ReleaseMenus();
        Release();
        if (!quitting && harmony != null) EquipmentInventory.Refresh(false);
    }
}
