<script setup>
import moon from '../assets/moon-full.webp'

/** 二级页面统一的页头 */
defineProps({
  title: { type: String, required: true },
  lead: { type: String, default: '' },
  /** 标题是版本号时用数字字体 */
  num: { type: Boolean, default: false },
})
</script>

<template>
  <header class="page-head">
    <img class="moon" :src="moon" alt="" />
    <div class="wrap">
      <h1 class="lit" :class="{ num }">{{ title }}</h1>
      <p v-if="lead">{{ lead }}</p>
      <slot />
    </div>
  </header>
</template>

<style scoped>
.page-head {
  margin-top: calc(var(--vp-nav-height) * -1);
  padding: calc(var(--vp-nav-height) + 56px) 0 48px;
  position: relative;
  overflow: hidden;
  background: linear-gradient(#94c6ec, #c4e1f4 58%, var(--mw-bg));
  --mw-ink-2: #30446a;
}
.dark .page-head {
  background: linear-gradient(#050914, #0a1429 62%, var(--mw-bg));
  --mw-ink-2: #a9bbd4;
}
.wrap {
  position: relative;
}
/* 右上角露出半个月亮，和首页是同一片天空 */
.moon {
  position: absolute;
  right: max(-90px, calc(50vw - 760px));
  top: -190px;
  width: 460px;
  opacity: 0.6;
  mix-blend-mode: screen;
  mask: linear-gradient(200deg, #000 40%, transparent 82%);
}
.dark .moon {
  opacity: 0.62;
}
@media (max-width: 860px) {
  .moon { width: 320px; top: -120px; right: -110px; }
}
h1 {
  margin: 0;
  font-size: clamp(2rem, 4vw, 3rem);
  line-height: 1.2;
  letter-spacing: -0.02em;
  font-weight: 700;
}
h1.num {
  font-weight: 500;
}
p {
  margin: 14px 0 0;
  max-width: 42em;
  font-size: 17px;
  line-height: 1.75;
  color: var(--mw-ink-2);
}
</style>
