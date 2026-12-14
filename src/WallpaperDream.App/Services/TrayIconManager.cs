using System.Drawing;
using System.Windows.Forms;
using WallpaperDream.Core.Services;

namespace WallpaperDream.App.Services;

public sealed class TrayIconManager : IDisposable
{
    private sealed class ThemeTrayColorTable(bool isLcars) : ProfessionalColorTable
    {
        private readonly Color _bg = isLcars ? Color.FromArgb(0, 0, 0) : Color.FromArgb(21, 17, 34);
        private readonly Color _border = isLcars ? Color.FromArgb(255, 153, 0) : Color.FromArgb(53, 42, 84);
        private readonly Color _itemBorder = isLcars ? Color.FromArgb(255, 204, 153) : Color.FromArgb(139, 92, 246);
        private readonly Color _selected = isLcars ? Color.FromArgb(40, 26, 0) : Color.FromArgb(40, 32, 66);

        public override Color MenuStripGradientBegin => _bg;
        public override Color MenuStripGradientEnd => _bg;
        public override Color ToolStripDropDownBackground => _bg;
        public override Color ImageMarginGradientBegin => _bg;
        public override Color ImageMarginGradientMiddle => _bg;
        public override Color ImageMarginGradientEnd => _bg;
        public override Color MenuBorder => _border;
        public override Color MenuItemBorder => _itemBorder;
        public override Color MenuItemSelected => _selected;
        public override Color SeparatorDark => _border;
        public override Color SeparatorLight => _border;
    }

    private readonly WallpaperService _wallpaperService;
    private readonly CursorWarpService _cursorWarpService;
    private readonly Action _onShowMain;
    private readonly Action _onOpenPicker;
    private readonly Action? _onOpenAbout;
    private readonly Action? _onOpenFeedback;
    private readonly Action? _onIdentifyScreens;
    private readonly Action _onExit;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private bool? _lastIsLcars;

