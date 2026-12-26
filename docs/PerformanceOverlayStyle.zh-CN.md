# 性能监控样式文件

「设置 > 性能监控 > 样式」里可以选用内置样式，也可以点「自定义」调整后另存。游戏正在运行时，游戏画面上的面板会跟着调整变化，取消则恢复原样。自己的样式可以导出成文件分享，别人导入后就能使用。

打开这个设置页时，软件会从 [Moonward-Assets](https://github.com/TurmoilZoom/Moonward-Assets) 获取新增的样式，不需要更新软件；没有网络时使用内置的和上次获取的样式。

各种性能监控软件的样式文件都只有自己能用，没有通用的标准。Moonward 使用本文介绍的 JSON 文件，导入时也可以选择 CapFrameX、PresentMon 和 MangoHud 的文件，会自动转换。


## 示例

```json
{
  "version": 1,
  "name": "我的样式",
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

除 `name` 外都可以不写，不写的使用默认值。可以写 `//` 注释；写了不认识的项目会提示错误，不会导入。


## 项目

- 颜色写作 `#RRGGBB`，或者带透明度的 `#AARRGGBB`（`AA` 为 `00` 时完全透明，`FF` 时不透明）。
- 圆角、留白、间距和文字大小都是倍数，以设置里的「文字大小」为 1，调整文字大小时会一起变化。
- 显示哪些项目、位置、边距和文字大小由使用者在设置里决定，不在样式文件里。

| 项目 | 可以填写 | 默认值 | 说明 |
| ---- | -------- | ------ | ---- |
| `version` | 整数 | `1` | 格式版本，目前只有 1 |
| `name` | 文本 | 必填 | 名称，最多 60 个字 |
| `author` | 文本 | 无 | 作者 |
| `layout` | `line`、`list`、`rows`、`tiles` | `line` | 全部排在一行、每项一行、每个硬件一行、方块 |
| `indicator` | `none`、`bar`、`graph` | `none` | 图示：无、进度条、曲线；只用于 `list` 和 `tiles` |
| `columns` | 0～10 | `0` | 方块排成几列，0 为不换行；只用于 `tiles` |
| `fontFamily` | 文本 | 系统界面字体 | 字体名，可以用逗号写几个备选；不能是字体文件的路径 |
| `labelWeight` | 100～900 | `400` | 名称的粗细，400 为常规，700 为粗体 |
| `valueWeight` | 100～900 | `400` | 数值的粗细 |
| `labelScale` | 0.5～3 | `1` | 名称的大小 |
| `valueScale` | 0.5～3 | `1` | 数值的大小 |
| `backgroundColor` | 颜色 | `#202020` | 背景颜色，透明度用下一项 |
| `backgroundOpacity` | 0～100 | `80` | 选用这个样式时的背景不透明度（%），之后可以在设置里调整 |
| `borderColor` | 颜色 | 无 | 面板的边框 |
| `borderWidth` | 0～4 | `1` | 边框粗细（像素） |
| `cornerRadius` | 0～4 | `0.5` | 圆角 |
| `paddingX` | 0～4 | `0.8` | 左右留白 |
| `paddingY` | 0～4 | `0.5` | 上下留白 |
| `itemSpacing` | 0～4 | `0.6` | 左右相邻两项的间距 |
| `lineSpacing` | 0～4 | `0.1` | 上下相邻两行的间距 |
| `tileColor` | 颜色 | 无 | 每个方块的底色；只用于 `tiles` |
| `dividerColor` | 颜色 | 无 | 不同硬件之间的竖线；只用于 `line` |
| `outlineColor` | 颜色 | 无 | 文字描边 |
| `outlineWidth` | 0～4 | `1` | 描边粗细（像素） |
| `labelColor` | 颜色 | 所属硬件的颜色 | 名称的颜色 |
| `valueColor` | 颜色 | 所属硬件的颜色 | 数值的颜色 |
| `indicatorColor` | 颜色 | 所属硬件的颜色 | 进度条和曲线的颜色 |
| `trackColor` | 颜色 | `#30FFFFFF` | 进度条和曲线的底色 |
| `gpuColor` | 颜色 | `#FFFFFF` | 显卡和帧率的颜色 |
| `videoMemoryColor` | 颜色 | 与显卡相同 | 显存的颜色 |
| `cpuColor` | 颜色 | `#FFFFFF` | 处理器的颜色 |
| `memoryColor` | 颜色 | `#FFFFFF` | 内存的颜色 |
| `warningColor` | 颜色 | `#FFD04A` | 数值偏高时的颜色 |
| `criticalColor` | 颜色 | `#FF7B72` | 数值接近上限时的颜色 |


## 存放位置

自己的样式存放在数据文件夹的 `PerformanceOverlayStyles` 文件夹里，每个样式一个文件，可以从样式右侧的「更多 > 打开文件夹」进入。直接修改或放入文件后，重新打开「性能监控」设置页生效。


## 导入其他软件的样式

按文件内容自动判断是哪个软件的，转换后存成自己的样式，可以继续调整。只转换外观，显示哪些项目、位置和文字大小仍用 Moonward 里的设置。

| 软件 | 文件 |
| ---- | ---- |
| CapFrameX | 设计器导出的 `.json`；旧版的 `OverlayEntryConfiguration_0.json` |
| PresentMon | 保存的叠加层配置（loadout）`.json` |
| MangoHud | `MangoHud.conf`，扩展名须为 `.conf` |

RivaTuner Statistics Server 和 MSI Afterburner 的 `.ovl` 没有公开的格式说明，不支持。

官方样式可以从这些地方下载，打开其中一个 `.json` 文件，再点右上角的下载按钮：

- [CapFrameX 的样式模板](https://github.com/CXWorld/CapFrameX/tree/HEAD/overlay-templates)
- [PresentMon 的预设](https://github.com/GameTechDev/PresentMon/tree/HEAD/IntelPresentMon/AppCef/ipm-ui-vue/presets)

### CapFrameX

设计器里的内容可以随意摆放，Moonward 的面板按固定的方式排列，所以转换后颜色和字体相同，版式只是接近。图片、图标、自由摆放的位置和帧率图表不会转换。

| CapFrameX | 用途 |
| --------- | ---- |
| 各数据项的名称、数值、进度条颜色 | 名称、数值和各硬件的颜色，取用得最多的 |
| 面板的颜色、边框、圆角 | 背景颜色、不透明度、边框和圆角 |
| 名称的位置、画布的宽高 | 很宽的用 `line`，名称在数值上方或下方的用 `tiles`，其他用 `list` |
| 字体 | 字体 |

旧版文件只有名称和数值的颜色，转换后没有背景，文字带描边。

### PresentMon

| PresentMon | 用途 |
| ---------- | ---- |
| `fontColor`、`textColor`、`valueTextColor` | 名称和数值的颜色 |
| `lineColor` | 各硬件的颜色，用作曲线的颜色 |
| `backgroundColor` | 背景，会叠加到 PresentMon 默认的背景上 |

整个叠加层的背景和字体存在 PresentMon 的另一份设置里，不在这个文件中，转换时使用默认值。

### MangoHud

没写的外观项目使用 MangoHud 的默认值。

| MangoHud | 用途 |
| -------- | ---- |
| `horizontal` | 全部排在一行，没有时每个硬件一行 |
| `background_color`、`background_alpha` | 背景颜色和不透明度 |
| `text_color`、`gpu_color`、`cpu_color`、`vram_color`、`ram_color` | 数值和各硬件的颜色 |
| `horizontal_separator_color` | 不同硬件之间的竖线 |
| `text_outline`、`text_outline_color`、`text_outline_thickness` | 文字描边 |
| `round_corners`、`font_size` | 圆角，按文字大小换算 |
| `alpha` | 文字的不透明度 |

`font_file` 是字体文件的路径，不会读取。
