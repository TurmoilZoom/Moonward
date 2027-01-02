/**
 * 首页文案。中英写在一起，改一处时顺手对照另一处。
 * 标题只在标点和 \u200b 处换行，较长的中文标题要在词与词之间放一个 \u200b。
 */

export const hero = {
  title: { zh: '把米哈游的游戏，放进一个启动器', en: 'Your miHoYo games, one launcher' },
  lead: {
    zh: 'Moonward 管下载、启动、签到和抽卡记录。双击桌面图标，就按存好的配置直接进游戏。',
    en: 'Moonward handles downloads, launching, check-in, and gacha history. Double-click a desktop icon and the game starts with the setup you saved.',
  },
  /** 往下滚时排在满月周围，按从左到右的顺序 */
  games: [
    { id: 'hk4e', name: { zh: '原神', en: 'Genshin Impact' } },
    { id: 'hkrpg', name: { zh: '崩坏：星穹铁道', en: 'Honkai: Star Rail' } },
    { id: 'nap', name: { zh: '绝区零', en: 'Zenless Zone Zero' } },
    { id: 'bh3', name: { zh: '崩坏3', en: 'Honkai Impact 3rd' } },
    { id: 'hyg', name: { zh: '星布谷地', en: 'Petit Planet' } },
    { id: '', name: { zh: '添加其他游戏', en: 'Add your own' } },
  ],
}

/** 启动链接卡片。game_biz 与 docs/UrlProtocol.md 一致。 */
export const linkGames = [
  { id: 'nap', name: { zh: '绝区零', en: 'Zenless' }, servers: ['cn', 'global', 'bilibili'] },
  { id: 'hkrpg', name: { zh: '星穹铁道', en: 'Star Rail' }, servers: ['cn', 'global', 'bilibili'] },
  { id: 'hk4e', name: { zh: '原神', en: 'Genshin' }, servers: ['cn', 'global', 'bilibili'] },
  { id: 'bh3', name: { zh: '崩坏3', en: 'Honkai 3rd' }, servers: ['cn', 'global'] },
]

export const linkServers = {
  cn: { zh: '国服', en: 'China' },
  global: { zh: '国际服', en: 'Global' },
  bilibili: { zh: 'B 服', en: 'Bilibili' },
}

export const linkProfiles = [
  { id: 'config1', name: { zh: '配置文件 1', en: 'Setup 1' } },
  { id: 'config2', name: { zh: '配置文件 2', en: 'Setup 2' } },
  { id: 'none', name: { zh: '不使用配置', en: 'No setup' } },
]

export const link = {
  title: { zh: '拼一条启动链接', en: 'Build a launch link' },
  desc: {
    zh: '划线的部分点一下就换。先在 Moonward\u00a0设置里打开「URL\u00a0协\u2060议」，链接才会生效。',
    en: 'Click an underlined part to change it. Links work once “URL protocol” is turned on in Moonward.',
  },
  fields: {
    game: { zh: '游戏', en: 'Game' },
    server: { zh: '区服', en: 'Server' },
    profile: { zh: '启动配置', en: 'Setup' },
  },
  /** 读给屏幕阅读器的按钮名称 */
  change: (field, value) => ({ zh: `${field}：${value}，换一个`, en: `${field}: ${value}. Change` }),
  open: { zh: '打开', en: 'Open' },
  copy: { zh: '复制链接', en: 'Copy link' },
  copied: { zh: '已复制', en: 'Copied' },
}

