import { pageToSlug } from './theme/content/docs.js'

/** 按 GitHub 的规则生成标题锚点：wiki 正文里的目录链接都是照 GitHub 写的。 */
function slugify(text) {
  return String(text)
    .trim()
    .toLowerCase()
    .replace(/[^\p{L}\p{N}\s_-]/gu, '')
    .replace(/\s/g, '-')
}

/**
 * wiki 文档互链写的是页面名（`API-REVERSE`）或 wiki 完整地址，换成站内路径。
 * @param {string} href
 * @returns {string}
 */
function rewriteWikiLink(href) {
  const m = /^(?:https:\/\/github\.com\/TurmoilZoom\/Moonward\/wiki\/|\.\/)?([A-Za-z0-9-]+)(#.*)?$/.exec(href)
  const slug = m && pageToSlug[m[1]]
  if (!slug) return href
  // wiki 里的锚点可能是百分号编码过的中文，这里先还原再交给 VitePress
  return `/docs/${slug}${m[2] ? decodeURIComponent(m[2]) : ''}`
}

/** 遍历行内 token，在 VitePress 检查死链之前改写链接。 */
function wikiLinks(md) {
  md.core.ruler.push('moonward-wiki-links', (state) => {
    for (const token of state.tokens) {
      for (const child of token.children || []) {
        if (child.type !== 'link_open') continue
        const href = child.attrGet('href')
        if (href) child.attrSet('href', rewriteWikiLink(href))
      }
    }
  })
}

/**
 * 全站共用的 Markdown 选项。VitePress 整个进程只建一个渲染器，谁先建就用谁的参数，
 * 所以 config.mjs 和 changelog/[tag].paths.js 必须传同一份，否则文档链接改写会失效。
 */
export const markdown = {
  anchor: { slugify },
  image: { lazyLoading: true },
  config: wikiLinks,
  // wiki 正文里用到、但 Shiki 不认识的语言名
  languageAlias: { xaml: 'xml', 'bat:disable-run': 'bat' },
}
