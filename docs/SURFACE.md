# A native surface around the canvas

Plan of 26 December 2026. All six steps are built (27 December 2026).

The program draws the header, the menus, the tools, the options, the right column and the dialogs itself. The canvas stays the page in the browser of the system: an experiment (branch `probe/native-canvas`, `probe/README.md`)
showed the same pixels and hardly any gain from a native one. The editor in a browser keeps its own surface.

## Who draws what

What belongs to the picture and moves with it stays in the page: the circle of the brush, selections, frames and handles, writing text, the short bar at a selection, the zones to drop files on, and the short messages that go by themselves. Everything around it is native.

| Part (`native` in the configuration) | Program | Today in the editor |
| --- | --- | --- |
| `head` | Menus (on a Mac in the menu bar of the system), open pictures, save, export, window buttons; the arrow beside the name leads to the start page | `ui/bars.js`, header of `Editor.cshtml` |
| `tools` | Tools, options of the tool, undo and redo, zoom | `ui/bars.js`, `ui/options.js` |
| `side` | Colour, layers, history, menu of a layer | `ui/colour.js`, `ui/layers.js` |
| `values` | Adjustments with histogram and curves, effects, filters: docked in the right column | `ui/card.js` |
| `dialogs` | New, sizes, feather, export, rename, questions, keys, open and save with places, share a link | `ui/dialogs.js`, `ui/browse.js`, `ui/share.js` |

The title bar of every Mat program (68 px, logo and name, `docs/DESKTOP.md` of MatDesign) with the way back, the menus and the pictures in it, and one row of 48 px like in MatCan: 116 px instead of 138. The first two steps had a flat bar of 48 px; the owner wants the one of the other programs (26.12.2026). No ribbon (it costs the height of the picture), no command palette. Floating bars exist in the browser only: nothing of Avalonia lies above a native view.

## One description, two surfaces

The editor already keeps its surface as data: 86 commands (`COMMANDS`: text, icon, keys, can, checked), the tree of the menus (`mainMenu`), the options of every tool (`TOOLS`: slider, number, choice, list, toggle, font, button, hint), the limits (`SETTINGS`),
the blend modes, adjustments, effects and filters. It sends this description, in the language of the program, and the program draws its own controls from it. A new command or slider in MatPixel therefore needs no change here; a new *kind* of control does.
Icons come by name; those MatDesktop does not have are converted from the sprite of MatPixel.

## The contract

It is written into `docs/HOST.md` of MatPixel first. The channel stays: events from the program (`/host/events`), requests from the page. Neither side calls into the code of the other.

- **Configuration:** the list of the parts the program draws. The page hides exactly these, so every step works on its own. Without the list the editor looks as it does today.
- **Page to program:** the description once and after a change of language; after that only what changed: which commands can run and are checked, tool and values, colours and palette, pictures, layers, history, zoom, saving, the open adjustment with the counts of its histogram.
  Small pictures of layers are asked for when their row is seen, with the revision of the layer as the name.
- **Program to page:** run a command, choose a tool, set a value (while dragging or at the end), colour, change, move or activate a layer, go to a step of the history, choose a picture, zoom, the answer of a dialog.
- **Values while dragging:** the next one goes out when the page has drawn the last one; what came between is dropped. Never a queue. The end of the drag always arrives and is one step of the history.
- **Order:** every message carries a number; a state older than the last order does not move a control back under the hand.
- **After a crash or a reload** the page sends the description and the whole state again. The program keeps nothing of its own but the width of the column.

## Checked before

Through the channel as it is today, 24 megapixels, 4 layers (branch `probe/native-surface`):

| Question | Answer |
| --- | --- |
| There and back | median 0.5 ms (Mac mini), 0.7 ms (PC), 1.1 ms (GitHub): no WebSocket needed |
| A slider until the page has drawn it | 16.7 ms on the Mac, 15.7 ms on GitHub, 31 ms on a PC whose Remote Desktop was disconnected |
| Menus above the page (Windows) | lie above it, a click into the page closes them |
| Keys after a click on a native control (Windows) | do not reach the page, even with `Focusable="False"`; they do after `Browser.TakeFocus()` |

So the window hands the focus back after every click on a native part, except while somebody types into a field.

## Steps

After each one the whole program works and could be released. `main` only on the word of the owner.