/** 首页的功能卡片。每张只有标题、一两句话和一个画面；里面的数字都是示例。 */
export const cards = {
  title: { zh: '它能帮你做这些', en: 'What it takes care of' },
  setups: {
    title: { zh: '每套配置都是\u200b一个桌面图标', en: 'Every setup gets its own icon' },
    desc: {
      zh: '账号、启动参数和启动程序存成一套，双击就按这套进游戏。',
      en: 'Save the account, launch options, and launcher as one setup, then double-click its icon to play.',
    },
    /** 每套存的三样：账号、启动参数、启动程序 */
    icons: [
      {
        game: 'hk4e',
        name: { zh: '大号', en: 'Main' },
        account: { zh: '大号', en: 'Main' },
        args: { zh: '全屏', en: 'Fullscreen' },
        program: { zh: '游戏本体', en: 'The game' },
      },
      {
        game: 'hkrpg',
        name: { zh: '国际服', en: 'Global' },
        account: { zh: '国际服', en: 'Global' },
        args: { zh: '无边框', en: 'Borderless' },
        program: { zh: '游戏本体', en: 'The game' },
      },
      {
        game: 'nap',
        name: { zh: 'DX12', en: 'DX12' },
        account: { zh: '大号', en: 'Main' },
        args: { zh: 'DX12', en: 'DX12' },
        program: { zh: '游戏本体', en: 'The game' },
      },
      {
        game: 'hk4e',
        name: { zh: '小号', en: 'Alt' },
        account: { zh: '小号', en: 'Alt' },
        args: { zh: '窗口化', en: 'Windowed' },
        program: { zh: '自选程序', en: 'Your tool' },
      },
    ],
  },
  lan: {
    /** 和旁边启动配置里的图标错开 */
    game: 'bh3',
    from: { zh: '另一台电脑', en: 'Other PC' },
    to: { zh: '这台电脑', en: 'This PC' },
    title: { zh: '另一台电脑有，\u200b就不用再下载', en: 'Download once, play on both PCs' },
    desc: {
      zh: '点一下局域网里的那台电脑，把游戏传过来。断开了接着传。',
      en: 'Click the other PC on your network and copy the game over. It resumes if the connection drops.',
    },
  },
  gacha: {
    /** 一开始的示例：已抽次数、下一个五星在第几抽（之后随机） */
    pulled: 72,
    first: 78,
    pull: { zh: '试试手气', en: 'Pull 10' },
    left: (n) => ({ zh: `最多再 ${n} 抽`, en: `${n} to pity` }),
    hit: { zh: '抽出了五星', en: '5-star' },
    title: { zh: '离保底还有多远，\u200b一眼看到', en: 'See how close pity is' },
    desc: {
      zh: '抽得越多，月亮越圆，满月就是 90 抽保底。',
      en: 'The moon fills as you pull. Full means pity at 90.',
    },
  },
  performance: {
    /** 帧率曲线由 PerformanceCard.vue 算出来 */
    temperature: 68,
    title: { zh: '帧率和温度，\u200b显示在游戏画面上', en: 'Frame rate and temperature, in game' },
    desc: {
      zh: '处理器和内存的状态也能一起显示，不会出现在截图和录像里。',
      en: 'CPU and memory readings can join them. None of it appears in screenshots or recordings.',
    },
  },
  share: {
    /** 两个区服分开装和共用文件时的总大小，GB */
    apart: 204,
    shared: 103,
    servers: [{ zh: '国服', en: 'China' }, { zh: '国际服', en: 'Global' }],
    total: { zh: '两个区服合计', en: 'for both servers' },
    saved: (gb) => ({ zh: `省下 ${gb} GB`, en: `${gb} GB saved` }),
    join: { zh: '共用文件', en: 'Share files' },
    split: { zh: '分开存放', en: 'Keep separate' },
    title: { zh: '多装一个区服，\u200b几乎不占空间', en: 'A second server, almost no extra space' },
    desc: {
      zh: '同一个游戏装在同一个磁盘，两个区服就能共用文件。已经分开装的也能合并。',
      en: 'Two servers of one game on the same drive can share files. Separate installs can be merged too.',
    },
  },
}

/** 托盘时间线。时间都是 UTC+8，实际执行会在整点后随机错开 3～8 分钟。 */
export const tray = {
  title: { zh: '在托盘里自动完成日常', en: 'Dailies done from the tray' },
  lead: {
    zh: '让 Moonward 留在托盘，或者随 Windows 启动。到点它会自己做，不用打开窗口。',
    en: 'Leave Moonward in the tray, or let it start with Windows. It does these on time without opening a window.',
  },
  note: {
    zh: '时间为北京时间，会随机推迟 3～8 分钟。自动签到和领取时长需要先打开开关。',
    en: 'Times are UTC+8, with a random delay of 3–8 minutes. Auto check-in and free-time claiming are opt-in.',
  },
  events: [
    {
      hour: 0,
      time: '00:00',
      title: { zh: '签到', en: 'Check-in' },
      desc: {
        zh: '所有打开了开关的游戏和账号依次签到，国服和国际服都支持。',
        en: 'Every game and account you switched on is checked in, on both CN and global servers.',
      },
    },
    {
      hour: 4,
      time: '04:00',
      title: { zh: '领云游戏时长', en: 'Cloud gaming time' },
      desc: {
        zh: '云·原神和云·绝区零（国服）每天 15 分钟的免费时长，刷新后自动领取。',
        en: 'The 15 free minutes a day for Cloud Genshin and Cloud Zenless (CN), claimed after reset.',
      },
    },
    {
      hour: null,
      time: { zh: '每小时', en: 'Hourly' },
      title: { zh: '检查更新', en: 'Update check' },
      desc: {
        zh: '新版本在后台下载，退出软件时安装。正在记录游戏时长就先不装。',
        en: 'New versions download in the background and install when you quit, never while play time is being recorded.',
      },
    },
  ],
}

/** 默认快捷键 */
export const keys = {
  title: { zh: '在游戏里直接按', en: 'Press it in game' },
  lead: {
    zh: '不用切回 Moonward\u00a0窗口，按键都可以改。即时回放要先在设置里打开。',
    en: 'No need to switch back to Moonward, and every shortcut can be rebound. Turn on instant replay in settings first.',
  },
  items: [
    {
      key: 'D',
      title: { zh: '截图', en: 'Screenshot' },
    },
    {
      key: 'G',
      title: { zh: '更新抽卡记录', en: 'Update gacha history' },
    },
    {
      key: 'V',
      title: { zh: '录屏', en: 'Record' },
    },
    {
      key: 'B',
      title: { zh: '即时回放', en: 'Instant replay' },
    },
  ],
}

export const more = {
  title: { zh: '还有这些', en: 'And the rest' },
  all: { zh: '查看全部功能', en: 'See all features' },
}

export const closing = {
  title: { zh: '开源免费，数据留在你的电脑上', en: 'Open source, free, and your data stays local' },
  lead: {
    zh: 'Moonward 以 MIT 许可证开源。账号、抽卡和游戏时长都保存在本机，软件不收集使用统计。要不要备份到自己的网盘，由你决定。',
    en: 'Moonward is released under the MIT license. Accounts, gacha history, and play time are stored on your PC, and the app collects no usage statistics. Backing up to your own cloud storage is up to you.',
  },
  source: { zh: '查看源码', en: 'View source' },
}
