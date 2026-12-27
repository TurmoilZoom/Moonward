<script setup>
import { withBase } from 'vitepress'
import { docCategories, docs, readingMinutes } from '../content/docs'
import { useT } from '../lib/i18n'

/** 文档首页。中文界面放在带侧栏的文档布局里，英文界面是独立整页。 */
const { t } = useT()
const groups = docCategories.map((c) => ({ ...c, items: docs.filter((d) => d.category === c.id) }))
</script>

<template>
  <div class="docs-index">
    <section v-for="g in groups" :key="g.id">
      <h2>{{ t(g.name) }}</h2>
      <p class="desc">{{ t(g.desc) }}</p>
      <a v-for="d in g.items" :key="d.slug" :href="withBase(`/docs/${d.slug}`)">
        <strong>{{ t(d.title) }}</strong>
        <span>{{ t(d.summary) }}</span>
        <small>{{ t({ zh: `约 ${readingMinutes(d.chars)} 分钟，更新于 ${d.updated}`, en: `${readingMinutes(d.chars)} min, updated ${d.updated}` }) }}</small>
      </a>
    </section>
  </div>
</template>

<style scoped>
.docs-index {
  margin-top: 36px;
}
section + section {
  margin-top: 52px;
}
h2 {
  margin: 0;
  padding: 0;
  border: 0;
  font-size: 23px;
  font-weight: 700;
}
.desc {
  margin: 4px 0 12px;
  color: var(--mw-ink-2);
}
a {
  display: block;
  padding: 18px 0;
  border-top: 1px solid var(--mw-line);
  text-decoration: none !important;
  font-weight: 400 !important;
}
strong {
  display: block;
  font-size: 18px;
  font-weight: 600;
  color: var(--vp-c-brand-1);
}
a:hover strong {
  text-decoration: underline;
  text-underline-offset: 4px;
}
span {
  display: block;
  margin-top: 4px;
  max-width: 44em;
  line-height: 1.75;
  color: var(--mw-ink);
}
small {
  display: block;
  margin-top: 6px;
  font-size: 13px;
  color: var(--mw-ink-2);
}
</style>
