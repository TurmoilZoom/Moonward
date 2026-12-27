/**
 * 功能目录：功能页每组一张卡片，首页「还有这些」也从这里取名字。
 * keys 是默认快捷键，标在名字旁边。
 */
export const featureGroups = [
  {
    id: 'launch',
    name: { zh: '启动', en: 'Launching' },
    items: [
      {
        id: 'setups',
        name: { zh: '多套启动配置', en: 'Launch setups' },
        desc: {
          zh: '账号、启动参数和启动程序存成一套，同一个游戏可以存很多套，点一下就切换。国服可以在启动时自动登录选定的账号。',
          en: 'Save an account, launch options, and a launcher program as one setup. Keep several per game and switch with one click. On CN servers the chosen account is signed in at launch.',
        },
      },
      {
        id: 'shortcut',
        name: { zh: '桌面快捷方式', en: 'Desktop shortcuts' },
        desc: {
          zh: '每套配置都能生成桌面图标，图标可以换成自己的。勾选「关闭 UAC 提示」后，只在创建时同意一次，之后双击直接进游戏。',
          en: 'Turn any setup into a desktop icon, with your own image if you like. Tick “Skip UAC prompt” to approve once at creation and launch straight into the game after that.',
        },
      },
      {
        id: 'link',
        name: { zh: 'moonward:// 链接', en: 'moonward:// links' },
        desc: {
          zh: '用一条链接启动游戏，可以放进脚本或其他工具。需要先在设置里打开。',
          en: 'Start a game from a link, for scripts or other tools. Enable it in settings first.',
        },
      },
      {
        id: 'tools',
        name: { zh: '配合 BetterGI 等工具', en: 'Works with BetterGI and others' },
        desc: {
          zh: '把工具设成自定义启动程序，常用参数直接勾选，不用手写命令行。',
          en: 'Set the tool as a custom launcher and tick the options you need instead of typing a command line.',
        },
      },
      {
        id: 'custom-game',
        name: { zh: '添加其他游戏', en: 'Add other games' },
        desc: {
          zh: '把任意游戏加进图标栏，设置名称、图标和背景。启动配置和时长统计同样可用。',
          en: 'Add any game to the icon bar with its own name, icon, and background. Setups and play time work there too.',
        },
      },
    ],
  },
  {
    id: 'install',
    name: { zh: '下载与安装', en: 'Installing' },
    items: [
      {
        id: 'download',
        name: { zh: '下载、更新与修复', en: 'Download, update, repair' },
        desc: {
          zh: '安装、更新、预下载和修复游戏，不需要官方启动器。',
          en: 'Install, update, pre-download, and repair games without the official launcher.',
        },
      },
      {
        id: 'lan-transfer',
        name: { zh: '局域网传输', en: 'LAN transfer' },
        desc: {
          zh: '把装好的游戏直接传给同一网络里的其他电脑，对方不用重新下载。对方点一下这台电脑就能连接，数据加密，不经过互联网。中断后可以继续，对方已经装有游戏时只传有变化的文件。其他文件和文件夹可以从工具箱里传。',
          en: 'Send installed games straight to other PCs on your network, so they need no download. The other PC connects with one click; data is encrypted and never crosses the internet. Interrupted transfers resume, and a PC that already has the game gets only the changed files. Other files and folders can be sent from the toolbox.',
        },
      },
      {
        id: 'hard-link',
        name: { zh: '多个区服共用文件', en: 'Share files between servers' },
        desc: {
          zh: '同一个游戏装了两个区服时，相同的文件只存一份，能省下几十 GB。已经分开安装的也可以合并。',
          en: 'With two servers of one game installed, identical files are stored once, which can save tens of gigabytes. Existing separate installs can be merged.',
        },
      },
      {
        id: 'self-update',
        name: { zh: '软件静默更新', en: 'Silent app updates' },
        desc: {
          zh: '新版本在后台下载，退出时安装。默认走国内线路 CNB，不可用时改走 GitHub。',
          en: 'New versions download in the background and install on exit, from CNB by default with GitHub as the fallback.',
        },
      },
    ],
  },
  {
    id: 'daily',
    name: { zh: '每日', en: 'Daily' },
    items: [
      {
        id: 'check-in',
        name: { zh: '自动签到', en: 'Auto check-in' },
        desc: {
          zh: '每个游戏一个开关。启动软件时签一轮，留在托盘时过了零点再签。可以选择签到后发系统通知。',
          en: 'One switch per game. It runs when the app starts and again after midnight while in the tray, with an optional notification.',
        },
      },
      {
        id: 'cloud',
        name: { zh: '云游戏时长', en: 'Cloud gaming time' },
        desc: {
          zh: '查看国服云·原神和云·绝区零的畅玩卡与剩余时长，并自动领取每天的免费时长。',
          en: 'See pass status and time left for Cloud Genshin and Cloud Zenless (CN), and claim the daily free time automatically.',
        },
      },
      {
        id: 'notes',
        name: { zh: '实时便笺与体力提醒', en: 'Real-time notes and reminders' },
        desc: {
          zh: '首页显示体力、委托和派遣进度，体力快满时发通知。',
          en: 'Stamina, commissions, and expeditions on the home page, with a notification before stamina fills up.',
        },
      },
      {
        id: 'calendar',
        name: { zh: '活动日历', en: 'Event calendar' },
        desc: {
          zh: '原神、星穹铁道和绝区零当期的卡池、活动与挑战，按剩余时间列出。',
          en: 'Current banners, events, and challenges for Genshin, Star Rail, and Zenless, with time remaining.',
        },
      },
      {
        id: 'codes',
        name: { zh: '前瞻直播兑换码', en: 'Livestream codes' },
        desc: {
          zh: '国服前瞻直播放出兑换码时发通知，在首页一键复制。',
          en: 'Get notified when CN livestream codes drop and copy them from the home page.',
        },
      },
    ],
  },
  {
    id: 'records',
    name: { zh: '记录与统计', en: 'Records' },
    items: [
      {
        id: 'gacha',
        keys: ['Alt+G'],
        name: { zh: '抽卡记录', en: 'Gacha history' },
        desc: {
          zh: '统计平均抽数、不歪概率和保底进度，可以按版本分组、筛选卡池、导出分享图，也支持 UIGF 导入导出。',
          en: 'Average pulls, 50/50 win rate, and pity, grouped by version or filtered by pool. Export a share image, or import and export UIGF.',
        },
      },
      {
        id: 'battle',
        name: { zh: '战绩与月报', en: 'Battle records and reports' },
        desc: {
          zh: '深渊、式舆防卫战、危局强袭战和月报都会存到本机，可以设定每隔几天、每周或每月自动更新，不怕漏掉一期。',
          en: 'Abyss, Shiyu Defense, Deadly Assault, and monthly reports are saved locally and can refresh on a schedule so you never miss a period.',
        },
      },
      {
        id: 'build',
        name: { zh: '绝区零养成指南', en: 'Zenless build guide' },
        desc: {
          zh: '查看代理人的技能、音擎和驱动盘，计算升级所需的材料。',
          en: 'Look up agent skills, W-Engines, and Drive Discs, and work out the materials you need.',
        },
      },
      {
        id: 'play-time',
        name: { zh: '游戏时长', en: 'Play time' },
        desc: {
          zh: '按天、按游戏统计，电脑睡眠的时间会自动扣除。还可以记录每次游戏的显卡温度、占用和功耗，默认关闭。',
          en: 'Counted per day and per game, with time asleep left out. It can also log GPU temperature, load, and power for each session; this is off by default.',
        },
      },
    ],
  },
  {
    id: 'in-game',
    name: { zh: '游戏内', en: 'In game' },
    items: [
      {
        id: 'screenshot',
        keys: ['Alt+D'],
        name: { zh: '截图', en: 'Screenshots' },
        desc: {
          zh: '和游戏自带的截图放在一起，按日期浏览。',
          en: 'Browse them by date alongside the game’s own screenshots.',
        },
      },
      {
        id: 'recording',
        keys: ['Alt+V', 'Alt+B'],
        name: { zh: '录屏、即时回放与剪辑', en: 'Recording, instant replay, and trimming' },
        desc: {
          zh: '只录游戏窗口，由显卡编码。即时回放默认关闭，打开后按 Alt+B 保存刚才的一段。录好后可以直接截掉开头和结尾，不重新编码，画质没有损失。',
          en: 'Records only the game window, encoded on the GPU. Instant replay is off by default; once on, Alt+B saves what just happened. Cut the start and end of any recording without re-encoding or losing quality.',
        },
      },
      {
        id: 'performance',
        keys: ['Alt+P'],
        name: { zh: '性能监控', en: 'Performance overlay' },
        desc: {
          zh: '在画面上显示帧率、1% Low，以及显卡、处理器和内存的状态，不会出现在截图和录像里。显示帧率要先用管理员权限授权一次，其他项目不需要。',
          en: 'Frame rate, 1% low, and GPU, CPU, and memory readings on screen, kept out of screenshots and recordings. The frame rate needs administrator approval once; the other readings do not.',
        },
      },
      {
        id: 'gamepad',
        name: { zh: '手柄按键', en: 'Gamepad buttons' },
        desc: {
          zh: '用导航键和分享键截图、录屏、保存即时回放，或触发指定的键盘按键。导航键的单击、双击和长按可以分别设置。',
          en: 'Use the guide and share buttons to take screenshots, record, save a replay, or trigger a key. Press, double-press, and hold on the guide button can each do something different.',
        },
      },
    ],
  },
  {
    id: 'personal',
    name: { zh: '外观与数据', en: 'Look and data' },
    items: [
      {
        id: 'background',
        name: { zh: '自定义背景', en: 'Custom backgrounds' },
        desc: {
          zh: '使用自己的图片或视频。绝区零还可以选好感壁纸和满影画，并随机更换。图库里的图片可以右键设为桌面壁纸。',
          en: 'Use your own image or video. For Zenless, pick Trust wallpapers and Mindscape art, shuffled if you like. Right-click an image in the gallery to set it as your desktop wallpaper.',
        },
      },
      {
        id: 'toolbar',
        name: { zh: '首页功能栏', en: 'Home toolbar' },
        desc: {
          zh: '每个游戏单独设置右侧功能栏显示哪些按钮、按什么顺序。',
          en: 'Choose which buttons appear on the home toolbar and in what order, per game.',
        },
      },
      {
        id: 'sync',
        name: { zh: '局域网同步', en: 'LAN sync' },
        desc: {
          zh: '换电脑时输入验证码，把抽卡、战绩和游戏时长记录搬过去。只补上缺少的记录，不传账号登录信息。传游戏文件请用「局域网传输」。',
          en: 'Moving to a new PC? Enter a code to bring over gacha, battle, and play-time records. It only adds what is missing and never sends account logins. For game files, use LAN transfer.',
        },
      },
      {
        id: 'backup',
        name: { zh: '备份与还原', en: 'Backup and restore' },
        desc: {
          zh: '随时备份数据库，还原时可以选择合并或覆盖，不会改动本机设置。',
          en: 'Back up the database at any time and restore by merging or replacing. Your settings are left alone.',
        },
      },
      {
        id: 'cloud-backup',
        name: { zh: '云备份（WebDAV）', en: 'Cloud backup (WebDAV)' },
        desc: {
          zh: '填好自己的网盘或 NAS，点「立即备份」时会同时传一份上去，换电脑后可以直接从云端还原。支持坚果云、123 云盘、Nextcloud、群晖等 WebDAV 服务，每台电脑保留最近 10 份。备份里没有账号登录信息。',
          en: 'Add your own cloud storage or NAS, and “Back Up Now” uploads a copy there too, ready to restore on another PC. Works with WebDAV services such as Nutstore, 123Pan, Nextcloud, and Synology, and keeps the latest 10 backups per PC. Backups never contain account logins.',
        },
      },
      {
        id: 'languages',
        name: { zh: '12 种界面语言', en: '12 languages' },
        desc: {
          zh: '包括简体中文、繁体中文、英语、日语、韩语、俄语、越南语、泰语等。',
          en: 'Including English, Chinese, Japanese, Korean, Russian, Vietnamese, Thai, and more.',
        },
      },
    ],
  },
]

export const featuresPage = {
  title: { zh: '全部功能', en: 'All features' },
  lead: {
    zh: '从下载、启动、签到，到抽卡记录、录屏和性能监控，按用途分组列在这里。',
    en: 'Downloads, launching, check-in, gacha history, recording, performance monitoring, and the rest, grouped by what they are for.',
  },
}
