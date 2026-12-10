using System.Drawing;
using System.Windows.Forms;
using WallpaperDream.Core.Services;

namespace WallpaperDream.App.Services;

public sealed class TrayIconManager : IDisposable
{
    private sealed class DarkTrayColorTable : ProfessionalColorTable
    {
        public override Color MenuStripGradientBegin => Color.FromArgb(21, 17, 34);
        public override Color MenuStripGradientEnd => Color.FromArgb(21, 17, 34);
        public override Color ToolStripDropDownBackground => Color.FromArgb(21, 17, 34);
        public override Color ImageMarginGradientBegin => Color.FromArgb(21, 17, 34);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(21, 17, 34);
        public override Color ImageMarginGradientEnd => Color.FromArgb(21, 17, 34);
        public override Color MenuBorder => Color.FromArgb(53, 42, 84);
        public override Color MenuItemBorder => Color.FromArgb(139, 92, 246);
        public override Color MenuItemSelected => Color.FromArgb(40, 32, 66);
        public override Color SeparatorDark => Color.FromArgb(53, 42, 84);
        public override Color SeparatorLight => Color.FromArgb(53, 42, 84);
    }

    private readonly WallpaperService _wallpaperService;
    private readonly CursorWarpService _cursorWarpService;
    private readonly Action _onShowMain;
    private readonly Action _onOpenPicker;
    private readonly Action? _onOpenAbout;
    private readonly Action _onExit;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;

    public TrayIconManager(
        WallpaperService wallpaperService,
        CursorWarpService cursorWarpService,
        Action onShowMain,
        Action onOpenPicker,
        Action onExit,
        Action? onOpenAbout = null)
    {
        _wallpaperService = wallpaperService;
        _cursorWarpService = cursorWarpService;
        _onShowMain = onShowMain;
        _onOpenPicker = onOpenPicker;
        _onExit = onExit;
        _onOpenAbout = onOpenAbout;

        _menu = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new DarkTrayColorTable()),
            ForeColor = Color.FromArgb(244, 241, 250),
            BackColor = Color.FromArgb(21, 17, 34)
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
        _menu.Items.Clear();

        var header = new ToolStripMenuItem("Wallpaper Dream (Arrssenne)") { Enabled = false };
        _menu.Items.Add(header);
        _menu.Items.Add(new ToolStripSeparator());

        _menu.Items.Add(CreateItem("Ouvrir la fenêtre principale", _onShowMain));
        _menu.Items.Add(CreateItem("Sélecteur visuel rapide", _onOpenPicker));
        _menu.Items.Add(new ToolStripSeparator());

        _menu.Items.Add(CreateItem("Aléatoire Global (tous les écrans)", () => _ = _wallpaperService.RandomAllAsync()));
        string sfwLabel = _wallpaperService.IsSafeModeActive
            ? "Quitter le Mode SFW (restaurer)"
            : "Mode SFW (fonds de base)";
        _menu.Items.Add(CreateItem(sfwLabel, () => _ = _wallpaperService.ToggleSafeModeAsync()));

        foreach (var mon in _wallpaperService.Monitors)
        {
            int idx = mon.Index;
            var sub = new ToolStripMenuItem($"Écran {idx} ({mon.Width}×{mon.Height})")
            {
                ForeColor = Color.FromArgb(244, 241, 250)
            };
            sub.DropDownItems.Add(CreateItem("Aléatoire (dossier actif)", () => _ = _wallpaperService.RandomScreenAsync(idx, "ACTIVE")));
            var profile = _wallpaperService.GetProfile(mon);
            if (profile is not null)
            {
                for (int f = 0; f < profile.Folders.Count; f++)
                {
                    var folder = profile.Folders[f];
                    string letter = f < 26 ? ((char)('A' + f)).ToString() : (f + 1).ToString();
                    string fId = folder.Id;
                    sub.DropDownItems.Add(CreateItem($"Dossier {letter} — {folder.Name}", () => _ = _wallpaperService.RandomScreenAsync(idx, fId)));
                }
            }
            sub.DropDownItems.Add(CreateItem("Fond précédent", () => _ = _wallpaperService.PreviousWallpaperAsync(idx)));
            sub.DropDownItems.Add(CreateItem("Fond SFW (cet écran)", () => _ = _wallpaperService.ApplySafeModeScreenAsync(idx)));
            sub.DropDownItems.Add(CreateItem("Téléporter le curseur ici", () => _cursorWarpService.WarpToScreen(idx)));
            _menu.Items.Add(sub);
        }

        _menu.Items.Add(CreateItem("Curseur : Écran suivant (1→2→3)", () => _cursorWarpService.WarpNext()));
        _menu.Items.Add(CreateItem("Curseur : Écran précédent", () => _cursorWarpService.WarpPrevious()));

        string pauseText = _wallpaperService.IsTimerPaused ? "Reprendre la minuterie" : "Mettre la minuterie en pause";
        _menu.Items.Add(CreateItem(pauseText, () => _wallpaperService.ToggleTimerPause()));

        _menu.Items.Add(new ToolStripSeparator());
        if (_onOpenAbout is not null)
        {
            _menu.Items.Add(CreateItem("À propos de Wallpaper Dream (?)", _onOpenAbout));
        }
        _menu.Items.Add(CreateItem("Quitter Wallpaper Dream", _onExit));
    }

    private static ToolStripMenuItem CreateItem(string text, Action onClick)
    {
        var item = new ToolStripMenuItem(text)
        {
            ForeColor = Color.FromArgb(244, 241, 250),
            BackColor = Color.FromArgb(21, 17, 34)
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
