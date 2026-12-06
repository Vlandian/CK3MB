<p align="center">
  <img src="./AppIcon.png" alt="CK3MB icon" width="104">
</p>

<h1 align="center">CK3MB · CK3 Model Browser</h1>

<p align="center">
  Browse, preview, and export 3D assets from <strong>Crusader Kings III</strong> and its mods.
</p>

<p align="center">
  <a href="https://github.com/Vlandian/CK3MB/releases"><strong>Windows downloads</strong></a>
  &nbsp;·&nbsp;
  <a href="#quick-start">Quick start</a>
  &nbsp;·&nbsp;
  <a href="#export-formats">Export formats</a>
</p>

CK3MB is an open-source Windows x64 tool for CK3 modders and 3D artists. Browse an installed game or mod, inspect its models with their textures in an interactive viewport, and export assets you can open in Blender. CK3MB runs offline and uses the Windows .NET Framework 4.x. Blender is optional.

## What you can do

- **Browse game and mod assets.** Explore models from the base game, installed DLC, and added mods. Categories keep the original folder names. Search by model name or path.
- **Inspect a model in 3D.** Orbit, pan, zoom, switch between preset views, and select a level of detail (LOD). The most detailed LOD opens by default.
- **Find and inspect textures.** CK3MB reads `.asset` material settings and follows references into shared folders. It can use a parent model’s textures for blend shapes. The materials panel shows where each texture came from and lets you preview a map or replace it. Your replacements carry over to exports.
- **Manage a mod library.** Add mods from Steam Workshop, a local folder, or a `.mod` descriptor, then switch between them and the base game. The list is saved between sessions and can be exported or imported as `CK3-mods.json`.
- **Set up your workspace.** Choose an English or Russian interface and set a default folder for model and texture exports.

## Quick start

1. Download the Windows x64 ZIP from [Releases](https://github.com/Vlandian/CK3MB/releases) or build it locally. Extract the entire ZIP to one folder.
2. Run `CK3MB.exe`. If Steam detection does not find your installation, click **Game folder** and select the **Crusader Kings III** folder or its `game` subfolder.
3. Select a category or search for a model. Drag with the **left mouse button** to orbit, drag with the **right mouse button** to pan, and use the **mouse wheel** to zoom.
4. Choose an LOD and an output format, then click **Export**. If you have set a default export folder, CK3MB saves the files there. Otherwise, it asks you to choose a folder.

### Settings

Open **Settings…** to switch between English and Russian. The interface updates immediately after you save. Original game and mod folder names appear as they do on disk.

Set a **Default export folder** to skip the folder picker for model and texture-set exports. Each export goes in its own subfolder. Use **▾** next to **Export** to choose a different destination for one export. When converting a single DDS file, the save dialog starts in the default folder and lets you choose the format and filename. Both settings are saved between sessions.

### Working with mods

Open **Mods…** and use **Installed…** to pick a detected mod. You can also add a mod folder or a `.mod` file directly. Click **Save**, then choose the mod or **Base CK3** from the source selector at the top.

For mod models, texture lookup can use the selected mod, added mods listed as its dependencies, and the base game. Extract archived mods before adding them. The saved JSON list stores local paths, so those folders must be available when you reopen it.

## Export formats

| Format | What you get |
| :--- | :--- |
| **GLB** | Geometry, available UV maps, materials, and embedded PNG textures. Includes the skeleton and vertex weights when available. |
| **FBX** | Binary FBX 7.4 with geometry, normals, available UV maps, and the skeleton and vertex weights when available. Diffuse and normal textures link to PNG files in the `textures` folder. The original properties map is included as a separate PNG. |
| **OBJ + MTL** | Geometry, the primary UV map, and a material file that links to exported PNG textures. Keep the OBJ, MTL, and textures folder together. |
| **PLY** | Binary mesh with normals and primary UVs when they are available across the selected parts. |
| **PNG, TIFF, TGA** | The selected model’s available texture maps with their alpha channel. |
| **JPEG, BMP** | RGB copies of the texture maps. JPEG is lossy and works best for color previews. |

For models with multiple LODs, the selected LOD determines what is exported. Select **All LODs** to include every level. The viewport uses simplified lighting, so in-game colors and shader effects may differ. Separate CK3 `.anim` files are outside the model export workflow.

Keep FBX and OBJ exports with their `textures` directories when moving or sharing them. Use **Convert DDS…** to convert an individual DDS file to any supported image format.

## Build from source

Install the .NET SDK and the x64 MSVC build tools. Run the build script from the repository root.

```powershell
.\build.ps1
```

The script builds a runnable folder at `dist\`. It contains `CK3MB.exe`, the external DDS decoder `PdxDds.dll`, `Main.xaml`, `AppIcon.ico`, and the license notices. Keep these files together. The app checks the SHA-256 of the DLL and XAML against the values recorded at build time. Rebuild after editing those sources.

The [MIT license](./LICENSE) covers the CK3MB code. The C# application, XAML interface, and C wrapper for the DDS decoder are included in the repository.

## Credits

CK3MB is an unofficial utility for *Crusader Kings III* by Paradox Interactive. DDS block decompression uses Sergii “iOrange” Kudlai’s [bcdec](https://github.com/iOrange/bcdec). Its license notice is included in [`bcdec.h`](./bcdec.h). The FBX writer follows the [Blender Foundation’s binary FBX format specification](https://code.blender.org/2013/08/fbx-binary-file-format-specification/).
