# Wallpaper Dream

> **Version :** `v1.1.0` • **Auteur :** [Arrssenne](https://github.com/arrssenne) • **Plateforme :** Windows 10/11 (x64)

Gestionnaire natif Windows léger (**C# / .NET 9 WPF**) fonctionnant en arrière-plan dans la zone de notification (**System Tray**) pour piloter vos fonds d'écran multi-écrans (`1..N` moniteurs, paysage et portrait), téléporter votre curseur entre écrans et automatiser vos actions depuis un **Stream Deck**.

---

## Fonctionnalités principales

- **Multi-écrans dynamique (`1..N` moniteurs) :** détection automatique des écrans (résolution, orientation paysage/portrait, position physique) et association stable par identifiant matériel PnP via l'API COM Windows `IDesktopWallpaper`.
- **Dossiers illimités & surveillance temps réel :** assignez autant de dossiers que vous voulez par écran (ex. *Jour*, *Nuit*, *Favoris*) avec sous-dossiers optionnels, détection automatique des nouveaux fichiers (`FileSystemWatcher`) et historique anti-répétition (**Précédent**).
- **Sélecteur visuel rapide & loupe plein écran :** grille virtualisée de miniatures haute netteté (`640 px` Lanczos3 en cache, `.jpg`, `.jpeg`, `.png`, `.webp`, `.bmp`, correction EXIF automatique), recherche/tri et aperçu grand format zoomable (**`🔍`** ou clic molette).
- **Ajustement indépendant par écran & flou ambiant :** choix entre `Remplir (Fill)`, `Ajuster (Fit)`, `Étirer (Stretch)` et `Centrer (Center)` par écran, **fond flouté ambiant** (retrait automatique en mémoire des bandes noires intégrées sans jamais modifier vos fichiers originaux) et choix libre de la couleur des bandes (`#RRGGBB`, palette Windows, 5 pastilles rapides).
- **Mode SFW (aller / retour & par écran) :** bascule instantanée vers vos fonds d'écran de base configurés par écran (mémorise les fonds précédents et l'état de la minuterie pour les restaurer au second appui), plus application SFW ciblée sur un seul écran.
- **Téléportation rapide du curseur :** saut d'écran en écran (`1→2→3` / précédent) ou téléportation directe sur un écran précis (centre ou dernière position mémorisée) avec effet visuel lumineux optionnel.
- **Raccourcis clavier globaux & minuterie :** capture directe dans l'interface (y compris `F13`–`F24`, pavé numérique, `Ctrl+Shift+1`...), minuterie globale ou par écran avec bouton **Pause / Reprendre**.
- **API HTTP locale & CLI Stream Deck (`wallctl.exe`) :** serveur HTTP local sur `127.0.0.1:8771` (repli automatique sur port libre + `runtime.json`) et utilitaire CLI silencieux (`WinExe`, sans flash de console).
- **Bilingue Anglais / Français :** démarre en **anglais par défaut**, avec changement instantané **English / Français** dans **Settings / Paramètres** sans redémarrer.
- **Fenêtre Feedback & Suggestions :** bouton **💬 Feedback** (barre du haut, fenêtre `?` et System Tray) pour envoyer une *GitHub Issue* pré-remplie (ce que l'utilisateur aime, n'aime pas, et les fonctionnalités souhaitées) ou copier l'avis.
- **100 % local & portable :** aucune télémétrie, configuration sauvegardée dans `config.json` (à côté de l'exécutable ou dans `%LOCALAPPDATA%\WallpaperDream`), bouton `(X)` qui réduit dans le System Tray et démarrage Windows optionnel (`--minimized`).

---

## Installation & lancement

### Option 1 — Version autonome (recommandée, sans installation)

1. Téléchargez `WallpaperDream_v1.1.0_win-x64.zip` depuis la section **[Releases](https://github.com/arrssenne/wallpaper-dream/releases)**.
2. Extrayez l'archive dans le dossier de votre choix.
3. Lancez `WallpaperDream.exe` (aucune installation du runtime `.NET` requise).

### Option 2 — Compiler depuis les sources

Prérequis : Windows 10/11 (x64) et **[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)**.

```powershell
git clone https://github.com/arrssenne/wallpaper-dream.git
cd wallpaper-dream
```

- **Lancement rapide (dev) :** double-cliquez sur `Lancer_Wallpaper_Dream.bat` ou exécutez `Build_Dev.bat` (génère `app\WallpaperDream.exe` et `app\wallctl.exe`).
- **Publication autonome (SingleFile win-x64) :** exécutez `Publier_Autonome.bat` (génère `dist\WallpaperDream.exe` et `dist\wallctl.exe`).
- **Tests unitaires (`25 passed`) :**
  ```powershell
  dotnet test WallpaperDream.sln -c Release
  ```

---

## Intégration Stream Deck (`wallctl.exe` & API HTTP)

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

---

## Structure du dépôt

- `WallpaperDream.sln` — Solution .NET 9
- `Directory.Build.props` — Redirection des dossiers intermédiaires `bin`/`obj` vers `%TEMP%\WallpaperDream_build`
- `src/WallpaperDream.Core/` — Moteur multi-écrans, traitement d'images (`SixLabors.ImageSharp`), surveillance dossiers, API HTTP et interop Win32/COM
- `src/WallpaperDream.App/` — Interface WPF (`MainWindow`, `PickerWindow`, `ImagePreviewWindow`, `AboutWindow`, `FeedbackWindow`, `MonitorMapControl`, `CursorPulseWindow`, `TrayIconManager`) et dictionnaires `Resources/Strings.{en,fr}.xaml`
- `src/WallpaperDream.Cli/` — Client CLI silencieux (`wallctl.exe`)
- `tests/WallpaperDream.Tests/` — Suite de tests unitaires xUnit
- `Build_Dev.bat`, `Lancer_Wallpaper_Dream.bat`, `Publier_Autonome.bat` — Scripts de build et publication Windows

---

## Soutenir le projet

Wallpaper Dream est gratuit et développé par passion. Si le logiciel vous est utile au quotidien :

- ☕ **[Soutenir sur Ko-fi](https://ko-fi.com/aobasuzukaze635628471)**

---

## Licence

Distribué sous licence **MIT** — voir le fichier [LICENSE](LICENSE).
