import { readFileSync } from 'node:fs'

const FILE = new URL('../../../data/releases.json', import.meta.url)

/** 取到第一个冒号、句号或分号为止；括号和引号里的不算，免得留下半个括号。 */
function firstClause(line) {
  let depth = 0
  for (let i = 0; i < line.length; i++) {
    if ('（(「“'.includes(line[i])) depth++
    else if ('）)」”'.includes(line[i])) depth--
    else if (depth <= 0 && '：。；'.includes(line[i])) return line.slice(0, i).trim()
  }
  return line.trim()
}

/**
 * 从发布说明的「新功能」里摘出每条开头的短语，给更新日志列表当摘要。
 * @param {string} body
 * @returns {string[]}
 */
function highlights(body) {
  const section = /(?:^|\n)#{2,4}\s*(?:✨\s*)?新功能[^\n]*\n([\s\S]*?)(?=\n#{2,4}\s|$)/.exec(body)?.[1] || body
  return section
    .split('\n')
    .map((l) => /^\s*[-*]\s+(.+)$/.exec(l)?.[1])
    .filter(Boolean)
    .map((l) => l.replace(/\*\*|`/g, '').replace(/\[([^\]]+)\]\([^)]*\)/g, '$1'))
    .map(firstClause)
    .slice(0, 4)
}

export default {
  watch: ['../../../data/releases.json'],
  load() {
    const all = JSON.parse(readFileSync(FILE, 'utf8'))
    const pick = ({ tag, publishedAt, packages }) => ({ tag, publishedAt, packages })
    const stable = all.find((r) => !r.prerelease && r.packages.length)
    const newest = all.find((r) => r.packages.length)
    return {
      stable: pick(stable),
      // 预览版只有比正式版新时才值得推荐
      preview: newest.prerelease ? pick(newest) : null,
      list: all.map((r) => ({
        tag: r.tag,
        publishedAt: r.publishedAt,
        prerelease: r.prerelease,
        highlights: highlights(r.body),
      })),
    }
  },
}
