<script setup>
import { useData, withBase } from 'vitepress'
import { docs } from '../content/docs'
import PageHead from './PageHead.vue'

/** 中文文档的英文落地页：正文没有译文，只给摘要与中文正文链接。 */
const { params } = useData()
</script>

<template>
  <div>
    <template v-for="d in docs" :key="d.slug">
      <PageHead v-if="d.slug === params.slug" :title="d.title.en" :lead="d.summary.en">
        <p class="note">This article is only available in Chinese.</p>
        <div class="actions">
          <a class="btn primary" :href="withBase(`/docs/${d.slug}`)" hreflang="zh-CN">Read in Chinese</a>
          <a class="btn" :href="withBase('/en/docs/')">All docs</a>
        </div>
      </PageHead>
    </template>
    <div class="space" />
  </div>
</template>

<style scoped>
.note {
  margin: 20px 0 0;
  color: var(--mw-ink-2);
}
.actions {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  margin-top: 20px;
}
.space {
  height: 30vh;
}
</style>
