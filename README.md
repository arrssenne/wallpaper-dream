# Wallpaper Dream

> **Version:** `v1.5.0` • **Author / Auteur:** [Arrssenne](https://github.com/arrssenne) • **Platform:** Windows 10/11 (x64)

[English](#english) • [Français](#français)

---

## English

Lightweight native Windows background manager (**C# / .NET 9 WPF**) running in the **System Tray** to control wallpapers across `1..N` monitors (landscape & portrait), warp your cursor between screens, and trigger actions from a **Stream Deck**.

### Key Features

- **Live Visual Themes / Skins (`Obsidian`, `LCARS`, & `Abyssal Tentacles`):** switch instantaneously in **Settings** without restarting between **Obsidian (Violet / Emerald)**, **LCARS (Starship Console)**, and **Abyssal Tentacles (Purple / Bioluminescent Green)** with matching cards, overlays, Tray menus, and a live-selectable **Abyssal illustration** switcher (**Pirate Galleon, Mermaids & Tentacles**, **Seedream 5.5 1:3**, **Pure Abyssal Tentacles**, or any **Custom PNG/JPG/WebP**).
- **Large Screen Previews & Per-Screen Lock (`MonitorMapControl`):** side-by-side preview cards (`5×` larger and easier to read, with badge, lock toggle `🔒`/`🔓`, and zoom loupe `🔍` above the image so nothing overlaps), customizable height & layout (**Cards** vs **Physical Map**) in **Settings**, draggable `GridSplitter`, and per-screen lock to skip Global Random and auto-rotation timers.
- **Main Window Startup Size & Monitor (`WindowBoundsCalculator`):** choose how and where the app opens (**Remember last size & position**, **Tall ~92% of monitor height**, **Maximized**, **Custom Width × Height**, or **Classic `1180×880`**), pick your target monitor (`Auto` or any connected display), apply quick size presets (`1180×880`, `1220×1260`, `1000×1600`, `Maximized`), or capture current window bounds with DPI-exact multi-monitor placement and off-screen safety clamping.
- **Dynamic multi-monitor support (`1..N` screens) & Screen Identify OSD:** automatically detects connected displays (resolution, landscape/portrait orientation, physical layout), binds settings reliably by PnP hardware `DevicePath` via Windows `IDesktopWallpaper` COM API, and flashes screen numbers (`1 / 2 / 3`) on demand via **`🖥️ Identify`**.
- **Unlimited folders, Drag & Drop & real-time watching:** assign as many source folders per screen as you want (e.g., *Day*, *Night*, *Favorites*) with optional subfolders, **drag & drop images directly onto screen cards** or folders into the list, **Copy folders to another screen**, auto-saving screen settings, quick **Open in Explorer (`📂`)** buttons, live `FileSystemWatcher` detection (`640 px` debounced prewarming), and anti-repeat **Previous / Next** history.
- **Quick Visual Picker, Favorites/Blacklist & full-screen loupe:** virtualized high-clarity thumbnail grid (`640 px` Lanczos3 cache, `.jpg`, `.jpeg`, `.png`, `.webp`, `.bmp`, automatic EXIF orientation), instant search/sort/persisted orientation filtering (`All / Match Screen / Landscape / Portrait`), **⭐ Favorites** virtual tab, **ACTIVE / SFW / ⭐** badges, hide (**Blacklist `🚫`**) or send to **Windows Recycle Bin (`🗑️`)**, apply to all unlocked screens, keyboard navigation (`←/→/↑/↓`, `Enter`, `Space`, `F`, `Del`, `Ctrl+F`, `Esc`), and full-resolution zoomable preview (**`🔍`** or middle-click) with curation controls.
- **Panoramic Multi-Screen Span:** crop and slice panoramic wallpapers accurately across multiple screens (even mixed Landscape + Portrait layouts) while preserving individual screen geometry.
- **Time-of-Day Scheduling & Game Fullscreen Auto-Pause:** create daily rules (e.g., `07:00 → Day`, `20:00 → Night` or a Scene) and automatically pause timers while playing fullscreen Direct3D games or watching fullscreen videos (`SHQueryUserNotificationState`), with a live countdown in the footer & Tray.
- **Named Multi-Screen Scenes & Profile Export/Import:** save your current multi-screen layout as named presets (*Work*, *Gaming*, *Night*) and export/import your full configuration `.json` (with automatic `.bak` safety backup and screen remapping).
- **Per-screen fit modes & Ambient Blur:** choose `Fill`, `Fit`, `Stretch`, or `Center` independently per monitor, **Ambient Blurred Fill** (automatically trims baked-in black bars in memory without ever modifying your originals), and custom bar colors (`#RRGGBB`, Windows color picker, 5 quick presets).
- **SFW Mode (toggle & per-screen):** switch all monitors to your configured base wallpapers in one click or hotkey (button highlights in amber while active) and press again to restore your previous wallpapers and timer state, or apply SFW to a single screen.
- **Cursor Warp:** jump the mouse cursor across monitors (`1→2→3` / previous) or directly to a specific screen (center or remembered position) with an optional visual pulse ring.
- **Global hotkeys & auto-rotation timers:** live hotkey capture (`F13`–`F24`, numpad, `Ctrl+Shift+1`, with safety checks blocking bare unmodified typing keys), global or per-screen timers with **Pause / Resume**.
- **Local HTTP API & silent Stream Deck CLI (`wallctl.exe`):** secured local HTTP server on `127.0.0.1:8771` (per-session `X-WallpaperDream-Token` stored in `runtime.json`, strict `Host` validation, automatic free-port fallback) and zero-console-flash `wallctl.exe` (`WinExe`) + searchable dynamic actions for all folders `A..Z` (`C+`) and Scenes.
- **Bilingual EN / FR live switching:** starts in **English by default**, switch instantly between **English** and **Français** in **Settings** without restarting.
- **Built-in Feedback menu (`💬 Feedback`):** open a pre-filled **GitHub Issue** (what you like, dislike, and feature ideas) or copy formatted feedback with zero personal file paths.
- **100% local & portable:** zero telemetry, portable `config.json` (next to the executable or `%LOCALAPPDATA%\WallpaperDream`), `(X)` minimizes to the System Tray, optional Windows startup (`--minimized`).

### Installation & Launch

#### Option 1 — Standalone build (recommended, no installation required)

1. Download `WallpaperDream_v1.5.0_win-x64.zip` from **[Releases](https://github.com/arrssenne/wallpaper-dream/releases)**.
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
- **Unit tests (`57 passed`):**
  ```powershell
  dotnet test WallpaperDream.sln -c Release
  ```

### Stream Deck Integration (`wallctl.exe` & HTTP API)

Copy ready-to-use commands directly from the **Stream Deck & API** tab (`wallctl.exe` automatically reads the local port and per-session `X-WallpaperDream-Token` from `runtime.json`):

| Action | `wallctl.exe` command | HTTP route (`http://127.0.0.1:8771`) |
| --- | --- | --- |
| JSON status | `wallctl status` | `GET /api/status` |
| Open Quick Visual Picker | `wallctl picker [screen]` | `POST /api/ui/picker[?screen=1]` |
| Identify screens (OSD) | `wallctl identify` | `POST /api/ui/identify` |
| Global Random | `wallctl random all` | `POST /api/wallpaper/random/all` |
| Random Screen / Any Folder (`A..Z` / name) | `wallctl random <screen> [A\|B\|C\|...]` | `POST /api/wallpaper/random/{screen}[?folder=C]` |
| Previous / Next wallpaper | `wallctl prev <screen>` / `next <screen>` | `POST /api/wallpaper/prev/{screen}` / `next/{screen}` |
| Apply to all unlocked / Panoramic Span | `wallctl apply-all <path>` / `span <path>` | `POST /api/wallpaper/apply-all` / `span` |
| Lock / Unlock screen (`🔒`) | `wallctl lock <screen> [on\|off]` | `POST /api/wallpaper/lock/{screen}` |
| SFW Mode (toggle) | `wallctl safe` | `POST /api/wallpaper/safe` |
| SFW wallpaper (single screen) | `wallctl safe <screen>` | `POST /api/wallpaper/safe/{screen}` |
| Named Scenes (list / save / apply) | `wallctl scene list\|save\|apply <name>` | `GET /api/scenes`, `POST /api/scenes/apply/{name}` |
| Cursor: next / previous screen | `wallctl cursor next` / `prev` | `POST /api/cursor/next` / `prev` |
| Cursor: direct screen | `wallctl cursor screen <screen>` | `POST /api/cursor/screen/{screen}` |
| Timer: Pause / Resume | `wallctl timer toggle` | `POST /api/timer/toggle` |

### Repository Structure

- `WallpaperDream.sln` — .NET 9 solution
- `Directory.Build.props` — Redirects intermediate `bin`/`obj` folders to `%TEMP%\WallpaperDream_build`
- `src/WallpaperDream.Core/` — Multi-monitor engine, image processing (`SixLabors.ImageSharp`), folder watchers, local HTTP API, and Win32/COM interop
- `src/WallpaperDream.App/` — WPF UI (`MainWindow`, `PickerWindow`, `ImagePreviewWindow`, `ScreenIdentifyWindow`, `AboutWindow`, `FeedbackWindow`, `MonitorMapControl`, `CursorPulseWindow`, `TrayIconManager`), `Themes/{DarkTheme,LcarsTheme,AbyssalTheme}.xaml`, and `Resources/Strings.{en,fr}.xaml`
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

- **Thèmes visuels en direct (`Obsidian`, `LCARS` & `Tentacules Abyssales`) :** basculez en un clic dans **Paramètres** sans redémarrer entre **Obsidian (Violet / Émeraude)**, **LCARS (Terminal Star Trek)** et **Tentacules Abyssales (Mauve / Vert bioluminescent)** avec cartes, OSD, System Tray assortis et sélecteur d'**Illustration Abyssal** en direct (**Galion Pirate, Sirènes & Tentacules**, **Seedream 5.5 1:3**, **Tentacules Abyssales pures** ou **Image personnalisée PNG/JPG/WebP**).
- **Grands aperçus des écrans & verrouillage par écran (`MonitorMapControl`) :** grandes cartes d'aperçu côte à côte (badge, bouton **`🔒`/`🔓`** et loupe **`🔍`** placés au-dessus de l'image sans chevauchement), hauteur & style réglables (**Grandes cartes** ou **Schéma physique**) dans **Paramètres**, barre glissable `GridSplitter`, et verrouillage par écran pour protéger un moniteur de l'aléatoire global et des minuteries.
- **Fenêtre principale (ouverture, taille & écran) :** choisissez comment et sur quel écran le programme s'ouvre (**Mémoriser taille & position**, **Fenêtre haute ~92 %**, **Maximisée**, **Taille personnalisée** ou **Classique `1180×880`**), sélectionnez l'écran cible (`Automatique` ou n'importe quel moniteur), appliquez des préréglages rapides (`1180×880`, `1220×1260`, `1000×1600`, `Maximisée`) ou capturez la taille actuelle avec positionnement physique multi-DPI et sécurité anti-hors-écran.
- **Multi-écrans dynamique (`1..N` moniteurs) & identification OSD :** détection automatique des écrans (résolution, orientation paysage/portrait, position physique), association stable par identifiant matériel PnP via l'API COM Windows `IDesktopWallpaper`, et affichage temporaire du numéro `1 / 2 / 3` sur chaque moniteur via **`🖥️ Identifier`**.
- **Dossiers illimités, Glisser-déposer & surveillance temps réel :** assignez autant de dossiers que vous voulez par écran (ex. *Jour*, *Nuit*, *Favoris*) avec sous-dossiers optionnels, **glissez-déposez une image directement sur une carte d'écran** ou un dossier dans la liste, **Copier les dossiers vers un autre écran**, sauvegarde fluide des réglages d'écran, boutons **Ouvrir dans l'Explorateur (`📂`)**, détection automatique des nouveaux fichiers (`FileSystemWatcher`, préchauffage `640 px` avec debounce) et historique **Précédent / Suivant**.
- **Sélecteur visuel rapide, Favoris/Liste noire & loupe plein écran :** grille virtualisée de miniatures haute netteté (`640 px` Lanczos3 en cache, `.jpg`, `.jpeg`, `.png`, `.webp`, `.bmp`, correction EXIF automatique), recherche/tri/filtre d'orientation mémorisé (`Toutes / Adaptées à l'écran / Paysage / Portrait`), onglet virtuel **⭐ Favoris**, badges **ACTIF / SFW / ⭐**, masquer (**Liste noire `🚫`**) ou envoyer à la **Corbeille Windows (`🗑️`)**, appliquer sur tous les écrans déverrouillés, navigation au clavier (`←/→/↑/↓`, `Entrée`, `Espace`, `F`, `Suppr`, `Ctrl+F`, `Échap`) et aperçu grand format zoomable (**`🔍`** ou clic molette).
- **Mode Panoramique Multi-Écrans (« Span » intelligent) :** découpe proprement une image panoramique sur plusieurs moniteurs (même mixtes Paysage + Portrait) selon leur disposition physique exacte.
- **Planification horaire & Pause auto en jeu plein écran :** règles quotidiennes automatiques (ex. `07:00 → Jour`, `20:00 → Nuit` ou une Scène) et mise en pause automatique des minuteries pendant un jeu Direct3D ou une vidéo plein écran (`SHQueryUserNotificationState`), avec compte à rebours affiché dans le programme et le Tray.
- **Scènes multi-écrans nommées & Export/Import de profil :** sauvegardez l'ensemble de vos fonds d'écran actuels en scènes (*Travail*, *Jeu*, *Nuit*...) et exportez/importez toute votre configuration `.json` (avec sauvegarde `.bak` automatique).
- **Ajustement indépendant par écran & flou ambiant :** choix entre `Remplir (Fill)`, `Ajuster (Fit)`, `Étirer (Stretch)` et `Centrer (Center)` par écran, **fond flouté ambiant** (retrait automatique en mémoire des bandes noires intégrées sans jamais modifier vos fichiers originaux) et choix libre de la couleur des bandes (`#RRGGBB`, palette Windows, 5 pastilles rapides).
- **Mode SFW (aller / retour & par écran) :** bascule instantanée vers vos fonds d'écran de base configurés par écran (bouton ambré distinct tant que le mode est actif ; mémorise les fonds précédents et la minuterie pour les restaurer au second appui), plus application SFW ciblée sur un seul écran.
- **Téléportation rapide du curseur :** saut d'écran en écran (`1→2→3` / précédent) ou téléportation directe sur un écran précis (centre ou dernière position mémorisée) avec effet visuel lumineux optionnel.
- **Raccourcis clavier globaux & minuterie :** capture directe dans l'interface (`F13`–`F24`, pavé numérique, `Ctrl+Shift+1`..., avec protection empêchant de bloquer une touche de frappe seule), minuterie globale ou par écran avec bouton **Pause / Reprendre**.
- **API HTTP locale & CLI Stream Deck (`wallctl.exe`) :** serveur HTTP local sécurisé sur `127.0.0.1:8771` (jeton de session `X-WallpaperDream-Token` dans `runtime.json`, validation stricte de `Host`, repli automatique sur port libre) et utilitaire CLI silencieux (`WinExe`) avec recherche et actions dynamiques pour tous les dossiers `A..Z` (`C+`) et Scènes.
- **Bilingue Anglais / Français :** démarre en **anglais par défaut**, avec changement instantané **English / Français** dans **Settings / Paramètres** sans redémarrer.
- **Fenêtre Feedback & Suggestions (`💬 Avis`) :** bouton dédié (barre du haut, fenêtre `?` et System Tray) pour envoyer une *GitHub Issue* pré-remplie (ce que l'utilisateur aime, n'aime pas, et les idées d'améliorations) ou copier l'avis.
- **100 % local & portable :** aucune télémétrie, configuration sauvegardée dans `config.json` (à côté de l'exécutable ou dans `%LOCALAPPDATA%\WallpaperDream`), bouton `(X)` qui réduit dans le System Tray et démarrage Windows optionnel (`--minimized`).

### Installation & lancement

#### Option 1 — Version autonome (recommandée, sans installation)

1. Téléchargez `WallpaperDream_v1.5.0_win-x64.zip` depuis la section **[Releases](https://github.com/arrssenne/wallpaper-dream/releases)**.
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
- **Tests unitaires (`57 passed`) :**
  ```powershell
  dotnet test WallpaperDream.sln -c Release
  ```

### Intégration Stream Deck (`wallctl.exe` & API HTTP)

L'application expose des commandes prêtes à copier depuis l'onglet **Stream Deck & API** (`wallctl.exe` lit automatiquement le port actif et le jeton de session `X-WallpaperDream-Token` dans `runtime.json`) :

| Action | Commande `wallctl.exe` | Route HTTP (`http://127.0.0.1:8771`) |
| --- | --- | --- |
| État des écrans (JSON) | `wallctl status` | `GET /api/status` |
| Ouvrir le Sélecteur Visuel | `wallctl picker [screen]` | `POST /api/ui/picker[?screen=1]` |
| Identifier les écrans (OSD) | `wallctl identify` | `POST /api/ui/identify` |
| Aléatoire Global | `wallctl random all` | `POST /api/wallpaper/random/all` |
| Aléatoire Écran / Dossier (`A..Z` / nom) | `wallctl random <screen> [A\|B\|C\|...]` | `POST /api/wallpaper/random/{screen}[?folder=C]` |
| Fond précédent / suivant | `wallctl prev <screen>` / `next <screen>` | `POST /api/wallpaper/prev/{screen}` / `next/{screen}` |
| Appliquer partout / Panoramique Span | `wallctl apply-all <chemin>` / `span <chemin>` | `POST /api/wallpaper/apply-all` / `span` |
| Verrouiller / Déverrouiller (`🔒`) | `wallctl lock <screen> [on\|off]` | `POST /api/wallpaper/lock/{screen}` |
| Mode SFW (bascule aller/retour) | `wallctl safe` | `POST /api/wallpaper/safe` |
| Fond SFW (écran ciblé) | `wallctl safe <screen>` | `POST /api/wallpaper/safe/{screen}` |
| Scènes nommées (liste / sauver / appliquer) | `wallctl scene list\|save\|apply <nom>` | `GET /api/scenes`, `POST /api/scenes/apply/{nom}` |
| Curseur : écran suivant / précédent | `wallctl cursor next` / `prev` | `POST /api/cursor/next` / `prev` |
| Curseur : écran direct | `wallctl cursor screen <screen>` | `POST /api/cursor/screen/{screen}` |
| Minuterie : Pause / Reprendre | `wallctl timer toggle` | `POST /api/timer/toggle` |

### Structure du dépôt

- `WallpaperDream.sln` — Solution .NET 9
- `Directory.Build.props` — Redirection des dossiers intermédiaires `bin`/`obj` vers `%TEMP%\WallpaperDream_build`
- `src/WallpaperDream.Core/` — Moteur multi-écrans, traitement d'images (`SixLabors.ImageSharp`), surveillance dossiers, API HTTP et interop Win32/COM
- `src/WallpaperDream.App/` — Interface WPF (`MainWindow`, `PickerWindow`, `ImagePreviewWindow`, `ScreenIdentifyWindow`, `AboutWindow`, `FeedbackWindow`, `MonitorMapControl`, `CursorPulseWindow`, `TrayIconManager`), thèmes `Themes/{DarkTheme,LcarsTheme,AbyssalTheme}.xaml` et dictionnaires `Resources/Strings.{en,fr}.xaml`
- `src/WallpaperDream.Cli/` — Client CLI silencieux (`wallctl.exe`)
- `tests/WallpaperDream.Tests/` — Suite de tests unitaires xUnit
- `Build_Dev.bat`, `Lancer_Wallpaper_Dream.bat`, `Publier_Autonome.bat` — Scripts de build et publication Windows

### Soutenir le projet & Licence

- ☕ **[Soutenir sur Ko-fi](https://ko-fi.com/aobasuzukaze635628471)**
- Distribué sous licence **MIT** — voir le fichier [LICENSE](LICENSE).
