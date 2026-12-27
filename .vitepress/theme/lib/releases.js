import { computed, onMounted, ref } from 'vue'
import { useT } from './i18n'
import { data as builtin } from './releases.data.js'

const REPO = 'TurmoilZoom/Moonward'
const CHANNEL_KEY = 'moonward-download-channel'

/** 下载线路，两边是同一份文件。没选过时，中文页默认 CNB（国内更快），英文页默认 GitHub。 */
export const channels = [
  { id: 'cnb', name: 'CNB', hint: { zh: '国内线路', en: 'Mainland China' } },
  { id: 'github', name: 'GitHub', hint: { zh: '国际线路', en: 'International' } },
]

/** @param {'cnb' | 'github'} channel @param {string} tag @param {string} file */
export function downloadUrl(channel, tag, file) {
  const path = `${encodeURIComponent(tag)}/${encodeURIComponent(file)}`
  return channel === 'github'
    ? `https://github.com/${REPO}/releases/download/${path}`
    : `https://cnb.cool/${REPO}/-/releases/download/${path}`
}

export function releasePageUrl(tag) {
  return `https://github.com/${REPO}/releases/tag/${encodeURIComponent(tag)}`
}

export function formatSize(bytes) {
  return `${Math.round(bytes / 1024 / 1024)} MB`
}

/** @param {string} iso @param {boolean} isEn */
export function formatDate(iso, isEn) {
  // 固定时区：构建机在 UTC，按本地时区算会让服务端与浏览器渲染出不同的日期
  const opts = { timeZone: 'Asia/Shanghai', year: 'numeric', month: isEn ? 'short' : 'long', day: 'numeric' }
  return new Intl.DateTimeFormat(isEn ? 'en-US' : 'zh-CN', opts).format(new Date(iso))
}

/* 以下状态全站共用：首页、下载页、更新日志页看到的是同一个线路与架构 */
const stable = ref(builtin.stable)
const preview = ref(builtin.preview)
/** 访客自己选过的线路；空串表示没选过 */
const chosen = ref('')
const arch = ref('x64')
let started = false

/** ARM 版 Windows 的 UA 仍写 x64，只有高熵提示能区分。 */
async function detectArch() {
  try {
    const hints = await navigator.userAgentData?.getHighEntropyValues?.(['architecture'])
    if (/arm/i.test(hints?.architecture || '')) arch.value = 'arm64'
  } catch {
    /* 取不到就按 x64 推荐 */
  }
}

/**
 * 网页构建之后又发了新的正式版时，用最新版替换构建时写入的那份。
 * 查询失败或超时都不影响页面：下载按钮一直可用。
 */
async function refreshStable() {
  try {
    const res = await fetch(`https://api.github.com/repos/${REPO}/releases/latest`, {
      headers: { Accept: 'application/vnd.github+json' },
      signal: AbortSignal.timeout(15000),
    })
    if (!res.ok) return
    const r = await res.json()
    if (!(Date.parse(r.published_at) > Date.parse(stable.value.publishedAt))) return
    const packages = stable.value.packages.map((p) => {
      const asset = r.assets.find((a) => a.name === p.name)
      return asset ? { ...p, size: asset.size } : null
    })
    // 附件还没传全（发布进行中）就先不换
    if (packages.some((p) => !p)) return
    stable.value = { tag: r.tag_name, publishedAt: r.published_at, packages, isNewer: true }
  } catch {
    /* 离线或被限流：沿用构建时的版本 */
  }
}

export function useReleases() {
  const { isEn } = useT()
  const channel = computed(() => chosen.value || (isEn.value ? 'github' : 'cnb'))

  onMounted(() => {
    if (started) return
    started = true
    try {
      const saved = localStorage.getItem(CHANNEL_KEY)
      if (channels.some((c) => c.id === saved)) chosen.value = saved
    } catch {
      /* 浏览器禁用了本地存储：用默认线路 */
    }
    detectArch()
    refreshStable()
  })

  return {
    stable,
    preview,
    channel,
    arch,
    setChannel(id) {
      chosen.value = id
      try {
        localStorage.setItem(CHANNEL_KEY, id)
      } catch {
        /* 存不下来只影响下次打开 */
      }
    },
    /** 首页大按钮：当前架构的安装包。 */
    recommended: computed(() => {
      const pkg = stable.value.packages.find((p) => p.arch === arch.value && p.kind === 'setup')
      return { ...pkg, url: downloadUrl(channel.value, stable.value.tag, pkg.name) }
    }),
  }
}
