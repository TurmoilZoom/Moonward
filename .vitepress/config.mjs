import { fileURLToPath } from 'node:url'
import { defineConfig } from 'vitepress'
import { markdown } from './markdown.mjs'
import { docCategories, docs } from './theme/content/docs.js'
import { featureGroups } from './theme/content/features.js'

const BASE = '/Moonward/'
const ORIGIN = 'https://turmoilzoom.github.io'
const SITE = ORIGIN + BASE

/**
 * 旧官网用 hash 路由（#/docs/<slug>/<锚点>、#install、#screens/<id>）。
 * 在首屏渲染前跳到新地址，别处贴出去的旧链接不会失效。
 */
const legacyRedirect = `(function(){
  var b=${JSON.stringify(BASE)};
  function go(){
  var h=location.hash;
  if(location.pathname!==b)return;
  var d=/^#\\/docs(?:\\/([^\\/]+))?(?:\\/(.+))?$/.exec(h);
  if(d)return location.replace(b+'docs/'+(d[1]||'')+(d[2]?'#'+d[2]:''));
  if(h==='#install')return location.replace(b+'download');
  if(/^#(screens|features|advanced|flow|checkin)/.test(h))location.replace(b+'features');
  }
  go();addEventListener('hashchange',go);
})()`

/** 中文没有空格，默认分词会把整句当一个词；用浏览器自带的分词器切开才搜得到。 */
function tokenize(text) {
  const parts = text.toLowerCase().split(/[\s\p{P}\p{S}]+/u).filter(Boolean)
  if (typeof Intl === 'undefined' || !Intl.Segmenter) return parts
  const seg = new Intl.Segmenter('zh', { granularity: 'word' })
  return parts.flatMap((p) =>
    /\p{Script=Han}/u.test(p) ? [...seg.segment(p)].map((s) => s.segment) : [p],
  )
}

/** 功能页由组件渲染，搜索读不到；按同一份数据拼成 Markdown 交给索引，锚点与页面上的 id 一致。 */
function featuresMarkdown(lang) {
  const title = { zh: '功能', en: 'Features' }[lang]
  const items = featureGroups.flatMap((g) => g.items)
  return [`# ${title}`, ...items.map((f) => `## ${f.name[lang]} {#${f.id}}\n\n${f.desc[lang]}`)].join('\n\n')
}

/** 文档侧栏：分组与顺序跟 content/docs.js 走。 */
const docsSidebar = docCategories.map((cat) => ({
  text: cat.name.zh,
  items: docs
    .filter((d) => d.category === cat.id)
    .map((d) => ({ text: d.title.zh, link: `/docs/${d.slug}` })),
}))

const searchZh = {
  translations: {
    button: { buttonText: '搜索', buttonAriaLabel: '搜索' },
    modal: {
      displayDetails: '显示详细列表',
      resetButtonTitle: '清除',
      backButtonTitle: '关闭',
      noResultsText: '没有找到',
      footer: { selectText: '打开', navigateText: '切换', closeText: '关闭' },
    },
  },
}

