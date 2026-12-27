import { docs } from '../../../.vitepress/theme/content/docs.js'

/** 文档正文只有中文。从中文文档切到英文时落在这里：给出英文摘要和中文正文的链接。 */
export default {
  paths: () => docs.map((d) => ({ params: { slug: d.slug } })),
}
