using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace ArmoryCleaner;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/armorycleaner";
    private const string ShortCommand = "/acleaner";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    internal static Configuration Config { get; private set; } = null!;
    internal static Discarder Discarder { get; private set; } = null!;

    private readonly WindowSystem windowSystem = new("ArmoryCleaner");
    private readonly MainWindow mainWindow;

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (Config.Normalize())
        {
            SaveConfig();
            Log.Info("Migrated settings and removed duplicate protected items.");
        }

        Discarder = new Discarder();
        mainWindow = new MainWindow();
        windowSystem.AddWindow(mainWindow);

        var info = new CommandInfo(OnCommand) { HelpMessage = "Open Armory Cleaner." };
        CommandManager.AddHandler(Command, info);
        CommandManager.AddHandler(ShortCommand, new CommandInfo(OnCommand) { HelpMessage = "Open Armory Cleaner.", ShowInHelp = false });

        PluginInterface.UiBuilder.Draw += windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi += mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += mainWindow.Toggle;
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= mainWindow.Toggle;

        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(ShortCommand);

        Discarder.Dispose();
        windowSystem.RemoveAllWindows();
    }

    internal static void SaveConfig() => PluginInterface.SavePluginConfig(Config);

    private void OnCommand(string command, string args) => mainWindow.Toggle();
}