export default defineConfig({
  srcDir: 'pages',
  base: BASE,
  title: 'Moonward',
  cleanUrls: true,
  lastUpdated: false,
  sitemap: {
    hostname: SITE,
    transformItems: (items) => items.filter((i) => !/^en\/(docs|changelog)\/.+/.test(i.url)),
  },
  // 从别的目录启动开发服时，Vite 默认不允许读本目录的 node_modules（字体会 403）
  vite: { server: { fs: { allow: [fileURLToPath(new URL('..', import.meta.url))] } } },

  head: [
    ['link', { rel: 'icon', href: `${BASE}favicon.ico` }],
    ['meta', { name: 'theme-color', content: '#dcebf1', media: '(prefers-color-scheme: light)' }],
    ['meta', { name: 'theme-color', content: '#0b1428', media: '(prefers-color-scheme: dark)' }],
    ['script', {}, legacyRedirect],
  ],

  markdown,

  /** 文档的标题、摘要统一写在 content/docs.js，正文由同步脚本原样写入，不带 frontmatter。 */
  transformPageData(pageData) {
    const isEn = pageData.relativePath.startsWith('en/')
    const { tag, slug } = pageData.params || {}
    if (tag) {
      pageData.title = isEn ? `${tag} release notes` : `${tag} 更新日志`
      pageData.description = isEn
        ? `What changed in Moonward ${tag}, with downloads.`
        : `Moonward ${tag} 的更新内容与安装包下载。`
      return
    }
    if (slug) {
      const doc = docs.find((d) => d.slug === slug)
      pageData.title = doc.title.en
      pageData.description = doc.summary.en
      return
    }
    const doc = docs.find((d) => pageData.relativePath === `docs/${d.slug}.md`)
    if (!doc) return
    pageData.title = doc.title.zh
    pageData.description = doc.summary.zh
    pageData.frontmatter.docSlug = doc.slug
  },

  transformHead({ pageData, title, description }) {
    const path = pageData.relativePath.replace(/(^|\/)index\.md$/, '$1').replace(/\.md$/, '')
    const isEn = path.startsWith('en/')
    const bare = isEn ? path.slice(3) : path
    // 单个版本的说明和文档正文只有中文，英文页是同一内容的外壳，规范地址指回中文页
    const zhOnly = /^(docs|changelog)\/.+/.test(bare)
    const url = SITE + (zhOnly ? bare : path)
    const head = [
      ['link', { rel: 'canonical', href: url }],
      ['meta', { property: 'og:type', content: 'website' }],
      ['meta', { property: 'og:site_name', content: 'Moonward' }],
      ['meta', { property: 'og:title', content: title }],
      ['meta', { property: 'og:description', content: description }],
      ['meta', { property: 'og:url', content: url }],
      ['meta', { property: 'og:image', content: `${SITE}og-image.png` }],
      ['meta', { property: 'og:locale', content: isEn ? 'en_US' : 'zh_CN' }],
      ['meta', { name: 'twitter:card', content: 'summary_large_image' }],
    ]
    if (!zhOnly) {
      head.push(['link', { rel: 'alternate', hreflang: 'zh-CN', href: SITE + bare }])
      head.push(['link', { rel: 'alternate', hreflang: 'en', href: `${SITE}en/${bare}` }])
    }
    if (bare === '') {
      head.push([
        'script',
        { type: 'application/ld+json' },
        JSON.stringify({
          '@context': 'https://schema.org',
          '@type': 'SoftwareApplication',
          name: 'Moonward',
          operatingSystem: 'Windows 10, Windows 11',
          applicationCategory: 'UtilitiesApplication',
          url: SITE,
          downloadUrl: `${SITE}download`,
          isAccessibleForFree: true,
          license: 'https://github.com/TurmoilZoom/Moonward/blob/rebase/develop/LICENSE',
          offers: { '@type': 'Offer', price: '0', priceCurrency: 'USD' },
        }),
      ])
    }
    return head
  },

  themeConfig: {
    logo: { src: '/logo.png', alt: '' },
    socialLinks: [{ icon: 'github', link: 'https://github.com/TurmoilZoom/Moonward' }],
    search: {
      provider: 'local',
      options: {
        miniSearch: { options: { tokenize } },
        locales: { root: searchZh },
        // 更新日志有几十篇，全文收进索引会盖过文档，所以只搜文档与功能页
        _render(src, env, md) {
          if (/(^|\/)changelog\//.test(env.relativePath)) return ''
          if (/(^|\/)features\.md$/.test(env.relativePath)) {
            return md.render(featuresMarkdown(env.relativePath.startsWith('en/') ? 'en' : 'zh'), env)
          }
          return md.render(src, env)
        },
      },
    },
  },

  locales: {
    root: {
      label: '简体中文',
      lang: 'zh-CN',
      description: '米哈游 PC 游戏的开源启动器：多套启动配置、自动签到、抽卡记录、截图与录屏。',
      themeConfig: {
        nav: [
          { text: '功能', link: '/features' },
          { text: '下载', link: '/download' },
          { text: '更新日志', link: '/changelog/', activeMatch: '^/changelog/' },
          { text: '文档', link: '/docs/', activeMatch: '^/docs/' },
        ],
        sidebar: { '/docs/': docsSidebar },
        outline: { level: [2, 3], label: '本页目录' },
        docFooter: { prev: '上一篇', next: '下一篇' },
        darkModeSwitchLabel: '外观',
        lightModeSwitchTitle: '切换到浅色',
        darkModeSwitchTitle: '切换到深色',
        sidebarMenuLabel: '文档目录',
        returnToTopLabel: '回到顶部',
        langMenuLabel: '切换语言',
        skipToContentLabel: '跳到正文',
        notFound: {
          title: '没有这个页面',
          quote: '地址可能写错了，或者页面已经换了位置。可以从首页或顶栏的搜索重新找。',
          linkLabel: '回到首页',
          linkText: '回到首页',
        },
      },
    },
    en: {
      label: 'English',
      lang: 'en-US',
      description:
        'Open-source launcher for miHoYo PC games: launch profiles, auto check-in, gacha history, screenshots and recording.',
      themeConfig: {
        nav: [
          { text: 'Features', link: '/en/features' },
          { text: 'Download', link: '/en/download' },
          { text: 'Changelog', link: '/en/changelog/', activeMatch: '^/en/changelog/' },
          { text: 'Docs', link: '/en/docs/', activeMatch: '^/en/docs/' },
        ],
        notFound: {
          title: 'Page not found',
          quote: 'The address may be wrong, or the page has moved. Start from the home page or use search.',
          linkLabel: 'Go to home page',
          linkText: 'Go to home page',
        },
      },
    },
  },
})
