# Stitcher

![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-0078D6)
![.NET](https://img.shields.io/badge/.NET-11.0-512BD4)
![License](https://img.shields.io/badge/license-MIT-green)

A lightweight Windows system tray utility built with C# and .NET that integrates directly into the Windows Explorer context menu to pack source code and text files into a single, structured prompt context for Large Language Models (LLMs).

---

## Why Stitcher?

When working with LLMs (ChatGPT, Claude, Gemini, etc.), manually copying multiple files and typing out file paths is tedious and error-prone. **Stitcher** lets you right-click any files or folders in Windows Explorer and immediately get a clean, token-estimated context block with a full directory tree header—without running heavy CLI scripts or web tools.

---

## Features

* **Seamless Windows Explorer Integration:** Adds a **Stitcher** cascade menu to files, folders, folder backgrounds, and the Desktop (via `HKCU`, requiring **no administrator privileges**).
* **Instant Packing:** Copy selected files or entire directory trees straight to the clipboard or save them to a `.txt` file with preserved relative folder structure.
* **Cumulative Bundle Mode:** Accumulate files and folders from different parts of a project into a staging bundle, monitor file count, byte size, and estimated token count (`~4 chars/token`) from the system tray, and export everything in one click.
* **Auto-Wake Background Service:** Even if the tray app is closed, triggering any Explorer context menu command automatically launches the background agent and processes the selection.
* **Multi-Select Batch Debouncing:** Uses Named Pipes with a 250 ms debounce buffer so selecting dozens of files at once in Explorer is grouped into a single unified operation.
* **Smart Filtering:** Automatically skips ignored build/dependency directories (`node_modules`, `.git`, `bin`, `obj`, etc.) and filters by whitelisted code/text extensions.
* **Adaptive Tray Icon & Notifications:** Automatically matches Windows light/dark themes, animates during file collection, supports sleek non-intrusive pill notifications, and reveals saved files in Explorer on click.

---

## Context Menu Actions

### When Files or Folders Are Selected (`Stitcher ▶`)
* **Copy to Clipboard** — Immediately packs the selected items and copies the result to the clipboard.
* **Save as File...** — Immediately packs the selected items and prompts to save as a `.txt` file.
* **Bundle ▶**
  * **Add to Bundle** — Appends the selected files/folders to the staging bundle (ignoring duplicates).
  * **Copy Bundle to Clipboard** — Packs all staged items, copies to clipboard, and clears the bundle.
  * **Save Bundle as File...** — Packs all staged items, saves to a file, and clears the bundle.
  * **Clear Bundle** — Empties the current staging bundle.

### When Right-Clicking Empty Folder Space or Desktop (`Stitcher ▶`)
* **Copy Bundle to Clipboard**
* **Save Bundle as File...**
* **Clear Bundle**

---

## Installation & Build

### Prerequisites
* Windows 10 (build 19041+) or Windows 11
* [.NET 11.0 SDK](https://https://microsoft.com/download/dotnet/11.0) *(Note: If you use an LTS release like .NET 8/9/10, update `<TargetFramework>` in `Stitcher.csproj` accordingly—the codebase uses standard Windows Forms APIs).*

### Build & Publish
```bash
dotnet publish Stitcher/Stitcher.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

1. Copy the compiled `Stitcher.exe` to a permanent directory (e.g., `C:\Tools\Stitcher\`).
2. Launch `Stitcher.exe`. The icon will appear in your system tray and automatically register the context menu entries.
3. *(Windows 11 Note)* Classic shell extensions appear under **Show more options** (`Shift + Right-Click`).

### Uninstallation
To cleanly remove all registry entries created by Stitcher:
1. Right-click the Stitcher tray icon → **Settings** → enable **Remove Menu on Exit**.
2. Click **Exit** (all keys under `HKCU\Software\Classes` will be deleted automatically).
3. Delete `Stitcher.exe` and `appsettings.json`.

---

## Configuration (`appsettings.json`)

Settings are automatically generated in `appsettings.json` next to the executable and can be edited via **Tray Icon → Settings → Edit appsettings.json...**:

```json
{
  "ShowNotifications": true,
  "MinimalNotification": true,
  "ShowContextMenuIcon": true,
  "ContextMenuPosition": "Default",
  "RemoveMenuOnExit": false,
  "DefaultSaveFileName": "project_context",
  "AppendTimestampSuffix": true,
  "DefaultSaveDirectory": "",
  "IgnoredDirectories": [
    "node_modules", ".git", "bin", "obj", ".vs", ".idea", "dist", "build", "__pycache__"
  ],
  "AllowedExtensions": [
    ".cs", ".html", ".css", ".js", ".ts", ".jsx", ".tsx",
    ".json", ".py", ".glsl", ".shader", ".xml", ".md", ".txt", ".yaml", ".yml"
  ]
}
```

| Setting | Description |
| :--- | :--- |
| `ShowNotifications` | Enables or disables completion notifications. |
| `MinimalNotification` | Uses a compact bottom-right floating pill toast instead of standard Windows balloon tips. |
| `ShowContextMenuIcon` | Shows or hides the application icon next to **Stitcher** in Explorer. |
| `ContextMenuPosition` | Controls menu placement in Explorer (`"Default"`, `"Top"`, or `"Bottom"`). |
| `RemoveMenuOnExit` | Unregisters the Explorer context menu entries when exiting the tray app. |
| `DefaultSaveFileName` | Default base filename used in the Save dialog. |
| `AppendTimestampSuffix` | Appends `_yyyyMMdd_HHmmss` to the default filename when saving. |
| `DefaultSaveDirectory` | Default folder for saving files (defaults to the common root of packed files if empty). |
| `IgnoredDirectories` | Directory names skipped during recursive folder traversal (case-insensitive). |
| `AllowedExtensions` | File extensions included when packing context (case-insensitive). |

---

## Output Format

Packed output begins with a relative directory tree header followed by clearly delimited file blocks:

```text
=== PROJECT STRUCTURE ===
Program.cs
ContextBuilder.cs

=== FILE: Program.cs ===
// file contents...

=== FILE: ContextBuilder.cs ===
// file contents...
```

---

## Project Architecture

* **`Program.cs`** — Entry point separating CLI client invocations from the single-instance tray server (`Mutex`).
* **`IpcBridge.cs`** — Named Pipe client and server with a 250 ms debounce buffer to group multi-file Explorer selections into a single batch.
* **`BundleStorage.cs`** — Thread-safe staging storage for cumulative file collection across multiple folders.
* **`ContextBuilder.cs`** — Recursive directory traversal, common ancestor root resolution, and text/token aggregation.
* **`ShellMenuRegistrar.cs`** — Manages `HKCU\Software\Classes` registry keys for files, folders, and background menus.
* **`TrayApplicationContext.cs`** — Tray icon lifecycle, dynamic bundle menu updates, and native file dialogs.
* **`MinimalToastForm.cs`** — Non-intrusive, theme-aware floating pill toast notification window.
* **`TrayIconPainter.cs`** — Theme-aware runtime vector icon rendering and 32-bit `.ico` generation.

---

## License

This project is licensed under the [MIT License](LICENSE).
