using Photino.NET;

namespace PhotinoX.App.Dashboard;

internal static class DashboardMenu
{
    public const string OpenDetailsId = "open-details";
    public const string CloseDetailsId = "close-details";

    public static PhotinoMenu BuildMainWindowMenu()
    {
        var file = PhotinoMenuItem.Submenu("file", "File");
        var closeDetails = PhotinoMenuItem.Command(CloseDetailsId, "Close Details").SetEnabled(false);
        file.Items
            .AddCommand(OpenDetailsId, "Open Details", shortcut: OpenDetailsShortcut())
            .AddItem(closeDetails)
            .AddSeparator()
            .AddCommand("quit", "Quit", PhotinoMenuItemRole.Quit);

        return new PhotinoMenu()
            .AddSubmenu(file)
            .AddSubmenu(BuildViewMenu())
            .AddSubmenu(BuildWindowMenu())
            .AddSubmenu(BuildHelpMenu());
    }

    public static PhotinoMenu BuildApplicationMenu()
    {
        var file = PhotinoMenuItem.Submenu("file", "File");
        file.Items.AddCommand(CloseDetailsId, "Close Details", shortcut: CloseDetailsShortcut());

        return new PhotinoMenu()
            .AddSubmenu(file)
            .AddSubmenu(BuildViewMenu())
            .AddSubmenu(BuildWindowMenu())
            .AddSubmenu(BuildHelpMenu());
    }

    private static PhotinoMenuShortcut OpenDetailsShortcut()
        => new("O", PhotinoMenuShortcutModifiers.Control);

    private static PhotinoMenuShortcut CloseDetailsShortcut()
        => new("Q", PhotinoMenuShortcutModifiers.Control);

    private static PhotinoMenuShortcut ZoomInShortcut()
        => new("=", PhotinoMenuShortcutModifiers.Primary);

    private static PhotinoMenuShortcut ZoomOutShortcut()
        => new("-", PhotinoMenuShortcutModifiers.Primary);

    private static PhotinoMenuShortcut ResetZoomShortcut()
        => new("0", PhotinoMenuShortcutModifiers.Primary);

    private static PhotinoMenuItem BuildViewMenu()
    {
        var view = PhotinoMenuItem.Submenu("view", "View");
        view.Items
            .AddCommand("reload", "Reload", PhotinoMenuItemRole.Reload)
            .AddSeparator()
            .AddCommand("zoom-in", "Zoom In", PhotinoMenuItemRole.ZoomIn, ZoomInShortcut())
            .AddCommand("zoom-out", "Zoom Out", PhotinoMenuItemRole.ZoomOut, ZoomOutShortcut())
            .AddCommand("reset-zoom", "Reset Zoom", PhotinoMenuItemRole.ResetZoom, ResetZoomShortcut())
            .AddSeparator()
            .AddCommand("toggle-fullscreen", "Toggle Full Screen", PhotinoMenuItemRole.ToggleFullScreen);
        return view;
    }

    private static PhotinoMenuItem BuildWindowMenu()
    {
        var window = PhotinoMenuItem.Submenu("window-menu", "Window", PhotinoMenuItemRole.WindowMenu);
        window.Items
            .AddCommand("window-minimize", "Minimize Window", PhotinoMenuItemRole.MinimizeWindow)
            .AddCommand("window-maximize", "Maximize Window", PhotinoMenuItemRole.MaximizeWindow)
            .AddCommand("window-close", "Close Window", PhotinoMenuItemRole.CloseWindow);
        return window;
    }

    private static PhotinoMenuItem BuildHelpMenu()
    {
        var help = PhotinoMenuItem.Submenu("help-menu", "Help", PhotinoMenuItemRole.HelpMenu);
        help.Items.AddCommand("about", "About PhotinoX Dashboard", PhotinoMenuItemRole.About);
        return help;
    }
}
