# Moonward 官网

本分支（`gh-pages`）只存官网源码，用 [VitePress](https://vitepress.dev/) 构建。推送后由 GitHub Actions 构建并发布到 <https://turmoilzoom.github.io/Moonward/>，构建产物不提交。

## 本地预览

```powershell
npm start
```

缺依赖会自动安装，然后打开 `http://localhost:5173/Moonward/`。

| 命令 | 作用 |
|---|---|
| `npm run build` | 拉取版本列表并构建到 `.vitepress/dist`，CI 用同一条命令。站内死链会让构建失败 |
| `npm run preview` | 预览构建产物 |
| `npm run releases` | 只更新 `data/releases.json` |
| `node scripts/sync-wiki.mjs` | 从 wiki 同步文档正文 |

本机要走代理才能访问 GitHub 时，先设 `$env:NODE_USE_ENV_PROXY = 1`，否则 Node 不会读 `HTTPS_PROXY`，构建会沿用上次的版本列表。

## 改内容去哪里

| 要改的 | 文件 |
|---|---|
| 首页文案、功能卡片、快捷键、托盘时间线 | `.vitepress/theme/content/home.js` |
| 功能列表（功能页与首页「还有这些」共用） | `.vitepress/theme/content/features.js` |
| 文档的标题、摘要、分组 | `.vitepress/theme/content/docs.js` |
| 文档正文 | 改 wiki，再跑 `sync-wiki.mjs`；不要直接改 `pages/docs/` |
| 更新日志、下载链接 | 不用改，构建时从 GitHub Releases 生成 |
| 顶栏、侧栏、搜索、页面元信息 | `.vitepress/config.mjs` |
| 颜色、字体、按钮 | `.vitepress/theme/styles/base.css` |
| 首页的功能卡片 | `.vitepress/theme/components/FeatureCards.vue`（排列和局域网那张）；启动配置、快捷键、抽卡、性能监控、启动链接、多区服共用文件各在 `SetupsCard.vue`、`HotkeyCard.vue`、`PityCard.vue`、`PerformanceCard.vue`、`LinkBuilder.vue`、`ShareCard.vue`。样式从简：同一种平涂底色，标题在上、一个画面在下，不用渐变、投影和立体效果，颜色只有墨色和一点琥珀色。不放软件界面的截图、仿制图和照片，数字都是示例 |
| 滚动动效 | 首屏和结尾在 `HomePage.vue`：滚动位置经 `lib/follow.js` 变平滑后写进 `--p`、`--q`，CSS 动画按它们定格，所以滚轮一格一格地滚也是连贯的。卡片浮现在 `lib/reveal.js`。屏幕太矮或系统关了动画时是静态布局，改动时两种都要看 |
| 首页的月亮 | `.vitepress/theme/components/MoonCanvas.vue`（打光）、`lib/moon.js`（月相），贴图由 `scripts/moon-texture.py` 生成 |

中英文写在同一个 `{ zh, en }` 里，改一处时对照另一处。

整宽页面里深色的区块要加 `data-night`，顶栏经过时会换成深色玻璃。

## 图片和图标来源

| 素材 | 来源 |
|---|---|
| 月面贴图 | NASA SVS 的 [CGI Moon Kit](https://svs.gsfc.nasa.gov/4720) |
| 游戏图标（`assets/game/`） | 软件仓库的 `src/Starward/static`，权利归各游戏所有 |

## 新增一篇文档

1. 在 `scripts/sync-wiki.mjs` 的 `PAGES` 里加「wiki 页面名 → slug」。
2. 在 `content/docs.js` 的 `entries` 里加标题、摘要与分组。
3. 跑一次 `node scripts/sync-wiki.mjs`，检查 `git diff` 后提交。

同步会用线上 wiki 的内容整篇覆盖 `pages/docs/`。wiki 还没推送的修改会被旧内容盖掉，同步前先把 wiki 推上去。

## 版本信息怎么更新

下载按钮和更新日志在构建时写进网页。构建之后又发了正式版时，页面打开后会查一次 GitHub，把下载按钮换成最新版；更新日志要等下次构建。

在 Actions 页手动运行 **Deploy site**（选 `gh-pages` 分支）可以立即重新构建。

## 旧链接

旧官网的 `#/docs/<slug>`、`#install`、`#screens` 等地址会跳到新页面，规则在 `config.mjs` 的 `legacyRedirect`。
