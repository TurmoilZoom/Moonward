#!/usr/bin/env node
/**
 * 拉取 GitHub Releases，写成 data/releases.json，供构建时把版本信息和更新日志写进网页。
 *
 * - `npm run build` 会先跑本脚本；CI 里用 GITHUB_TOKEN 免限流。
 * - 拉取失败时沿用仓库里已有的 data/releases.json，不让网络问题挡住构建。
 */

import { existsSync, writeFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..')
const OUT = join(ROOT, 'data', 'releases.json')
const API = 'https://api.github.com/repos/TurmoilZoom/Moonward/releases?per_page=100'

/** 安装包文件名 → 架构与类型；其他附件（更新源、增量包）不上站。 */
function classify(name) {
  const m = /^Moonward-win-(x64|arm64)-(Setup\.exe|Portable\.zip)$/i.exec(name || '')
  if (!m) return null
  return { arch: m[1].toLowerCase(), kind: /setup/i.test(m[2]) ? 'setup' : 'portable' }
}

/** 去掉 release.yml 追加在末尾的「### 下载」徽章表：页面自己有按线路切换的下载按钮。 */
function stripDownloads(md) {
  return md.replace(/(?:^|\n)#{1,4}[ \t]+(?:下载|Downloads?)[ \t]*\n\s*<table\b[\s\S]*$/i, '')
}

/**
 * 去掉说明里的配图和录屏：那些是实机画面，会带出账号昵称和 UID，官网不显示。
 * 想看图可以从版本页点「在 GitHub 上查看」。
 */
function stripMedia(md) {
  return md
    .replace(/<img\b[^>]*>/gi, '')
    .replace(/!\[[^\]]*\]\([^)]*\)/g, '')
    .replace(/^[ \t]*(?:\[[^\]]*\]\()?https:\/\/github\.com\/user-attachments\/\S+[ \t]*$/gm, '')
    .replace(/<(p|div)\b[^>]*>\s*<\/\1>/gi, '')
    .replace(/\n{3,}/g, '\n\n')
}

async function main() {
  const headers = { Accept: 'application/vnd.github+json', 'User-Agent': 'moonward-website' }
  if (process.env.GITHUB_TOKEN) headers.Authorization = `Bearer ${process.env.GITHUB_TOKEN}`
  const res = await fetch(API, { headers, signal: AbortSignal.timeout(20000) })
  if (!res.ok) throw new Error(`GitHub API ${res.status}`)

  const releases = (await res.json())
    .filter((r) => !r.draft && r.tag_name)
    .map((r) => ({
      tag: r.tag_name,
      publishedAt: r.published_at,
      prerelease: Boolean(r.prerelease),
      packages: (r.assets || [])
        .map((a) => ({ name: a.name, size: a.size, ...classify(a.name) }))
        .filter((a) => a.arch),
      body: stripMedia(stripDownloads((r.body || '').replace(/\r\n/g, '\n'))).trim(),
    }))
    .sort((a, b) => Date.parse(b.publishedAt) - Date.parse(a.publishedAt))

  if (!releases.length) throw new Error('没有取到任何版本')
  writeFileSync(OUT, `${JSON.stringify(releases, null, 1)}\n`)
  console.log(`写入 data/releases.json（${releases.length} 个版本，最新 ${releases[0].tag}）`)
}

main().catch((e) => {
  if (!existsSync(OUT)) {
    console.error(`拉取版本失败，且没有可沿用的 data/releases.json：${e.message}`)
    process.exit(1)
  }
  console.warn(`拉取版本失败，沿用已有的 data/releases.json：${e.message}`)
})