    public TrayIconManager(
        WallpaperService wallpaperService,
        CursorWarpService cursorWarpService,
        Action onShowMain,
        Action onOpenPicker,
        Action onExit,
        Action? onOpenAbout = null,
        Action? onOpenFeedback = null,
        Action? onIdentifyScreens = null)
    {
        _wallpaperService = wallpaperService;
        _cursorWarpService = cursorWarpService;
        _onShowMain = onShowMain;
        _onOpenPicker = onOpenPicker;
        _onExit = onExit;
        _onOpenAbout = onOpenAbout;
        _onOpenFeedback = onOpenFeedback;
        _onIdentifyScreens = onIdentifyScreens;

        bool isLcars = string.Equals(_wallpaperService.Config.Theme, "Lcars", StringComparison.OrdinalIgnoreCase);
        _lastIsLcars = isLcars;
        _menu = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new ThemeTrayColorTable(isLcars)),
            ForeColor = isLcars ? Color.FromArgb(255, 204, 153) : Color.FromArgb(244, 241, 250),
            BackColor = isLcars ? Color.FromArgb(0, 0, 0) : Color.FromArgb(21, 17, 34)
        };

        _notifyIcon = new NotifyIcon
        {
            Icon = App.LoadAppIcon(),
            Text = "Wallpaper Dream — Made by Arrssenne",
            Visible = true,
            ContextMenuStrip = _menu
        };
        _notifyIcon.DoubleClick += (_, _) => _onShowMain();

        _menu.Opening += (_, _) => RebuildMenu();
        RebuildMenu();
    }

    public void RebuildMenu()
    {
        bool isLcars = string.Equals(_wallpaperService.Config.Theme, "Lcars", StringComparison.OrdinalIgnoreCase);
        Color backColor = isLcars ? Color.FromArgb(0, 0, 0) : Color.FromArgb(21, 17, 34);
        Color foreColor = isLcars ? Color.FromArgb(255, 204, 153) : Color.FromArgb(244, 241, 250);

        if (_lastIsLcars != isLcars)
        {
            _menu.Renderer = new ToolStripProfessionalRenderer(new ThemeTrayColorTable(isLcars));
            _lastIsLcars = isLcars;
        }
        _menu.BackColor = backColor;
        _menu.ForeColor = foreColor;

        _menu.Items.Clear();

        var header = new ToolStripMenuItem(isLcars ? "WALLPAPER DREAM // LCARS 47" : "Wallpaper Dream (Arrssenne)")
        {
            Enabled = false,
            ForeColor = foreColor,
            BackColor = backColor
        };
        _menu.Items.Add(header);
        _menu.Items.Add(new ToolStripSeparator());

        _menu.Items.Add(CreateItem(Loc.T("Open Main Window", "Ouvrir la fenêtre principale"), _onShowMain, foreColor, backColor));
        _menu.Items.Add(CreateItem(Loc.T("Quick Visual Picker", "Sélecteur visuel rapide"), _onOpenPicker, foreColor, backColor));
        _menu.Items.Add(new ToolStripSeparator());

        _menu.Items.Add(CreateItem(Loc.T("Global Random (all screens)", "Aléatoire Global (tous les écrans)"), () => _ = _wallpaperService.RandomAllAsync(), foreColor, backColor));
        string sfwLabel = _wallpaperService.IsSafeModeActive
            ? Loc.T("Exit SFW Mode (restore)", "Quitter le Mode SFW (restaurer)")
            : Loc.T("SFW Mode (base wallpapers)", "Mode SFW (fonds de base)");
        _menu.Items.Add(CreateItem(sfwLabel, () => _ = _wallpaperService.ToggleSafeModeAsync(), foreColor, backColor));

        if (_wallpaperService.Config.Scenes.Count > 0)
        {
            var scenesSub = new ToolStripMenuItem(Loc.T("Scenes", "Scènes"))
            {
                ForeColor = foreColor,
                BackColor = backColor
            };
            foreach (var scene in _wallpaperService.Config.Scenes)
            {
                string scId = scene.Id;
                string label = string.IsNullOrWhiteSpace(scene.Name) ? scId : scene.Name;
                scenesSub.DropDownItems.Add(CreateItem(label, () => _ = _wallpaperService.ApplySceneAsync(scId), foreColor, backColor));
            }
            _menu.Items.Add(scenesSub);
        }

        foreach (var mon in _wallpaperService.Monitors)
        {
            int idx = mon.Index;
            string monTitle = mon.IsLocked
                ? Loc.T($"🔒 Screen {idx} ({mon.Width}×{mon.Height})", $"🔒 Écran {idx} ({mon.Width}×{mon.Height})")
                : Loc.T($"Screen {idx} ({mon.Width}×{mon.Height})", $"Écran {idx} ({mon.Width}×{mon.Height})");
            var sub = new ToolStripMenuItem(monTitle)
            {
                ForeColor = foreColor,
                BackColor = backColor
            };
            sub.DropDownItems.Add(CreateItem(Loc.T("Random (active folder)", "Aléatoire (dossier actif)"), () => _ = _wallpaperService.RandomScreenAsync(idx, "ACTIVE"), foreColor, backColor));
            var profile = _wallpaperService.GetProfile(mon);
            if (profile is not null)
            {
                for (int f = 0; f < profile.Folders.Count; f++)
                {
                    var folder = profile.Folders[f];
                    string letter = f < 26 ? ((char)('A' + f)).ToString() : (f + 1).ToString();
                    string fId = folder.Id;
                    sub.DropDownItems.Add(CreateItem(Loc.T($"Folder {letter} — {folder.Name}", $"Dossier {letter} — {folder.Name}"), () => _ = _wallpaperService.RandomScreenAsync(idx, fId), foreColor, backColor));
                }
            }
            sub.DropDownItems.Add(CreateItem(Loc.T("Previous wallpaper", "Fond précédent"), () => _ = _wallpaperService.PreviousWallpaperAsync(idx), foreColor, backColor));
            sub.DropDownItems.Add(CreateItem(Loc.T("Next wallpaper", "Fond suivant"), () => _ = _wallpaperService.NextWallpaperAsync(idx), foreColor, backColor));
            sub.DropDownItems.Add(CreateItem(
                mon.IsLocked
                    ? Loc.T("Unlock screen", "Déverrouiller l'écran")
                    : Loc.T("Lock screen (pin wallpaper)", "Verrouiller l'écran (épingler le fond)"),
                () => _wallpaperService.ToggleScreenLock(idx), foreColor, backColor));
            sub.DropDownItems.Add(CreateItem(Loc.T("SFW wallpaper (this screen)", "Fond SFW (cet écran)"), () => _ = _wallpaperService.ApplySafeModeScreenAsync(idx), foreColor, backColor));
            sub.DropDownItems.Add(CreateItem(Loc.T("Teleport cursor here", "Téléporter le curseur ici"), () => _cursorWarpService.WarpToScreen(idx), foreColor, backColor));
            _menu.Items.Add(sub);
        }

        _menu.Items.Add(CreateItem(Loc.T("Cursor: Next screen (1→2→3)", "Curseur : Écran suivant (1→2→3)"), () => _cursorWarpService.WarpNext(), foreColor, backColor));
        _menu.Items.Add(CreateItem(Loc.T("Cursor: Previous screen", "Curseur : Écran précédent"), () => _cursorWarpService.WarpPrevious(), foreColor, backColor));

        string pauseText;
        if (_wallpaperService.IsTimerPaused)
        {
            pauseText = Loc.T("Resume Timer (paused)", "Reprendre la minuterie (en pause)");
        }
        else if (_wallpaperService.IsAutoPausedByFullscreen)
        {
            pauseText = Loc.T("Pause Timer (🎮 auto-paused in fullscreen)", "Mettre en pause (🎮 pause auto plein écran)");
        }
        else if (_wallpaperService.GetNextRotationRemaining() is { } rem)
        {
            if (rem.TotalSeconds < 60)
            {
                pauseText = Loc.T("Pause Timer (⏱ next in < 1 min)", "Mettre la minuterie en pause (⏱ < 1 min)");
            }
            else
            {
                int mins = (int)Math.Ceiling(rem.TotalMinutes);
                pauseText = Loc.T($"Pause Timer (⏱ next in {mins}m)", $"Mettre la minuterie en pause (⏱ {mins} min)");
            }
        }
        else
        {
            pauseText = Loc.T("Pause Timer", "Mettre la minuterie en pause");
        }
        _menu.Items.Add(CreateItem(pauseText, () => _wallpaperService.ToggleTimerPause(), foreColor, backColor));

        if (_onIdentifyScreens is not null)
        {
            _menu.Items.Add(CreateItem(Loc.T("Identify screens (1 / 2 / 3)", "Identifier les écrans (1 / 2 / 3)"), _onIdentifyScreens, foreColor, backColor));
        }

        _menu.Items.Add(new ToolStripSeparator());
        if (_onOpenFeedback is not null)
        {
            _menu.Items.Add(CreateItem(Loc.T("Feedback & Suggestions...", "Avis & Suggestions..."), _onOpenFeedback, foreColor, backColor));
        }
        if (_onOpenAbout is not null)
        {
            _menu.Items.Add(CreateItem(Loc.T("About Wallpaper Dream (?)", "À propos de Wallpaper Dream (?)"), _onOpenAbout, foreColor, backColor));
        }
        _menu.Items.Add(CreateItem(Loc.T("Quit Wallpaper Dream", "Quitter Wallpaper Dream"), _onExit, foreColor, backColor));
    }

    private static ToolStripMenuItem CreateItem(string text, Action onClick, Color foreColor, Color backColor)
    {
        var item = new ToolStripMenuItem(text)
        {
            ForeColor = foreColor,
            BackColor = backColor
        };
        item.Click += (_, _) => onClick();
        return item;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
    }
}