1. **One header.** Contract and channel, menus, pictures, save, export, keys. First of all: menus and focus on a Mac, which are not checked yet.
2. **Tools and their options**, undo, redo, zoom.
3. **Colour, layers, history**, with small pictures, dragging, groups, masks and the menu of a layer.
4. **Values:** light, levels, curves, colour, mono, effects, filters.
5. **Dialogs**, last the ones with places.
6. **Mac and pen:** pressure and tilt from the program to the page (WKWebView does not report them), the end of the stroke up to the pointer, finish.

The window appears at once; the page needs 1.7 to 4.7 seconds, until then its place shows a placeholder.

## Tests

- `tests/e2e` of MatPixel: a page that hides each part, and an editor without the list that looks the same as before. The description names every command, and every command of a menu exists.
- Headless with `FakeBrowser`: every control sends the right order; pictures of every part, light and dark.
- `RealWindow` in the CI on both systems: menu above the page, keys after a click, a crash of the page.

## Learned in step 1

- **A Mac shows a key with ⌘ to the page first** and gives the menu bar what the page leaves alone, but only when no view above the browser takes the command of the key. The view of Avalonia takes them all, so `WebKitBrowser` puts a view of its own between.
- **The menu bar of a Mac stays the same object** for the life of the window; only what is in it changes.
- **Pasting belongs to the page**, not to the menu: the page asks the program for the clipboard, so a picture comes in exactly once.
- A Mac with a locked screen has no active window. `tests/RealWindow` lets the window say that it is the active one; the rest of the way of a key is the real one.

## Learned in step 2

- **An option is data with a kind** (`docs/HOST.md` of MatPixel): the curve of a slider is a power, not a function, so both sides calculate the same. The same table stands in the tests of both.
- **Only the newest state counts:** `ToolOrders` numbers what somebody does and puts states aside that are older. It needs no timer: whatever the page says a second later counts again.
- **The two colours belong to the tools** and stay when the window is low or the right column is a drawer.
- **A field of the window ends by itself** when somebody clicks into the page: Avalonia hears that the view of the browser took the keys. Until then no command runs, and on a Mac copy, paste and undo of the menu bar mean the field.
- **The shapes of an icon are one path here:** a part that begins with a small `m` needs its own beginning (`Sprites.Alone`), or it is drawn beside the icon.
- All options fit at 1360 px in both languages (a test measures it); in a narrower window they fade out at the edge and the wheel brings them.

## Learned in step 3

- **Layers and history come before the state that answers an order.** While an order is open `EditorTools` keeps them and shows them with the answer: a row that has just been clicked never jumps back.
- **Hundreds of layers cost nothing here:** only the rows one sees exist (a test with 500), and only they ask for their small picture, by a name that never changes its content.
- **A row stays the same object while its layer lives** (`LayerItem`), so nothing under the pointer is ever replaced, and dragging goes on while the page sends something new.
- **A menu or list that closes gives the keys to the field that had them last.** Such a field gives them away again (`ChoiceBox.IsListOpen`).
- **Nothing lies above the browser:** below 1100 px the column is closed; a button in the row of the options or a click on a colour opens it beside the picture.

## Learned in steps 4 and 5

- **A card and a dialog are the same thing:** a form with fields and buttons (`docs/HOST.md` of MatPixel, "A form"). `FormView` draws both; a new adjustment, filter or question of the editor needs no change here, a new kind of field one function.
- **The values take the place of the colour**, because the layers must stay in reach; where the column is 980 px high both are there. In a narrow window the column opens for them by itself.
- **A question stays until the page takes it back.** The window only sends what was pressed; `ok` may end in a problem, which then stands in the same window. Only the cross and Escape close it at once.
- **What was only on its way goes out for good before a button** (`FormView.Flush`), or the button would take an older value.
- **The dialogs with places belong to the program alone:** the page asks for files, a place or a link and waits. Without a connection the dialog of the system is all it takes.
- **The curve may have the keys and the commands still run:** arrows move its point, Ctrl+Z is still the one of the editor (`EditorTools.IsOnCurve`).

## Learned in step 6

- **WebKit takes a pen for a mouse**, but the view gets the real event first: a class made from `WKWebView` reads the pressure and which end it is, and tells the page before WebKit does. The end of a touch is told after it, or the line would end thin.
- **The traffic lights of a Mac go back into the corner whenever AppKit likes**, not only for a new title: `Mac.WatchTitleBar` hears of it and puts them back in the same moment.
- **Tilt is not used:** no brush of MatPixel knows it.

## Not known yet

- A real pen on both systems: the checks use events made by hand.
