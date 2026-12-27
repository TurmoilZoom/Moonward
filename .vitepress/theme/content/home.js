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

/** 链接生成器的选项；game_biz 与 docs/UrlProtocol.md 一致。 */
export const linkGames = [
  { id: 'hk4e', name: { zh: '原神', en: 'Genshin Impact' }, servers: ['cn', 'global', 'bilibili'] },
  { id: 'hkrpg', name: { zh: '崩坏：星穹铁道', en: 'Honkai: Star Rail' }, servers: ['cn', 'global', 'bilibili'] },
  { id: 'nap', name: { zh: '绝区零', en: 'Zenless Zone Zero' }, servers: ['cn', 'global', 'bilibili'] },
  { id: 'bh3', name: { zh: '崩坏3', en: 'Honkai Impact 3rd' }, servers: ['cn', 'global'] },
]

export const linkServers = {
  cn: { zh: '国服', en: 'China' },
  global: { zh: '国际服', en: 'Global' },
  bilibili: { zh: 'B 服', en: 'Bilibili' },
}

export const linkProfiles = [
  { id: '', name: { zh: '跟随软件设置', en: 'Follow app setting' } },
  { id: 'none', name: { zh: '不使用配置', en: 'No setup' } },
  { id: 'config1', name: { zh: '配置文件 1', en: 'Setup 1' } },
  { id: 'config2', name: { zh: '配置文件 2', en: 'Setup 2' } },
]

/** 首页的功能卡片。每张一句话，配一个醒目的元素；里面的数字都是示例。 */
export const cards = {
  title: { zh: '它能帮你做这些', en: 'What it takes care of' },
  setups: {
    title: { zh: '每套配置都是\u200b一个桌面图标', en: 'Every setup gets its own icon' },
    desc: {
      zh: '账号、启动参数和启动程序存成一套，双击图标就按这一套进游戏。',
      en: 'Save the account, launch options, and launcher as one setup, then double-click its icon to play with it.',
    },
    icons: [
      { game: 'hk4e', name: { zh: '大号', en: 'Main' } },
      { game: 'hk4e', name: { zh: '小号', en: 'Alt' } },
      { game: 'hkrpg', name: { zh: '国际服', en: 'Global' } },
      { game: 'nap', name: { zh: 'DX12', en: 'DX12' } },
    ],
  },
  lan: {
    game: 'hkrpg',
    from: { zh: '另一台电脑', en: 'Other PC' },
    to: { zh: '这台电脑', en: 'This PC' },
    title: { zh: '另一台电脑有，\u200b就不用再下载', en: 'Download once, play on both PCs' },
    desc: {
      zh: '点一下局域网里的那台电脑就能连接，把游戏传过来。中途断开，接上后继续传。',
      en: 'Click the other PC on your network to connect, then copy the game over. If the connection drops, it resumes.',
    },
  },
  gacha: {
    pulled: 62,
    pity: 90,
    unit: { zh: '抽，距离上一个五星', en: 'pulls since the last 5-star' },
    title: { zh: '离保底还有多远，\u200b一眼看到', en: 'See how close pity is' },
    desc: {
      zh: '每个卡池的平均抽数和不歪概率也有统计，还能导出一张分享图。',
      en: 'Each pool also shows average pulls and 50/50 win rate, and exports as an image to share.',
    },
  },
  performance: {
    fps: 117,
    low: 84,
    temperature: 68,
    title: { zh: '帧率和温度，\u200b显示在游戏画面上', en: 'Frame rate and temperature, in game' },
    desc: {
      zh: '显卡、处理器和内存的状态也能一起显示，不会出现在截图和录像里。',
      en: 'GPU, CPU, and memory readings can join them. None of it appears in screenshots or recordings.',
    },
  },
  background: {
    title: { zh: '背景换成\u200b自己的图片或视频', en: 'Your own image or video behind it' },
    desc: {
      zh: '绝区零还可以用好感壁纸和满影画，每次随机换一张。',
      en: 'For Zenless, Trust wallpapers and Mindscape art can shuffle too.',
    },
    /** 点一下就换上的几种天色，颜色在 FeatureCards.vue */
    skies: [
      { id: 'dawn', name: { zh: '清晨', en: 'Dawn' } },
      { id: 'day', name: { zh: '白天', en: 'Day' } },
      { id: 'dusk', name: { zh: '黄昏', en: 'Dusk' } },
      { id: 'night', name: { zh: '夜晚', en: 'Night' } },
    ],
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
    zh: '不用切回 Moonward\u00a0窗口，每个快捷键都可以改。',
    en: 'No need to switch back to Moonward, and every shortcut can be rebound.',
  },
  items: [
    {
      key: 'D',
      title: { zh: '截图', en: 'Screenshot' },
      desc: { zh: '保存当前画面，在图库里按日期查看。', en: 'Saves the frame; browse shots by date.' },
    },
    {
      key: 'G',
      title: { zh: '更新抽卡记录', en: 'Update gacha history' },
      desc: {
        zh: '打开游戏内的抽卡记录页再按，结果显示在屏幕右侧。',
        en: 'Open the in-game history page, press it, and the result appears at the right edge.',
      },
    },
    {
      key: 'V',
      title: { zh: '录屏', en: 'Record' },
      desc: { zh: '只录游戏窗口，再按一次停止。', en: 'Records only the game window. Press again to stop.' },
    },
    {
      key: 'B',
      title: { zh: '即时回放', en: 'Instant replay' },
      desc: { zh: '把刚才的 15 秒到 5 分钟存成录像。', en: 'Saves the last 15 seconds to 5 minutes.' },
    },
    {
      key: 'P',
      title: { zh: '性能监控', en: 'Performance overlay' },
      desc: {
        zh: '在画面上显示帧率，以及显卡、处理器和内存的状态。',
        en: 'Shows the frame rate plus GPU, CPU, and memory readings on screen.',
      },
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
