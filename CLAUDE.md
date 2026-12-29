# CLAUDE.md

Guidance for working in this repository. Keep it in sync with the code.

## What this is

**MatPixel for Windows, macOS and Linux**: the web editor of MatPixel (repository `MatPixel`, submodule `external/MatPixel`, branch `dev`) in a window of its own, with the files of the person instead of a server.
The name people see is **MatPixel**; "Desktop" appears only in About and in the name of the repository. Id `info.schmoldt.matpixel.desktop`, accent coral `#ff5470` with dark text `#2b0710`.

Stack: .NET 10, C#, **Avalonia 11.3** with **MatDesktop 0.8.6** (`src/MatPixelDesktop/MatDesktop`, a copy: never edit), WebView2 (Windows) or WKWebView (macOS), Kestrel on 127.0.0.1, SkiaSharp,
Magick.NET (Windows only, for HEIC and TIFF; macOS uses ImageIO). UI languages German and English.

**The contract between the editor and this program is `docs/HOST.md` in MatPixel**, the one with a MatPixel server `docs/SERVER.md`, the one with MatPhoto (its server and the orders of its desktop program) `docs/EDIT.md`. A change of them begins there. Never change anything below `external/MatPixel`; a new state of the editor is a new commit of the submodule.

## Build / run / test

- **Build:** `dotnet build MatPixelDesktop.slnx`. Expected: 0 warnings, 0 errors. `DesktopTargetFramework` (`Directory.Build.props`) is the Windows framework on Windows (it defines `WINDOWS`) and `net10.0` on a Mac;
  `dotnet build src/MatPixelDesktop -p:DesktopTargetFramework=net10.0 -o <folder>` compiles the code of the Mac on Windows.
- **Run:** `dotnet run --project src/MatPixelDesktop`. Always with `MATPIXEL_DATA_DIR=<folder>` beside an installed MatPixel; `MATPIXEL_WEB=<checkout of MatPixel>` takes the editor from there (F5 reloads, F12 opens the tools).
- **Tests:** `dotnet test tests/MatPixelDesktop.Tests --blame-hang-timeout 2m`. The tests of the window run in Avalonia's headless session with `FakeBrowser`, which loads the page and answers like `host.js`.
  `MATPIXEL_SHOTS=<folder>` keeps pictures of every page: look at them after a change of the window. The CI keeps them for three days (`shots-windows`, `shots-macos`, `shots-browser`).
- **In a browser:** `dotnet build tests/EditorHost`, then `node tests/e2e/editor.mjs [--shots <folder>]`: a picture on its way through the editor (open, save, changed by somebody else, end, start again), then the
  contract itself from a page that is no editor; an order of MatPhoto, too. `node tests/e2e/both.mjs <address of a running MatPixel>`: a picture made here goes on in the browser and comes back, same pixels.
  `node tests/e2e/server.mjs <address>`: that server as a connection, from the sign-in to Trennen (the fakes of the tests only answer what we think a server says). Playwright's headless shell only, **never the installed Edge or Chrome**.
