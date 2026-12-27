<script setup>
import { useT } from '../lib/i18n'
import { formatDate, useReleases } from '../lib/releases'
import ChannelSwitch from './ChannelSwitch.vue'
import PackageGrid from './PackageGrid.vue'
import PageHead from './PageHead.vue'

const { t, to, isEn } = useT()
const { stable, preview } = useReleases()

const requirements = [
  {
    name: { zh: '系统', en: 'OS' },
    value: { zh: 'Windows 10 1809 或更高版本', en: 'Windows 10 1809 or later' },
  },
  {
    name: { zh: '运行时', en: 'Runtime' },
    value: { zh: 'WebView2，Windows 11 已自带', en: 'WebView2, included with Windows 11' },
  },
  {
    name: { zh: '可选', en: 'Optional' },
    value: {
      zh: 'WebP 映像扩展；打开系统的「透明效果」和「动画效果」，界面会更好看',
      en: 'WebP Image Extension. The app looks best with Windows transparency and animation effects on',
    },
  },
]

/** 构建之后才发布的版本还没有生成站内页面，先指向 GitHub */
function notesHref(r) {
  return r.isNewer
    ? `https://github.com/TurmoilZoom/Moonward/releases/tag/${r.tag}`
    : to(`/changelog/${r.tag}`)
}
</script>

<template>
  <div>
    <PageHead
      :title="t({ zh: '下载 Moonward', en: 'Download Moonward' })"
      :lead="t({ zh: '已经装过的话不用重新下载，软件会自己更新。', en: 'Already installed? No need to download again; Moonward updates itself.' })"
    />
    <div class="wrap body">
      <section>
        <header class="row">
          <div>
            <h2>{{ t({ zh: '正式版', en: 'Stable' }) }} <span class="num">{{ stable.tag }}</span></h2>
            <p>
              {{ formatDate(stable.publishedAt, isEn) }}
              <a :href="notesHref(stable)">{{ t({ zh: '更新内容', en: 'Release notes' }) }}</a>
            </p>
          </div>
          <ChannelSwitch />
        </header>
        <PackageGrid :tag="stable.tag" :packages="stable.packages" />
      </section>

      <section v-if="preview" id="preview">
        <header class="row">
          <div>
            <h2>{{ t({ zh: '预览版', en: 'Preview' }) }} <span class="num">{{ preview.tag }}</span></h2>
            <p>
              {{ formatDate(preview.publishedAt, isEn) }}
              <a :href="notesHref(preview)">{{ t({ zh: '更新内容', en: 'Release notes' }) }}</a>
            </p>
            <p class="warn">
              {{
                t({
                  zh: '先用上新功能，但可能遇到没修完的问题。',
                  en: 'New features first, with rough edges you may run into.',
                })
              }}
            </p>
          </div>
        </header>
        <PackageGrid :tag="preview.tag" :packages="preview.packages" />
      </section>

      <section class="split">
        <div>
          <h2>{{ t({ zh: '系统要求', en: 'Requirements' }) }}</h2>
          <dl>
            <div v-for="r in requirements" :key="r.name.zh">
              <dt>{{ t(r.name) }}</dt>
              <dd>{{ t(r.value) }}</dd>
            </div>
          </dl>
        </div>
        <div>
          <h2>{{ t({ zh: '下载慢或打不开？', en: 'Slow or blocked?' }) }}</h2>
          <p>
            {{
              t({
                zh: '换一条线路再试。CNB 和 GitHub 上是同一份安装包，国内一般 CNB 更快。',
                en: 'Try the other source. CNB and GitHub host the same files; CNB is usually faster in mainland China.',
              })
            }}
          </p>
          <p>
            <a :href="to('/changelog/')">{{ t({ zh: '下载更早的版本', en: 'Older versions' }) }}</a>
          </p>
        </div>
      </section>
    </div>
  </div>
</template>

<style scoped>
.body {
  padding: 56px 0 112px;
}
.body > section + section {
  margin-top: 80px;
}
section {
  scroll-margin-top: calc(var(--vp-nav-height) + 24px);
}
.row {
  display: flex;
  flex-wrap: wrap;
  justify-content: space-between;
  align-items: flex-end;
  gap: 18px;
  margin-bottom: 24px;
}
h2 {
  margin: 0;
  font-size: 26px;
  font-weight: 700;
  letter-spacing: -0.01em;
}
h2 .num {
  margin-left: 6px;
  font-weight: 400;
}
p {
  margin: 8px 0 0;
  font-size: 15px;
  line-height: 1.75;
  color: var(--mw-ink-2);
}
p a {
  margin-left: 12px;
  color: var(--vp-c-brand-1);
  text-decoration: underline;
  text-underline-offset: 4px;
}
p a:only-child {
  margin-left: 0;
}
.split {
  display: grid;
  grid-template-columns: 7fr 5fr;
  gap: 72px;
}
dl {
  margin: 16px 0 0;
}
dl > div {
  display: grid;
  grid-template-columns: 6em 1fr;
  gap: 16px;
  padding: 14px 0;
  border-top: 1px solid var(--mw-line);
  font-size: 16px;
}
dt {
  color: var(--mw-ink-2);
}
dd {
  margin: 0;
}
@media (max-width: 860px) {
  .body { padding: 36px 0 72px; }
  .split { grid-template-columns: minmax(0, 1fr); gap: 48px; }
}
</style>
