<script setup>
/**
 * 首页的功能卡片，样式从简：同一种平涂底色，标题都在上面，下面只放一个画面。
 * 不用渐变、投影和立体效果；颜色只有墨色和一点琥珀色，游戏图标除外。
 * 卡片进入画面时浮现，里面的主要元素跟着动一次。局域网那张写在这里，其余各有自己的文件。
 */
import { ref } from 'vue'
import { cards } from '../content/home'
import { useT } from '../lib/i18n'
import { useReveal } from '../lib/reveal'
import GameTile from './GameTile.vue'
import HotkeyCard from './HotkeyCard.vue'
import LinkBuilder from './LinkBuilder.vue'
import PerformanceCard from './PerformanceCard.vue'
import PityCard from './PityCard.vue'
import SetupsCard from './SetupsCard.vue'
import ShareCard from './ShareCard.vue'

const { t } = useT()
const rootRef = ref(null)
useReveal(rootRef)

/** 局域网那张：点一下对方电脑，游戏再传一遍。先不带过渡地放回起点，下一帧再出发 */
const waiting = ref(false)
const again = ref(false)
function resend() {
  waiting.value = again.value = true
  requestAnimationFrame(() => requestAnimationFrame(() => (waiting.value = false)))
}
</script>

<template>
  <div ref="rootRef" class="cards">
    <SetupsCard class="card setups" data-reveal />

    <article class="card lan" data-reveal>
      <div class="text">
        <h3>{{ t(cards.lan.title) }}</h3>
        <p>{{ t(cards.lan.desc) }}</p>
      </div>
      <div class="link" :class="{ waiting, again }">
        <GameTile class="there" :game="cards.lan.game" />
        <span class="slot" />
        <span class="wire"><i /></span>
        <GameTile class="moving" :game="cards.lan.game" />
        <button type="button" @click="resend">{{ t(cards.lan.from) }}</button>
        <span class="here">{{ t(cards.lan.to) }}</span>
      </div>
    </article>

    <HotkeyCard class="card keys" data-reveal />

    <PityCard class="card gacha" data-reveal />

    <PerformanceCard class="card performance" data-reveal />

    <LinkBuilder class="card builder" data-reveal />

    <ShareCard class="card share" data-reveal />
  </div>
</template>

<style scoped>
.cards {
  display: grid;
  grid-template-columns: repeat(12, minmax(0, 1fr));
  gap: 20px;
  margin-top: 48px;
  /* 卡片底色、画面里没点亮的部分、月亮的亮面、强调色 */
  --card: #eaf2f8;
  --faint: #d6e3ee;
  --spot: #f6c667;
  --accent: #e39a22;
  /* 卡片里主要按钮的颜色 */
  --act: #142341;
  --act-ink: #f0ffff;
  --act-hover: #22386b;
}
.dark .cards {
  --card: #121f3d;
  --faint: #22335a;
  --spot: #ffe2a3;
  --accent: #f5b04c;
  --act: #f0ffff;
  --act-ink: #142341;
  --act-hover: #cfe3ee;
}
.card {
  position: relative;
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  gap: 48px;
  --pad: 36px;
  min-height: 390px;
  padding: var(--pad);
  border-radius: 22px;
  background: var(--card);
  overflow: hidden;
}
/* 标题和说明的样式，单独成文件的几张卡片也用 */
.cards :deep(h3) {
  margin: 0;
  font-size: clamp(1.4rem, 2vw, 1.75rem);
  line-height: 1.32;
  letter-spacing: -0.01em;
  font-weight: 700;
  word-break: keep-all;
  overflow-wrap: anywhere;
  text-wrap: balance;
}
.cards :deep(.text p) {
  margin: 10px 0 0;
  max-width: 27em;
  font-size: 16px;
  line-height: 1.7;
  color: var(--mw-ink-2);
}
/* 宽屏上中文只在标点处换行，免得末行剩一两个字；窄屏一行放不下一句，照常换 */
@media (min-width: 861px) {
  .cards :deep(.text p) {
    word-break: keep-all;
    overflow-wrap: anywhere;
    text-wrap: balance;
  }
}

