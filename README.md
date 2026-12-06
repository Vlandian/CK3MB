<p align="center">
  <img src="./AppIcon.png" alt="CK3MB icon" width="104">
</p>

<h1 align="center">CK3MB · CK3 Model Browser</h1>

<p align="center">
  Browse, preview, and export 3D assets from <strong>Crusader Kings III</strong> and its mods.
</p>

<p align="center">
  <a href="./CK3MB.exe"><strong>Get CK3MB.exe</strong></a>
  &nbsp;·&nbsp;
  <a href="#quick-start">Quick start</a>
  &nbsp;·&nbsp;
  <a href="#export-formats">Export formats</a>
</p>

CK3MB is a standalone Windows x64 tool for CK3 modders and 3D artists. Browse an installed game or mod, inspect its models with their textures in an interactive viewport, and export assets you can open in Blender. CK3MB runs offline and uses the Windows .NET Framework 4.x. Blender is optional.

## What you can do

- **Browse game and mod assets.** Explore models from the base game, installed DLC, and added mods. Categories keep the original folder names. Search by model name or path.
- **Inspect a model in 3D.** Orbit, pan, zoom, switch between preset views, and select a level of detail (LOD). The most detailed LOD opens by default.
- **Find and inspect textures.** CK3MB reads `.asset` material settings and follows references into shared folders. It can use a parent model’s textures for blend shapes. The materials panel shows where each texture came from and lets you preview a map or replace it. Your replacements carry over to exports.
- **Manage a mod library.** Add mods from Steam Workshop, a local folder, or a `.mod` descriptor, then switch between them and the base game. The list is saved between sessions and can be exported or imported as `CK3-mods.json`.

## Quick start

1. Open [`CK3MB.exe`](./CK3MB.exe) in the repository and download the file.
2. Run the executable. If Steam detection does not find your installation, click **Папка игры** (*Game folder*) and select the **Crusader Kings III** folder or its `game` subfolder.
3. Select a category or search for a model. Drag with the **left mouse button** to orbit, drag with the **right mouse button** to pan, and use the **mouse wheel** to zoom.
4. Choose an LOD and an output format, then click **Экспорт…** (*Export*) and select a destination.

The current interface is in Russian. Original game and mod folder names appear as they do on disk.

### Working with mods

Open **Моды…** (*Mods*) and use **Установленные…** (*Installed*) to pick a detected mod. You can also add a mod folder or a `.mod` file directly. Click **Сохранить** (*Save*), then choose the mod or **Базовая CK3** (*Base CK3*) from the source selector at the top.

For mod models, texture lookup can use the selected mod, added mods listed as its dependencies, and the base game. Extract archived mods before adding them. The saved JSON list stores local paths, so those folders must be available when you reopen it.

## Export formats

| Format | What you get |
| :--- | :--- |
| **GLB** | Geometry, available UV maps, materials, and embedded PNG textures. Includes the skeleton and vertex weights when available. |
| **OBJ + MTL** | Geometry, the primary UV map, and a material file that links to exported PNG textures. Keep the OBJ, MTL, and textures folder together. |
| **PNG** | The selected model’s available texture maps, with their channels preserved. For a single DDS file, use the **DDS → PNG** button. |

For models with multiple LODs, the selected LOD determines what is exported. Select **Все LOD** (*All LODs*) to include every level. The viewport uses simplified lighting, so in-game colors and shader effects may differ. Separate CK3 `.anim` files are outside the model export workflow.

## Build from source

Install the .NET SDK and the x64 MSVC build tools. Run the build script from the repository root.

```powershell
.\build.ps1
```

The script writes `CK3MB.exe` to the parent directory.

## Credits

CK3MB is an unofficial utility for *Crusader Kings III* by Paradox Interactive. DDS block decompression uses Sergii “iOrange” Kudlai’s [bcdec](https://github.com/iOrange/bcdec). Its license notice is included in [`bcdec.h`](./bcdec.h).
