using BazaarAccess.Core;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using System.Reflection;

namespace BazaarAccess;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
public class Plugin : BaseUnityPlugin
{
    internal static new ManualLogSource Logger;
    internal static Plugin Instance { get; private set; }
    private static Harmony _harmony;
    internal static ConfigEntry<bool> UseBatchedCombatMode;
    internal static ConfigEntry<ControllerMode> ControllerMode;
    internal static ConfigEntry<bool> TestMode;
    internal static ConfigEntry<bool> LogKeysAndSpeech;
    internal static ConfigEntry<bool> CosmeticDescriptions;
    internal static ConfigEntry<Gameplay.DescriptionMode> ShopDescriptions;
    internal static ConfigEntry<Gameplay.DescriptionMode> HeroMenuLooks;
    internal static ConfigEntry<Gameplay.DescriptionMode> RunStartLook;
    internal static ConfigEntry<Gameplay.DescriptionMode> BoardStashLooks;
    internal static ConfigEntry<Gameplay.DescriptionMode> PvpOpponentLooks;

    private void Awake()
    {
        Instance = this;
        Logger = base.Logger;

        // Initialize config
        UseBatchedCombatMode = Config.Bind(
            "Combat",
            "UseBatchedMode",
            true,  // Default: batched mode (original)
            "True = batched wave announcements with auto health. False = individual per-card announcements."
        );

        ControllerMode = Config.Bind(
            "Controller",
            "Mode",
            Core.ControllerMode.Hybrid,
            "Hybrid = in a run the game's own controller navigation is used and the mod reads the focus (View switches to the mod's navigation, hold RT for quick info); menus use the mod's navigation. KeyboardEmulation = the controller always drives the mod's navigation. GameOnly = the mod never handles the controller."
        );

        CosmeticDescriptions = Config.Bind(
            "Accessibility",
            "CosmeticDescriptions",
            true,
            "True = the collection says what each cosmetic looks like after its name. The full description is on the I key either way."
        );

        ShopDescriptions = Config.Bind(
            "Accessibility",
            "ShopDescriptions",
            Gameplay.DescriptionMode.Full,
            "What is said about a merchant or event host when you arrive: Full = their name and a full description of how they look, Short = their name and a one-sentence look, Off = their name only. L reads the full description at any time."
        );

        // Moments that show off the cosmetics you chose (Gameplay/LoadoutLooks.cs).
        HeroMenuLooks = Config.Bind(
            "Accessibility",
            "HeroMenuLooks",
            Gameplay.DescriptionMode.Short,
            "The Looks tab of the hero menu (V, then Right past Skills), listing your equipped cosmetics: Full or Short descriptions as you move through it, or Off for names only. Enter reads one in full either way."
        );

        RunStartLook = Config.Bind(
            "Accessibility",
            "RunStartLook",
            Gameplay.DescriptionMode.Full,
            "When a run starts, your hero is introduced in their skin: Full or Short description, or Off for the skin's name only."
        );

        BoardStashLooks = Config.Bind(
            "Accessibility",
            "BoardStashLooks",
            Gameplay.DescriptionMode.Full,
            "The first time each run you go to your board or open your stash, its cosmetic is described: Full, Short, or Off to say nothing."
        );

        PvpOpponentLooks = Config.Bind(
            "Accessibility",
            "PvpOpponentLooks",
            Gameplay.DescriptionMode.Short,
            "When a PvP fight starts, the opponent's hero skin and board are described: Full, Short, or Off to say nothing."
        );

        LogKeysAndSpeech = Config.Bind(
            "Debug",
            "LogKeysAndSpeech",
            true,
            "Writes each key you press and each line the mod speaks to BepInEx/LogOutput.log, so a bug you report can be traced afterwards. The log starts fresh each time the game starts."
        );

        TestMode = Config.Bind(
            "Debug",
            "TestMode",
            false,
            "Developer testing: logs every spoken line and runs commands from BepInEx/BazaarAccess-commands.txt."
        );

        TolkWrapper.Muted = TestCommandRunner.MuteRequested;

        // Load the mod's texts before anything can speak.
        Loc.Initialize();

        // Initialize Tolk with error handling
        if (TolkWrapper.Initialize())
        {
            TolkWrapper.Speak(Loc.T("mod.loaded"));
        }

        // Create keyboard navigator
        KeyboardNavigator.Create(gameObject);
        GamepadNavigator.Create(gameObject);
        TestCommandRunner.Create(gameObject);

        // Apply Harmony patches. Patch each class individually so that a single failing
        // patch (e.g. a game type removed/renamed by an update) only disables that one hook
        // instead of aborting the whole mod like PatchAll() does.
        _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
        int patched = 0, failed = 0;
        foreach (var type in Assembly.GetExecutingAssembly().GetTypes())
        {
            try
            {
                var processor = _harmony.CreateClassProcessor(type);
                var result = processor.Patch();
                if (result != null && result.Count > 0)
                    patched++;
            }
            catch (System.Exception ex)
            {
                failed++;
                Logger.LogError($"Failed to apply patch class {type.FullName}: {ex.Message}");
            }
        }
        Logger.LogInfo($"Harmony patches applied: {patched} class(es) patched, {failed} failed");

        Logger.LogInfo($"Plugin {MyPluginInfo.PLUGIN_GUID} loaded");
    }

    private void OnDestroy()
    {
        KeyboardNavigator.Destroy();
        GamepadNavigator.Destroy();
        _harmony?.UnpatchSelf();
        Loc.Shutdown();
        TolkWrapper.Shutdown();
    }
}