- **The real window:** `dotnet run --project tests/RealWindow -- <empty folder>` opens it for a few seconds, crashes the page and the browser on purpose and closes it. `--clipboard` (always in the CI) uses the clipboard, the keys and the mouse of the person: only where nobody works. On a Mac with a locked screen the window pretends to be the active one.
- **Setup:** `scripts/check-setup.ps1 <MatPixelSetup.exe>` installs and removes for real: only in the CI.
- **Linux** (x86-64): `scripts/package-linux.sh` builds `MatPixel-linux-x64.tar.gz` with its `install.sh` (no root,
  `~/.local/opt/MatPixel`; the app's own values in `scripts/linux-app.conf`), `scripts/smoke-linux.sh` installs and starts it on
  an empty desktop in the CI job `linux`. The browser there is `Browser/LinuxBrowser` (WebKitGTK 4.1). The three scripts and
  `LinuxApp.cs`, `LinuxDesk.cs`, `LinuxWebView.cs` are COPIES from MatLauncher (`tools/linux`; package, places and limits: its
  docs/LINUX.md): never edit them here, change them there and run `node tools/linux/copy.mjs ../MatPixelDesktop`.
- **Icons:** `NODE_PATH=<folder with @resvg/resvg-js>/node_modules node tools/icons.cjs`; the drawings in `branding/` are copies of those in MatPixel.

## Map

```
src/MatPixelDesktop.Core
  Business/        MatPixelApp (everything one running MatPixel shares, the port), Installation, InstallerOptions + installer.json, Autostart, Updates, LauncherLink
  Editor/          EditorService (the local service: who may ask, the requests, the events; `.Head`: what the window draws itself), ToolOrders (what somebody does with the tools and forms, with numbers), EditorPage (the page without Razor), IEditorHost (what the service asks of the window)
  Storage/         FileStore (ids, stamps, writing; FileStore.Places: the same for the files of a connection), FileWatch, PhotoOrder (order.mpedit), WebContent (the files of MatPixel: packed or MATPIXEL_WEB),
                   PictureFolder, Previews, HostProblem (the error codes)
  Places/          Connections (the list, their state, connect, check, disconnect), PlaceAddress, IPlace with ServerPlace, PhotoPlace and CloudPlace, PlaceHttp (their requests),
                   CloudSync (settings and connections on every computer)
  MatDesktop/      the parts of MatDesktop without a window (MatTokenStore, MatDeviceClient): a copy, never edit
  MatCloud/        a copy of the contract of MatCloud: never edit, renew it with `node tools/contract-copy.js <this repository>/src/MatPixelDesktop.Core` in MatCloud
  Imaging/         Pictures (decode, encode), MagickPictures / MacPictures, Dib (the clipboard of Windows), Fonts, PictureTypes
  Models/, Infrastructure/, Platform/ (file associations, shortcuts)
src/MatPixelDesktop
  Program, App (single instance, setup, tray, end), MainWindow (start page and settings, or the editor), EditorView (the browser and its crashes), EditorHost (IEditorHost)
  Browser/         WebView2Browser, WebKitBrowser (Objective-C calls without a binding), Mac (menu "Edit", Dock, the traffic lights)
  Pages/           StartPage, ConnectionsPage (servers, MatCloud, MatPhoto, NAS and folders), ConnectPage (address, code), SettingsPage
  Controls/        FormView (a form of the editor: the values beside the picture and every dialog; one function per kind of field), CurveField, Histogram, ColourButton, ValuesPanel, Shelf (what lies in a place), PlaceColumn,
                   EditorHead (the title bar while somebody edits: menus, open pictures, saving, export), EditorTools (joins ToolColumn at the left and OptionBar, the row with the options, undo and the zoom, and SideColumn at the right: ColourPanel, LayerList, HistoryList), ValueSlider, NumberField, MenuBar (the same menus in the menu bar of a Mac), HeadTile, EditorKeys, Sprites (the icons of MatPixel), Tile, FreshMenu (a menu made each time it opens)
  Dialogs/         DialogWindow, Dialog (one question), FormDialog + FormDialogs (what the editor asks), BrowseDialog, SaveDialog, LinkDialog (with places)
  Setup/, Platform/ (clipboards)
tests/             MatPixelDesktop.Tests, EditorHost + e2e, RealWindow
```

## Rules

- **The service trusts nobody:** host name, key (cookie), origin and `X-MatPixel` are checked in `EditorService.CheckAsync` for every request. The page never sees a path, only ids.
- **The address stays:** the browser keeps open pictures for the origin. Port 47101 and the folder `browser` (on a Mac `~/Library/WebKit`, named after the bundle) must not change, or everything somebody has not saved is gone.
- **Writing** goes into a new file beside the old one, which takes its place only at the end. A file is only written over with the stamp the page knows, or with `*`.
- **A connection is a kind and an address** (`PlaceAddress.IdOf`), its files are a connection and a key: their ids stay good after a restart and after connecting again. One MatCloud, any number of the others.
- **Tokens** lie in `MatTokenStore` only: DPAPI on Windows, the keychain on a Mac (`security -i`, never as an argument). Never in `connections.json`, a log, an event or the sync.
- **The page never loads anything from a foreign address:** small pictures of places go through `/host/places/…/pictures` (without the header, with the cookie), `visit` opens only addresses of a connection.
- **Files of places are never held in memory:** they are copied from request to request. The stamp is what the place has (version, revision, ETag); a new file is written with its first save and never over another.
- **What a server says may be anything:** answers go through records and checks; every status has a code of `HostProblem`.
- **MatPhoto has no layers:** a photo is opened developed and goes back as a copy (`edits/{id}`), the original is never written. An order (`order.mpedit`) is the same with a folder; its names never lead out of it.
- **Sync** (`CloudSync`, collections `editor` and `connections`): the last writer wins. What arrives is no change of this computer and never goes out again; the same content is no change at all. Connections go
  without account and token, on another computer they wait for "Neu verbinden".
- **A NAS may be slow or away:** no access to a file on the thread of the window; every error has a code of `HostProblem` and a sentence.
- **Everything around the picture is native** (`docs/SURFACE.md`): the page says what it shows (`HeadMenus`, `HeadState`, `ToolSet`, `ToolState`, `SideSet`, `LayerState`, `HistoryState`, `Palette`, `EditorForm`, `FormState`),
  the window draws it and knows only the commands that have a button of their own. A new command, tool, option, adjustment or question of MatPixel needs no change here; a new kind of option needs a function in `OptionBar`, a new kind of field one in `FormView`.
  Only the short messages stay in the page.
- **A question of the editor closes when the page says so** (`FormDialogs.Settle`), only its cross at once. A button takes what is typed: `FormView.Flush` first.
- **A pen on a Mac:** `WebKitBrowser.ViewType` tells the page the pressure before WebKit tells it of the movement (HOST.md, "A pen on a Mac").
- **What somebody does with the tools goes through `ToolOrders`:** every order has a number, a state older than the last one never moves a control back, and a slider that moves has one value on its way at a time. Layers, history and the values of a form wait in `EditorTools` until every order is answered.
- **The keys belong to the page while somebody edits.** After every click on a part of the window and after every menu `GiveKeysBack` returns them, except while somebody writes in a field or has a list open there (`EditorTools.HasKeys`); no command runs then, but with a point of a curve they do. On Windows Alt with a letter and F10 come from the browser (`OpensMenu`);
  on a Mac the page sees a key with ⌘ first and the menu bar only what the page leaves alone, so a plain key never gets a gesture there. The view between browser and window (`WebKitBrowser.FrameType`) is what lets it leave something: without it the view of Avalonia swallows every such key.
- **The page is made from `Editor.cshtml` and `_LayoutEditor.cshtml`** by `EditorPage`. It knows the Razor expressions that are there today and throws at a new one: then teach it, in the same commit as the submodule.
- **Nothing lies above the browser:** it is a native view. Menus and tooltips are windows of their own and may (`OverlayPopups` stays off); questions are windows (`Dialog`), messages go to the start page.
- The window may be hidden while the editor works (start page, tray): never stop the browser then. A page nobody sees gets no frames and slow timers: nothing the program waits for may need them.
- **Only the last event stream hears the program** (one window, one page): a test that listens itself does so from another page than the editor.
- Texts: `T("Deutsch", "English")` side by side, one short sentence that says what to do. Words for connections are fixed: Verbindungen, Server, MatCloud, NAS, Ordner, Verbinden, Prüfen, Neu verbinden, Trennen.
- **Updates** are loaded in the background and installed when the program ends, each build once (`update-attempt`), never while Windows logs off, and on a Mac only where the bundle can be replaced. The button in the settings tries a build again.
- No command palette, no inline edit. Autostart and "Anwendung ins Tray minimieren" are off until somebody wants them. Never take the default program of png, jpg … away.
- Code: Microsoft C# guidelines, file-scoped namespaces, English identifiers and comments, business logic in Core.
- The repository is public: no private host names, no links to private things.
- **Git:** commit under the owner's name only, no co-author trailers and no "generated with" lines. `main` = release (every push publishes), `dev` = development.
- macOS jobs of the CI keep their `runs-on` expression: pushes on the own Mac, pull requests on GitHub.
