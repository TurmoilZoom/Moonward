<script setup>
import { computed, ref } from 'vue'
import { useT } from '../lib/i18n'
import { data } from '../lib/releases.data.js'
import { formatDate } from '../lib/releases'
import PageHead from './PageHead.vue'

const { t, to, isEn } = useT()
const withPreview = ref(false)

/**
 * 按版本号的前两段（年.月）分组。版本号的月份可能比发布日期晚，
 * 按日期分会出现「11 月」下面列着 2026.12.1。默认只列正式版。
 */
const groups = computed(() => {
  const out = []
  for (const r of data.list) {
    if (r.prerelease && !withPreview.value) continue
    const key = r.tag.split('.').slice(0, 2).join('.')
    let g = out.at(-1)
    if (g?.key !== key) {
      g = { key, items: [] }
      out.push(g)
    }
    g.items.push(r)
  }
  return out
})
</script>

<template>
  <div>
    <PageHead
      :title="t({ zh: '更新日志', en: 'Changelog' })"
      :lead="t({ zh: '点开版本查看完整说明，也可以下载对应的安装包。', en: 'Open a version for full notes and its downloads. Notes are written in Chinese.' })"
    >
      <label>
        <input v-model="withPreview" type="checkbox" />
        {{ t({ zh: '同时显示预览版', en: 'Show preview versions' }) }}
      </label>
    </PageHead>
    <div class="wrap body">
      <section v-for="g in groups" :key="g.key">
        <h2 class="num">{{ g.key }}</h2>
        <ol>
          <li v-for="r in g.items" :key="r.tag">
            <a :href="to(`/changelog/${r.tag}`)">
              <span class="ver">
                <span class="num">{{ r.tag }}</span>
                <span v-if="r.prerelease" class="tag">{{ t({ zh: '预览版', en: 'Preview' }) }}</span>
                <time :datetime="r.publishedAt">{{ formatDate(r.publishedAt, isEn) }}</time>
              </span>
              <span class="points" lang="zh-CN">
                <span v-for="h in r.highlights" :key="h">{{ h }}</span>
                <span v-if="!r.highlights.length" class="none">{{ t({ zh: '没有填写说明', en: 'No notes' }) }}</span>
              </span>
            </a>
          </li>
        </ol>
      </section>
    </div>
  </div>
</template>

<style scoped>
label {
  display: inline-flex;
  align-items: center;
  gap: 9px;
  margin-top: 22px;
  min-height: 32px;
  font-size: 15px;
  cursor: pointer;
}
input {
  width: 18px;
  height: 18px;
  accent-color: var(--vp-c-brand-1);
}
.body {
  padding: 24px 0 112px;
}
section {
  display: grid;
  grid-template-columns: 180px minmax(0, 1fr);
  gap: 24px 72px;
  padding-top: 32px;
}
h2 {
  position: sticky;
  top: calc(var(--vp-nav-height) + 24px);
  align-self: start;
  margin: 0;
  padding-top: 20px;
  font-size: 24px;
  font-weight: 500;
}
ol {
  margin: 0;
  padding: 0;
  list-style: none;
}
li + li {
  border-top: 1px solid var(--mw-line);
}
a {
  display: grid;
  grid-template-columns: 210px minmax(0, 1fr);
  gap: 8px 28px;
  margin-inline: -18px;
  padding: 18px;
  border-radius: 8px;
}
a:hover {
  background: var(--mw-sunken);
}
.ver .num {
  font-size: 22px;
  margin-right: 8px;
}
time {
  display: block;
  margin-top: 4px;
  font-size: 13.5px;
  color: var(--mw-ink-2);
}
.points {
  display: grid;
  gap: 4px;
  align-content: start;
  padding-top: 5px;
  font-size: 15px;
  line-height: 1.65;
}
.points span {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.none {
  color: var(--mw-ink-2);
}
@media (max-width: 860px) {
  section { grid-template-columns: minmax(0, 1fr); gap: 4px; }
  h2 { position: static; }
  a { grid-template-columns: minmax(0, 1fr); }
}
</style>
