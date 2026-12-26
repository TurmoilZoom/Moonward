# Performance Monitor Style Files

In “Settings > Performance Monitor > Style” you can pick a built-in style, or select “Customize” to adjust it and save your own. While a game is running, the panel on the game follows your changes, and canceling restores it. Your styles can be exported to a file and imported by others.

When you open this settings page, the app gets newly added styles from [Moonward-Assets](https://github.com/TurmoilZoom/Moonward-Assets) without an app update. Offline, it uses the built-in styles and the ones it got last time.

Every monitoring tool has its own style format and there is no common standard. Moonward uses the JSON files described here. You can also import files from CapFrameX, PresentMon and MangoHud, which are converted automatically.


## Example

```json
{
  "version": 1,
  "name": "My Style",
  "layout": "list",
  "indicator": "bar",
  "fontFamily": "Segoe UI",
  "valueWeight": 600,
  "backgroundColor": "#101820",
  "backgroundOpacity": 60,
  "labelColor": "#B4FFFFFF",
  "valueColor": "#FFFFFF",
  "gpuColor": "#7EE081",
  "cpuColor": "#6CB8FF",
  "memoryColor": "#FFB86B"
}
```

Everything except `name` is optional and falls back to the default. `//` comments are allowed. Files with unknown items are rejected with an error.


## Items

- Colors are written as `#RRGGBB`, or as `#AARRGGBB` with opacity (`AA` is `00` for fully transparent and `FF` for opaque).
- Corner radius, padding, spacing and text sizes are multiples of the “Text Size” setting, so they scale together with it.
- The displayed items, position, margins and text size are chosen by the user in the settings and are not part of the file.

| Item | Accepted values | Default | Description |
| ---- | --------------- | ------- | ----------- |
| `version` | Integer | `1` | Format version; currently always 1 |
| `name` | Text | Required | Name, up to 60 characters |
| `author` | Text | None | Author |
| `layout` | `line`, `list`, `rows`, `tiles` | `line` | Everything on one line, one item per line, one device per line, or tiles |
| `indicator` | `none`, `bar`, `graph` | `none` | None, progress bar or graph; used by `list` and `tiles` only |
| `columns` | 0–10 | `0` | Number of tile columns, 0 for a single row; used by `tiles` only |
| `fontFamily` | Text | System UI font | Font name, or several separated by commas; paths to font files are not accepted |
| `labelWeight` | 100–900 | `400` | Weight of the names; 400 is regular, 700 is bold |
| `valueWeight` | 100–900 | `400` | Weight of the values |
| `labelScale` | 0.5–3 | `1` | Size of the names |
| `valueScale` | 0.5–3 | `1` | Size of the values |
| `backgroundColor` | Color | `#202020` | Background color; use the next item for its opacity |
| `backgroundOpacity` | 0–100 | `80` | Background opacity (%) when the style is selected; it can be changed in the settings afterwards |
| `borderColor` | Color | None | Panel border |
| `borderWidth` | 0–4 | `1` | Border thickness in pixels |
| `cornerRadius` | 0–4 | `0.5` | Corner radius |
| `paddingX` | 0–4 | `0.8` | Left and right padding |
| `paddingY` | 0–4 | `0.5` | Top and bottom padding |
| `itemSpacing` | 0–4 | `0.6` | Space between items side by side |
| `lineSpacing` | 0–4 | `0.1` | Space between lines |
| `tileColor` | Color | None | Background of each tile; used by `tiles` only |
| `dividerColor` | Color | None | Vertical line between devices; used by `line` only |
| `outlineColor` | Color | None | Text outline |
| `outlineWidth` | 0–4 | `1` | Outline thickness in pixels |
| `labelColor` | Color | Color of the device | Color of the names |
| `valueColor` | Color | Color of the device | Color of the values |
| `indicatorColor` | Color | Color of the device | Color of progress bars and graphs |
| `trackColor` | Color | `#30FFFFFF` | Background of progress bars and graphs |
| `gpuColor` | Color | `#FFFFFF` | Color of the graphics card and the frame rate |
| `videoMemoryColor` | Color | Same as the graphics card | Color of the video memory |
| `cpuColor` | Color | `#FFFFFF` | Color of the processor |
| `memoryColor` | Color | `#FFFFFF` | Color of the memory |
| `warningColor` | Color | `#FFD04A` | Color of high values |
| `criticalColor` | Color | `#FF7B72` | Color of values near the limit |


## Location

Your styles are stored in the `PerformanceOverlayStyles` folder inside the data folder, one file per style. Open it from “More > Open Folder” next to the style. After editing or adding files there, reopen the Performance Monitor settings page.


## Importing styles from other tools

Moonward detects the tool from the file’s content, converts the file and saves it as one of your styles, which you can then adjust. Only the appearance is converted. The items shown, the position and the text size still come from your Moonward settings.

| Tool | File |
| ---- | ---- |
| CapFrameX | A `.json` exported from the designer, or the older `OverlayEntryConfiguration_0.json` |
| PresentMon | A saved overlay loadout (`.json`) |
| MangoHud | `MangoHud.conf`; the extension must be `.conf` |

The `.ovl` files of RivaTuner Statistics Server and MSI Afterburner have no public format description and are not supported.

Official styles can be downloaded here. Open one of the `.json` files, then select the download button at the top right:

- [CapFrameX overlay templates](https://github.com/CXWorld/CapFrameX/tree/HEAD/overlay-templates)
- [PresentMon presets](https://github.com/GameTechDev/PresentMon/tree/HEAD/IntelPresentMon/AppCef/ipm-ui-vue/presets)

### CapFrameX

The designer lets you place content freely, while Moonward’s panel has fixed arrangements. The colors and font carry over, but the arrangement is only similar. Pictures, icons, free positions and frame time charts are not converted.

| CapFrameX | Used for |
| --------- | -------- |
| Label, value and bar colors of each reading | Colors of the labels, the values and each device; the most used color wins |
| Panel color, border and corner radius | Background color and opacity, border and corner radius |
| Label position and canvas size | `line` for very wide designs, `tiles` when labels are above or below the values, otherwise `list` |
| Font | Font |

The older file only has label and value colors. It becomes a style without a background and with outlined text.

### PresentMon

| PresentMon | Used for |
| ---------- | -------- |
| `fontColor`, `textColor`, `valueTextColor` | Colors of the labels and values |
| `lineColor` | Color of each device, used for the graphs |
| `backgroundColor` | Background, blended with PresentMon’s default overlay background |

The background and font of the whole overlay are stored in a separate PresentMon settings file, so the defaults are used.

### MangoHud

Appearance items that are not in the file use MangoHud’s defaults.

| MangoHud | Used for |
| -------- | -------- |
| `horizontal` | Everything on one line; otherwise one device per line |
| `background_color`, `background_alpha` | Background color and opacity |
| `text_color`, `gpu_color`, `cpu_color`, `vram_color`, `ram_color` | Colors of the values and of each device |
| `horizontal_separator_color` | Vertical line between devices |
| `text_outline`, `text_outline_color`, `text_outline_thickness` | Text outline |
| `round_corners`, `font_size` | Corner radius, relative to the text size |
| `alpha` | Text opacity |

`font_file` is a path to a font file and is not read.