/* —— 各占几列 —— */
.setups,
.performance,
.builder {
  grid-column: span 7;
}
.lan,
.gacha,
.share {
  grid-column: span 5;
}
.keys {
  grid-column: 1 / -1;
  min-height: 0;
}

/* —— 左边一个大数字和按钮，右边一个图形：抽卡和共用文件两张都这样排 —— */
.cards :deep(.row) {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: 20px;
}
/* 卡片窄时收窄的是右边的图形，数字和按钮不折行 */
.cards :deep(.row > :first-child) {
  flex: none;
}
.cards :deep(.count) {
  margin: 0 0 18px;
  font-size: 15px;
  line-height: 24px;
  color: var(--mw-ink-2);
}
.cards :deep(.count b) {
  display: block;
  margin-bottom: 8px;
  font-size: 72px;
  font-weight: 400;
  line-height: 0.9;
  letter-spacing: -0.03em;
  color: var(--mw-ink);
}
.cards :deep(.row button) {
  padding: 7px 20px;
  border-radius: 19px;
  background: var(--act);
  color: var(--act-ink);
  font-size: 15px;
  font-weight: 600;
  line-height: 24px;
  transition: background-color 0.15s;
}
.cards :deep(.row button:hover) {
  background: var(--act-hover);
}

/* 左边是对方电脑，右边是这台；游戏沿着中间的线传过来，两边就都有了 */
.link {
  --tile: 96px;
  --far: calc(100cqw - var(--tile));
  container-type: inline-size;
  position: relative;
  height: calc(var(--tile) + 44px);
}
.link > * {
  position: absolute;
}
.link .game-tile,
.slot {
  top: 0;
  left: 0;
  width: var(--tile);
  height: var(--tile);
}
.slot {
  left: auto;
  right: 0;
  background: var(--faint);
  border-radius: 20%;
}
.moving {
  translate: var(--far);
  transition: translate 1.5s cubic-bezier(0.6, 0, 0.2, 1);
}
.wire {
  top: calc(var(--tile) / 2 - 1px);
  left: var(--tile);
  right: var(--tile);
  height: 2px;
  background: var(--faint);
}
.wire i {
  display: block;
  height: 100%;
  background: var(--accent);
  transform-origin: left;
  transition: scale 1.5s cubic-bezier(0.6, 0, 0.2, 1);
}
.link button,
.here {
  bottom: 0;
  width: var(--tile);
  padding: 5px 0;
  border-radius: 17px;
  text-align: center;
  font-size: 15px;
  line-height: 24px;
  color: var(--mw-ink-2);
}
.link button {
  left: 0;
  font-weight: 600;
  color: var(--mw-ink);
  background: var(--faint);
  transition: background-color 0.15s;
}
.link button:hover {
  background: color-mix(in srgb, var(--faint), var(--mw-ink) 10%);
}
.here {
  right: 0;
}
.waiting .moving,
.waiting .wire i {
  transition: none;
}
.waiting .moving,
[data-reveal='pre'] .moving {
  translate: 0;
}
.waiting .wire i,
[data-reveal='pre'] .wire i {
  scale: 0 1;
}

/* 等卡片站稳了再开始传；之后点按钮重传不用等 */
[data-reveal='in'] .link:not(.again) .moving,
[data-reveal='in'] .link:not(.again) .wire i {
  transition-delay: 0.35s;
}
@media (max-width: 860px) {
  .cards { gap: 14px; margin-top: 32px; }
  .card { --pad: 28px; min-height: 0; gap: 36px; grid-column: 1 / -1; }
}
@media (max-width: 640px) {
  .card { --pad: 24px; border-radius: 18px; }
  .link { --tile: 84px; }
  .link button, .here { font-size: 14px; }
}
@media (prefers-reduced-motion: reduce) {
  .moving, .wire i { transition: none; }
}
</style>
