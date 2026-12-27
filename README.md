# Droner

Automate anything on Windows without learning a scripting language.

Droner records what you do (clicks, typing, scrolling) and plays it back whenever you want: from its window, from a hotkey, or from a radial menu that pops up at your cursor. It's built to be simple first, like a friendlier AutoHotkey, but it goes deep when you need it.

## What makes it different

- **Recordings that keep working.** Droner remembers *what* you clicked, not only *where*: the button itself, the window it was in, and a small picture of the spot. If the window moves, resizes, changes its title, or the click opens a popup menu that's technically a different window, Droner still finds the right place. It waits for the button to show up, and stops with a message rather than clicking blind. You never have to tell it to "activate that window first".
- **Hotkeys you can actually read.** Every hotkey shows as **keys → what it does → where it works**, grouped by app. The same keys can do different things in different programs: point at a window to pick it, with no class names or window titles to type.
- **Radial menus.** Hold one key (or the middle or side mouse button), flick toward a slice and let go. One key gives you as many actions as you like. The wheel grows as you add slices, or keeps a fixed size if you prefer. The center can be empty, filled, show text, or show your own logo.
- **No code needed, but code welcome.** Everything is a simple list of steps by default. When you want more, any action (or a single step) can be written in **Lua**, **JavaScript** or **PowerShell**, with short commands like `press("ctrl+s")`, `type("hello")`, `click(500, 300)`, `waitwindow("Export")` and `play("My recording")`.

## Download

Get `Droner.exe` from the [Releases page](https://github.com/DontGoToCollege/Droner/releases). It's a single file, with nothing to install. Your recordings are saved in a `Droner-Data` folder next to it (or in `%LOCALAPPDATA%\Droner` if that folder can't be written, like Program Files).

## How to use it

1. **Record:** open *Recordings*, press **Record**, do the task, then press **Pause** (or click Stop). What you type into a password box is saved encrypted (only your Windows account on that PC can play it) and shows as ••••••. If Droner misses one, edit that step and set **Hide this text** to Yes.
2. **Play:** press ▶ on the recording, or press **Hotkey…** to give it keys.
3. **Radial menu:** open *Radial menus*, add a menu, add a slice for each recording, and choose the key to hold.
4. Closing the window keeps Droner running in the tray so your hotkeys keep working. Right-click the tray icon to pause hotkeys or exit.

The **Pause** key stops anything that's playing.

Note: Windows doesn't let normal programs control apps running as administrator. To automate those, run Droner as administrator too.

## License

MIT: free for anyone to use, change and share. See [LICENSE](LICENSE).
