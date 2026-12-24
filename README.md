# PhotoTo3mf Studio

Turns a photo (PNG, JPG, WebP or BMP) into a multi-color 3D model with 1 to 4 filament colors, saved as a watertight `.3mf` file. It runs on your own computer, either in the browser or as a Windows desktop app.

The files are made for Anycubic Slicer Next, OrcaSlicer and Bambu Studio, for example with an Anycubic Kobra 3 and ACE Pro.

![Four-color relief model of a mountain picture in the 3D preview](docs/images/relief.webp)

## What it does

- **Flat**: a flat model where each color is a separate part. Good for coasters, logos and keychains.
- **Relief**: each filament color gets its own height.
- **HueForge-style layers**: blends colors by layer thickness and filament translucency (transmission distance), using a Beer-Lambert simulation.
- **3MF color remapping**: opens an existing `.3mf` file and assigns its colors to other filament slots.
- **Shapes**: rectangle, circle, silhouette, bookmark and Christmas ornaments, with an optional keychain hole.

| Original and four-color version | HueForge-style layers |
| --- | --- |
| ![Original picture next to its four-color version](docs/images/compare.webp) | ![The same picture as a layered model](docs/images/hueforge.webp) |

The user interface is in Lithuanian.

## Requirements

- .NET 9 SDK
- Node.js 20.19+ or 22.12+
- Windows with the WebView2 runtime, for the desktop app

## Run it

Install the web packages once:

```powershell
cd src/PhotoTo3mf.Web
npm ci
cd ../..
```

Start the API and the web interface together:

```powershell
.\start-dev.ps1
```

Then open http://localhost:5174. The API runs on http://localhost:5230.

To build the Windows desktop app into the `publish` folder:

```powershell
.\build-desktop.ps1
```

## Tests

```powershell
dotnet test
```

The tests run the whole conversion and check that the meshes are watertight and the `.3mf` archives are valid.

## Project structure

| Folder | Contents |
| --- | --- |
| `src/PhotoTo3mf.Domain` | Settings, mesh and color models |
| `src/PhotoTo3mf.Application` | Conversion pipeline and interfaces |
| `src/PhotoTo3mf.Infrastructure` | Image processing (SkiaSharp), mesh generation, 3MF export and remapping |
| `src/PhotoTo3mf.Api` | ASP.NET Core API |
| `src/PhotoTo3mf.Web` | React and Three.js interface |
| `src/PhotoTo3mf.Desktop` | Windows app (WPF and WebView2) |
| `tests/PhotoTo3mf.Tests` | xUnit tests |

## Compatibility note

Exported files name BambuStudio as the application in their metadata. Slicers based on Bambu Studio need this to load the color assignments. This project is not affiliated with Bambu Lab, Anycubic, OrcaSlicer or HueForge.

## License

[MIT](LICENSE)
