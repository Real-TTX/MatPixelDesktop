# CLAUDE.md

Guidance for working in this repository. Keep it in sync with the code.

## What this is

**MatPixel for Windows and macOS**: the web editor of MatPixel (repository `MatPixel`, submodule `external/MatPixel`, branch `dev`) in a window of its own, with the files of the person instead of a server.
The name people see is **MatPixel**; "Desktop" appears only in About and in the name of the repository. Id `info.schmoldt.matpixel.desktop`, accent coral `#ff5470` with dark text `#2b0710`.

Stack: .NET 10, C#, **Avalonia 11.3** with **MatDesktop 0.8.2** (`src/MatPixelDesktop/MatDesktop`, a copy: never edit), WebView2 (Windows) or WKWebView (macOS), Kestrel on 127.0.0.1, SkiaSharp,
Magick.NET (Windows only, for HEIC and TIFF; macOS uses ImageIO). UI languages German and English.

**The contract between the editor and this program is `docs/HOST.md` in MatPixel.** A change of it begins there. Never change anything below `external/MatPixel`; a new state of the editor is a new commit of the submodule.

## Build / run / test

- **Build:** `dotnet build MatPixelDesktop.slnx`. Expected: 0 warnings, 0 errors. `DesktopTargetFramework` (`Directory.Build.props`) is the Windows framework on Windows (it defines `WINDOWS`) and `net10.0` on a Mac;
  `dotnet build src/MatPixelDesktop -p:DesktopTargetFramework=net10.0 -o <folder>` compiles the code of the Mac on Windows.
- **Run:** `dotnet run --project src/MatPixelDesktop`. Always with `MATPIXEL_DATA_DIR=<folder>` beside an installed MatPixel; `MATPIXEL_WEB=<checkout of MatPixel>` takes the editor from there (F5 reloads, F12 opens the tools).
- **Tests:** `dotnet test tests/MatPixelDesktop.Tests --blame-hang-timeout 2m`. The tests of the window run in Avalonia's headless session with `FakeBrowser`, which loads the page and answers like `host.js`.
  `MATPIXEL_SHOTS=<folder>` keeps pictures of every page: look at them after a change of the window. The CI keeps them for three days (`shots-windows`, `shots-macos`, `shots-browser`).
- **In a browser:** `dotnet build tests/EditorHost`, then `node tests/e2e/editor.mjs [--shots <folder>]`: a picture on its way through the editor (open, save, changed by somebody else, end, start again), then the
  contract itself from a page that is no editor. `node tests/e2e/both.mjs <address of a running MatPixel>`: a picture made here goes on in the browser and comes back, same pixels. Playwright's headless shell
  only, **never the installed Edge or Chrome**.
- **The real window:** `dotnet run --project tests/RealWindow -- <empty folder>` opens it for a few seconds, crashes the page and the browser on purpose and closes it. `--clipboard` (always in the CI) uses the clipboard of the person.
- **Setup:** `scripts/check-setup.ps1 <MatPixelSetup.exe>` installs and removes for real: only in the CI.
- **Icons:** `NODE_PATH=<folder with @resvg/resvg-js>/node_modules node tools/icons.cjs`; the drawings in `branding/` are copies of those in MatPixel.

## Map

```
src/MatPixelDesktop.Core
  Business/        MatPixelApp (everything one running MatPixel shares, the port), Installation, InstallerOptions + installer.json, Autostart, Updates, LauncherLink
  Editor/          EditorService (the local service: who may ask, the requests, the events), EditorPage (the page without Razor), IEditorHost (what the service asks of the window)
  Storage/         FileStore (ids, stamps, writing), FileWatch, WebContent (the files of MatPixel: packed or MATPIXEL_WEB), PictureFolder, Previews, HostProblem (the error codes)
  Imaging/         Pictures (decode, encode), MagickPictures / MacPictures, Dib (the clipboard of Windows), Fonts, PictureTypes
  Models/, Infrastructure/, Platform/ (file associations, shortcuts)
src/MatPixelDesktop
  Program, App (single instance, setup, tray, end), MainWindow (start page and settings, or the editor), EditorView (the browser and its crashes), EditorHost (IEditorHost)
  Browser/         WebView2Browser, WebKitBrowser (Objective-C calls without a binding), Mac (menu "Edit", Dock)
  Pages/, Controls/, Dialogs/, Setup/, Platform/ (clipboards)
tests/             MatPixelDesktop.Tests, EditorHost + e2e, RealWindow
```

## Rules

- **The service trusts nobody:** host name, key (cookie), origin and `X-MatPixel` are checked in `EditorService.CheckAsync` for every request. The page never sees a path, only ids.
- **The address stays:** the browser keeps open pictures for the origin. Port 47101 and the folder `browser` (on a Mac `~/Library/WebKit`, named after the bundle) must not change, or everything somebody has not saved is gone.
- **Writing** goes into a new file beside the old one, which takes its place only at the end. A file is only written over with the stamp the page knows, or with `*`.
- **A NAS may be slow or away:** no access to a file on the thread of the window; every error has a code of `HostProblem` and a sentence.
- **The page is made from `Editor.cshtml` and `_LayoutEditor.cshtml`** by `EditorPage`. It knows the Razor expressions that are there today and throws at a new one: then teach it, in the same commit as the submodule.
- **Nothing lies above the browser:** it is a native view. Questions are windows (`Dialog`), messages go to the start page.
- The window may be hidden while the editor works (start page, tray): never stop the browser then. A page nobody sees gets no frames and slow timers: nothing the program waits for may need them.
- **Only the last event stream hears the program** (one window, one page): a test that listens itself does so from another page than the editor.
- Texts: `T("Deutsch", "English")` side by side, one short sentence that says what to do. Words for connections are fixed: Verbindungen, NAS, Ordner, Verbinden, Trennen.
- No command palette, no inline edit. Autostart and "Anwendung ins Tray minimieren" are off until somebody wants them. Never take the default program of png, jpg … away.
- Code: Microsoft C# guidelines, file-scoped namespaces, English identifiers and comments, business logic in Core.
- The repository is public: no private host names, no links to private things.
- **Git:** commit under the owner's name only, no co-author trailers and no "generated with" lines. `main` = release (every push publishes), `dev` = development.
- macOS jobs of the CI keep their `runs-on` expression: pushes on the own Mac, pull requests on GitHub.
