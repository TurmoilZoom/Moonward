<script setup>
import { useData } from 'vitepress'
import { useT } from '../lib/i18n'
import { formatDate, releasePageUrl } from '../lib/releases'
import ChannelSwitch from './ChannelSwitch.vue'
import PackageGrid from './PackageGrid.vue'
import PageHead from './PageHead.vue'

/** 单个版本的更新日志。界面有中英两种，说明原文只有中文。 */
const { params } = useData()
const { t, to, isEn } = useT()
</script>

<template>
  <div>
    <PageHead :title="params.tag" num>
      <p class="meta">
        <span v-if="params.prerelease" class="tag">{{ t({ zh: '预览版', en: 'Preview' }) }}</span>
        {{ formatDate(params.publishedAt, isEn) }}
        <a :href="to('/changelog/')">{{ t({ zh: '全部版本', en: 'All versions' }) }}</a>
        <a :href="releasePageUrl(params.tag)" target="_blank" rel="noreferrer">{{ t({ zh: '在 GitHub 上查看', en: 'View on GitHub' }) }}</a>
      </p>
    </PageHead>
    <div class="wrap body">
      <!-- 说明在构建时已经渲染成 HTML（见 changelog/[tag].paths.js），内容来自本项目自己的发布说明 -->
      <div v-if="params.html" class="vp-doc notes" lang="zh-CN" v-html="params.html" />
      <p v-else class="empty">{{ t({ zh: '这个版本没有填写说明。', en: 'This version has no notes.' }) }}</p>
      <section v-if="params.packages.length">
        <header>
          <h2>{{ t({ zh: '下载', en: 'Download' }) }} <span class="num">{{ params.tag }}</span></h2>
          <ChannelSwitch />
        </header>
        <PackageGrid :tag="params.tag" :packages="params.packages" />
      </section>
      <nav :aria-label="t({ zh: '相邻版本', en: 'Adjacent versions' })">
        <a v-if="params.newer" :href="to(`/changelog/${params.newer}`)">{{ t({ zh: '较新：', en: 'Newer: ' }) }}<span class="num">{{ params.newer }}</span></a>
        <a v-if="params.older" :href="to(`/changelog/${params.older}`)">{{ t({ zh: '较早：', en: 'Older: ' }) }}<span class="num">{{ params.older }}</span></a>
      </nav>
    </div>
  </div>
</template>

<style scoped>
.meta {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px 18px;
  margin: 14px 0 0;
  font-size: 15px;
  color: var(--mw-ink-2);
}
.meta a {
  color: var(--vp-c-brand-1);
  text-decoration: underline;
  text-underline-offset: 4px;
}
.body {
  padding: 24px 0 96px;
}
.notes {
  max-width: 860px;
}
.notes :deep(h2),
.notes :deep(h3) {
  margin: 44px 0 14px;
  padding: 0;
  border: 0;
  font-size: 22px;
  letter-spacing: 0;
}
.notes :deep(li) {
  margin-top: 10px;
}
.empty {
  padding-top: 32px;
  color: var(--mw-ink-2);
}
section {
  margin-top: 64px;
}
section header {
  display: flex;
  flex-wrap: wrap;
  justify-content: space-between;
  align-items: center;
  gap: 14px;
  margin-bottom: 20px;
}
h2 {
  margin: 0;
  font-size: 22px;
  font-weight: 700;
}
nav {
  display: flex;
  justify-content: space-between;
  gap: 16px;
  margin-top: 56px;
  padding-top: 20px;
  border-top: 1px solid var(--mw-line);
}
nav a {
  color: var(--vp-c-brand-1);
}
nav a:hover {
  text-decoration: underline;
  text-underline-offset: 4px;
}
</style>
