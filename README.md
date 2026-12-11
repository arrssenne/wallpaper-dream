# Wallpaper Dream

> **Version:** `v1.1.0` • **Author / Auteur:** [Arrssenne](https://github.com/arrssenne) • **Platform:** Windows 10/11 (x64)

[English](#english) • [Français](#français)

---

## English

Lightweight native Windows background manager (**C# / .NET 9 WPF**) running in the **System Tray** to control wallpapers across `1..N` monitors (landscape & portrait), warp your cursor between screens, and trigger actions from a **Stream Deck**.

### Key Features

- **Dynamic multi-monitor support (`1..N` screens):** automatically detects connected displays (resolution, landscape/portrait orientation, physical layout) and binds settings reliably by PnP hardware `DevicePath` via Windows `IDesktopWallpaper` COM API.
- **Unlimited folders & real-time watching:** assign as many source folders per screen as you want (e.g., *Day*, *Night*, *Favorites*) with optional subfolders, live `FileSystemWatcher` detection for newly added images, and anti-repeat history (**Previous**).
- **Quick Visual Picker & full-screen loupe:** virtualized high-clarity thumbnail grid (`640 px` Lanczos3 cache, `.jpg`, `.jpeg`, `.png`, `.webp`, `.bmp`, automatic EXIF orientation), instant search/sort, and full-resolution zoomable preview (**`🔍`** or middle-click).
- **Per-screen fit modes & Ambient Blur:** choose `Fill`, `Fit`, `Stretch`, or `Center` independently per monitor, **Ambient Blurred Fill** (automatically trims baked-in black bars in memory without ever modifying your originals), and custom bar colors (`#RRGGBB`, Windows color picker, 5 quick presets).
- **SFW Mode (toggle & per-screen):** switch all monitors to your configured base wallpapers in one click or hotkey and press again to restore your previous wallpapers and timer state, or apply SFW to a single screen.
- **Cursor Warp:** jump the mouse cursor across monitors (`1→2→3` / previous) or directly to a specific screen (center or remembered position) with an optional visual pulse ring.
- **Global hotkeys & auto-rotation timers:** live hotkey capture (`F13`–`F24`, numpad, `Ctrl+Shift+1`, etc.), global or per-screen timers with **Pause / Resume**.
- **Local HTTP API & silent Stream Deck CLI (`wallctl.exe`):** local HTTP server on `127.0.0.1:8771` (automatic free-port fallback + `runtime.json`) and zero-console-flash `wallctl.exe` (`WinExe`).
- **Bilingual EN / FR live switching:** starts in **English by default**, switch instantly between **English** and **Français** in **Settings** without restarting.
- **Built-in Feedback menu (`💬 Feedback`):** open a pre-filled **GitHub Issue** (what you like, dislike, and feature ideas) or copy formatted feedback with zero personal file paths.
- **100% local & portable:** zero telemetry, portable `config.json` (next to the executable or `%LOCALAPPDATA%\WallpaperDream`), `(X)` minimizes to the System Tray, optional Windows startup (`--minimized`).

### Installation & Launch

#### Option 1 — Standalone build (recommended, no installation required)

1. Download `WallpaperDream_v1.1.0_win-x64.zip` from **[Releases](https://github.com/arrssenne/wallpaper-dream/releases)**.
2. Extract the archive anywhere.
3. Run `WallpaperDream.exe` (no `.NET` runtime installation required).

#### Option 2 — Build from source

Requirements: Windows 10/11 (x64) and **[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)**.

```powershell
git clone https://github.com/arrssenne/wallpaper-dream.git
cd wallpaper-dream
```

- **Quick dev launch:** double-click `Lancer_Wallpaper_Dream.bat` or run `Build_Dev.bat` (outputs `app\WallpaperDream.exe` and `app\wallctl.exe`).
- **Standalone publish (`SingleFile win-x64`):** run `Publier_Autonome.bat` (outputs `dist\WallpaperDream.exe` and `dist\wallctl.exe`).
- **Unit tests (`25 passed`):**
  ```powershell
  dotnet test WallpaperDream.sln -c Release
  ```

### Stream Deck Integration (`wallctl.exe` & HTTP API)

Copy ready-to-use commands directly from the **Stream Deck & API** tab:

| Action | `wallctl.exe` command | HTTP route (`http://127.0.0.1:8771`) |
| --- | --- | --- |
| JSON status | `wallctl status` | `GET /api/status` |
| Open Quick Visual Picker | `wallctl picker [screen]` | `POST /api/ui/picker[?screen=1]` |
| Global Random | `wallctl random all` | `POST /api/wallpaper/random/all` |
| Random Screen / Folder A or B | `wallctl random <screen> [A\|B]` | `POST /api/wallpaper/random/{screen}[?folder=A]` |
| Previous wallpaper | `wallctl prev <screen>` | `POST /api/wallpaper/prev/{screen}` |
| SFW Mode (toggle) | `wallctl safe` | `POST /api/wallpaper/safe` |
| SFW wallpaper (single screen) | `wallctl safe <screen>` | `POST /api/wallpaper/safe/{screen}` |
| Cursor: next / previous screen | `wallctl cursor next` / `prev` | `POST /api/cursor/next` / `prev` |
| Cursor: direct screen | `wallctl cursor screen <screen>` | `POST /api/cursor/screen/{screen}` |
| Timer: Pause / Resume | `wallctl timer toggle` | `POST /api/timer/toggle` |

### Repository Structure

- `WallpaperDream.sln` — .NET 9 solution
- `Directory.Build.props` — Redirects intermediate `bin`/`obj` folders to `%TEMP%\WallpaperDream_build`
- `src/WallpaperDream.Core/` — Multi-monitor engine, image processing (`SixLabors.ImageSharp`), folder watchers, local HTTP API, and Win32/COM interop
- `src/WallpaperDream.App/` — WPF UI (`MainWindow`, `PickerWindow`, `ImagePreviewWindow`, `AboutWindow`, `FeedbackWindow`, `MonitorMapControl`, `CursorPulseWindow`, `TrayIconManager`) and `Resources/Strings.{en,fr}.xaml`
- `src/WallpaperDream.Cli/` — Silent CLI client (`wallctl.exe`)
- `tests/WallpaperDream.Tests/` — xUnit test suite
- `Build_Dev.bat`, `Lancer_Wallpaper_Dream.bat`, `Publier_Autonome.bat` — Windows build and publish scripts

### Support & License

- ☕ **[Support on Ko-fi](https://ko-fi.com/aobasuzukaze635628471)**
- Distributed under the **MIT License** — see [LICENSE](LICENSE).

---

## Français

Gestionnaire natif Windows léger (**C# / .NET 9 WPF**) fonctionnant en arrière-plan dans la zone de notification (**System Tray**) pour piloter vos fonds d'écran multi-écrans (`1..N` moniteurs, paysage et portrait), téléporter votre curseur entre écrans et automatiser vos actions depuis un **Stream Deck**.

### Fonctionnalités principales

- **Multi-écrans dynamique (`1..N` moniteurs) :** détection automatique des écrans (résolution, orientation paysage/portrait, position physique) et association stable par identifiant matériel PnP via l'API COM Windows `IDesktopWallpaper`.
- **Dossiers illimités & surveillance temps réel :** assignez autant de dossiers que vous voulez par écran (ex. *Jour*, *Nuit*, *Favoris*) avec sous-dossiers optionnels, détection automatique des nouveaux fichiers (`FileSystemWatcher`) et historique anti-répétition (**Précédent**).
- **Sélecteur visuel rapide & loupe plein écran :** grille virtualisée de miniatures haute netteté (`640 px` Lanczos3 en cache, `.jpg`, `.jpeg`, `.png`, `.webp`, `.bmp`, correction EXIF automatique), recherche/tri et aperçu grand format zoomable (**`🔍`** ou clic molette).
- **Ajustement indépendant par écran & flou ambiant :** choix entre `Remplir (Fill)`, `Ajuster (Fit)`, `Étirer (Stretch)` et `Centrer (Center)` par écran, **fond flouté ambiant** (retrait automatique en mémoire des bandes noires intégrées sans jamais modifier vos fichiers originaux) et choix libre de la couleur des bandes (`#RRGGBB`, palette Windows, 5 pastilles rapides).
- **Mode SFW (aller / retour & par écran) :** bascule instantanée vers vos fonds d'écran de base configurés par écran (mémorise les fonds précédents et l'état de la minuterie pour les restaurer au second appui), plus application SFW ciblée sur un seul écran.
- **Téléportation rapide du curseur :** saut d'écran en écran (`1→2→3` / précédent) ou téléportation directe sur un écran précis (centre ou dernière position mémorisée) avec effet visuel lumineux optionnel.
- **Raccourcis clavier globaux & minuterie :** capture directe dans l'interface (y compris `F13`–`F24`, pavé numérique, `Ctrl+Shift+1`...), minuterie globale ou par écran avec bouton **Pause / Reprendre**.
- **API HTTP locale & CLI Stream Deck (`wallctl.exe`) :** serveur HTTP local sur `127.0.0.1:8771` (repli automatique sur port libre + `runtime.json`) et utilitaire CLI silencieux (`WinExe`, sans flash de console).
- **Bilingue Anglais / Français :** démarre en **anglais par défaut**, avec changement instantané **English / Français** dans **Settings / Paramètres** sans redémarrer.
- **Fenêtre Feedback & Suggestions (`💬 Avis`) :** bouton dédié (barre du haut, fenêtre `?` et System Tray) pour envoyer une *GitHub Issue* pré-remplie (ce que l'utilisateur aime, n'aime pas, et les idées d'améliorations) ou copier l'avis.
- **100 % local & portable :** aucune télémétrie, configuration sauvegardée dans `config.json` (à côté de l'exécutable ou dans `%LOCALAPPDATA%\WallpaperDream`), bouton `(X)` qui réduit dans le System Tray et démarrage Windows optionnel (`--minimized`).

### Installation & lancement

#### Option 1 — Version autonome (recommandée, sans installation)

1. Téléchargez `WallpaperDream_v1.1.0_win-x64.zip` depuis la section **[Releases](https://github.com/arrssenne/wallpaper-dream/releases)**.
2. Extrayez l'archive dans le dossier de votre choix.
3. Lancez `WallpaperDream.exe` (aucune installation du runtime `.NET` requise).

#### Option 2 — Compiler depuis les sources

Prérequis : Windows 10/11 (x64) et **[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)**.

```powershell
git clone https://github.com/arrssenne/wallpaper-dream.git
cd wallpaper-dream
```

- **Lancement rapide (dev) :** double-cliquez sur `Lancer_Wallpaper_Dream.bat` ou exécutez `Build_Dev.bat` (génère `app\WallpaperDream.exe` et `app\wallctl.exe`).
- **Publication autonome (`SingleFile win-x64`) :** exécutez `Publier_Autonome.bat` (génère `dist\WallpaperDream.exe` et `dist\wallctl.exe`).
- **Tests unitaires (`25 passed`) :**
  ```powershell
  dotnet test WallpaperDream.sln -c Release
  ```

### Intégration Stream Deck (`wallctl.exe` & API HTTP)

L'application expose des commandes prêtes à copier depuis l'onglet **Stream Deck & API** :

| Action | Commande `wallctl.exe` | Route HTTP (`http://127.0.0.1:8771`) |
| --- | --- | --- |
| État des écrans (JSON) | `wallctl status` | `GET /api/status` |
| Ouvrir le Sélecteur Visuel | `wallctl picker [screen]` | `POST /api/ui/picker[?screen=1]` |
| Aléatoire Global | `wallctl random all` | `POST /api/wallpaper/random/all` |
| Aléatoire Écran / Dossier A ou B | `wallctl random <screen> [A\|B]` | `POST /api/wallpaper/random/{screen}[?folder=A]` |
| Fond précédent | `wallctl prev <screen>` | `POST /api/wallpaper/prev/{screen}` |
| Mode SFW (bascule aller/retour) | `wallctl safe` | `POST /api/wallpaper/safe` |
| Fond SFW (écran ciblé) | `wallctl safe <screen>` | `POST /api/wallpaper/safe/{screen}` |
| Curseur : écran suivant / précédent | `wallctl cursor next` / `prev` | `POST /api/cursor/next` / `prev` |
| Curseur : écran direct | `wallctl cursor screen <screen>` | `POST /api/cursor/screen/{screen}` |
| Minuterie : Pause / Reprendre | `wallctl timer toggle` | `POST /api/timer/toggle` |

### Structure du dépôt

- `WallpaperDream.sln` — Solution .NET 9
- `Directory.Build.props` — Redirection des dossiers intermédiaires `bin`/`obj` vers `%TEMP%\WallpaperDream_build`
- `src/WallpaperDream.Core/` — Moteur multi-écrans, traitement d'images (`SixLabors.ImageSharp`), surveillance dossiers, API HTTP et interop Win32/COM
- `src/WallpaperDream.App/` — Interface WPF (`MainWindow`, `PickerWindow`, `ImagePreviewWindow`, `AboutWindow`, `FeedbackWindow`, `MonitorMapControl`, `CursorPulseWindow`, `TrayIconManager`) et dictionnaires `Resources/Strings.{en,fr}.xaml`
- `src/WallpaperDream.Cli/` — Client CLI silencieux (`wallctl.exe`)
- `tests/WallpaperDream.Tests/` — Suite de tests unitaires xUnit
- `Build_Dev.bat`, `Lancer_Wallpaper_Dream.bat`, `Publier_Autonome.bat` — Scripts de build et publication Windows

### Soutenir le projet & Licence

- ☕ **[Soutenir sur Ko-fi](https://ko-fi.com/aobasuzukaze635628471)**
- Distribué sous licence **MIT** — voir le fichier [LICENSE](LICENSE).
