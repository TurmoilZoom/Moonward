import { readFileSync } from 'node:fs'
import { createMarkdownRenderer } from 'vitepress'
import { markdown } from './markdown.mjs'

/**
 * 供 pages/changelog 与 pages/en/changelog 的 [tag].paths.js 使用：每个版本生成一页。
 * 说明在这里渲染成 HTML，不经过 Vue 模板，正文里出现尖括号也不会出错。
 * 说明里的配图在 scripts/fetch-releases.mjs 里已经去掉。
 */
export async function releasePaths() {
  const list = JSON.parse(readFileSync(new URL('../data/releases.json', import.meta.url), 'utf8'))
  const md = await createMarkdownRenderer(process.cwd(), markdown, '/Moonward/')
  return list.map((r, i) => ({
    params: {
      tag: r.tag,
      publishedAt: r.publishedAt,
      prerelease: r.prerelease,
      packages: r.packages,
      newer: list[i - 1]?.tag || '',
      older: list[i + 1]?.tag || '',
      html: r.body ? md.render(r.body) : '',
    },
  }))
}
