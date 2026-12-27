<script setup>
/**
 * 首页的功能卡片。每张只讲一件事，大小按内容重要程度排，不求整齐划一。
 * 卡片进入画面时浮现，里面的主要元素跟着动一次，之后静止。
 */
import { onMounted, onUnmounted, ref } from 'vue'
import { cards, keys } from '../content/home'
import { useT } from '../lib/i18n'
import { useReveal } from '../lib/reveal'
import GameTile from './GameTile.vue'
import LinkBuilder from './LinkBuilder.vue'

const { t } = useT()
const rootRef = ref(null)
const keysRef = ref(null)
useReveal(rootRef)

/** 正在介绍的快捷键，和正被按下的键 */
const current = ref(keys.items[0])
const pressed = ref('')
let timer = 0

function press(item) {
  current.value = item
  pressed.value = item.key
  clearTimeout(timer)
  timer = setTimeout(() => (pressed.value = ''), 170)
}

/** 直接按键盘上的字母也有反应，但只在卡片露出一大半时接管 */
function onKey(e) {
  if (e.repeat || e.ctrlKey || e.metaKey || e.target.closest?.('input, select, textarea, [contenteditable]')) return
  const item = keys.items.find((k) => k.key === e.key.toUpperCase())
  if (!item) return
  const box = keysRef.value.getBoundingClientRect()
  if (Math.min(box.bottom, innerHeight) - Math.max(box.top, 0) < box.height * 0.6) return
  // Alt+D 会跳到地址栏，Alt+其他字母可能打开浏览器菜单
  if (e.altKey) e.preventDefault()
  press(item)
}
onMounted(() => window.addEventListener('keydown', onKey))
onUnmounted(() => {
  window.removeEventListener('keydown', onKey)
  clearTimeout(timer)
})

/** 局域网那张：点一下对方电脑，游戏再传一遍。先不带过渡地放回起点，下一帧再出发 */
const waiting = ref(false)
const again = ref(false)
function resend() {
  waiting.value = again.value = true
  requestAnimationFrame(() => requestAnimationFrame(() => (waiting.value = false)))
}

/** 背景那张现在用的天色 */
const sky = ref('dusk')

/** 示例帧率曲线：几个正弦叠加出来的起伏，中间有两次掉帧。固定不变，服务端和浏览器画出来一样 */
const line = Array.from({ length: 97 }, (_, i) => {
  const wave = Math.sin(i * 0.9) * 3 + Math.sin(i * 0.37 + 1) * 5 + Math.sin(i * 2.3) * 2
  const drop = [31, 70].reduce((sum, at) => sum + Math.max(0, 34 - Math.abs(i - at) * 13), 0)
  return `${((i / 96) * 800).toFixed(1)},${(40 + wave + drop).toFixed(1)}`
}).join(' ')
// 纵向一格是 1 帧，y = 157 - 帧率；线下面填一层淡色
const area = `0,130 ${line} 800,130`
</script>

<template>
  <div ref="rootRef" class="cards">
    <article class="card setups" data-reveal>
      <div class="text">
        <h3>{{ t(cards.setups.title) }}</h3>
        <p>{{ t(cards.setups.desc) }}</p>
      </div>
      <ul class="icons">
        <li v-for="(s, i) in cards.setups.icons" :key="i" :style="{ '--i': i }"><GameTile :game="s.game" />{{ t(s.name) }}</li>
      </ul>
    </article>

    <article class="card lan" data-reveal>
      <div class="link" :class="{ waiting, again }">
        <GameTile class="there" :game="cards.lan.game" />
        <span class="slot" />
        <span class="wire"><i /></span>
        <GameTile class="moving" :game="cards.lan.game" />
        <button type="button" @click="resend">{{ t(cards.lan.from) }}</button>
        <span class="here">{{ t(cards.lan.to) }}</span>
      </div>
      <div class="text">
        <h3>{{ t(cards.lan.title) }}</h3>
        <p>{{ t(cards.lan.desc) }}</p>
      </div>
    </article>

    <article ref="keysRef" class="card keys" data-reveal>
      <div class="text">
        <h3>{{ t(keys.title) }}</h3>
        <p>{{ t(keys.lead) }}</p>
      </div>
      <div class="board">
        <div class="row">
          <kbd class="alt">Alt</kbd>
          <button
            v-for="(k, i) in keys.items"
            :key="k.key"
            type="button"
            :class="{ on: current.key === k.key, down: pressed === k.key }"
            :aria-pressed="current.key === k.key"
            :style="{ '--i': i }"
            @click="press(k)"
          >
            <kbd>{{ k.key }}</kbd>
            <span>{{ t(k.title) }}</span>
          </button>
        </div>
        <p class="what" role="status">{{ t(current.desc) }}</p>
      </div>
    </article>

    <article class="card gacha" data-reveal>
      <div class="pity">
        <p class="figure"><b class="num">{{ cards.gacha.pulled }}</b>{{ t(cards.gacha.unit) }}</p>
        <svg viewBox="0 0 354 94" aria-hidden="true">
          <circle
            v-for="i in cards.gacha.pity"
            :key="i"
            :cx="7 + ((i - 1) % 18) * 20"
            :cy="7 + Math.floor((i - 1) / 18) * 20"
            r="5.5"
            :class="{ full: i <= cards.gacha.pulled, last: i === cards.gacha.pity }"
            :style="{ '--i': i }"
          />
        </svg>
      </div>
      <div class="text">
        <h3>{{ t(cards.gacha.title) }}</h3>
        <p>{{ t(cards.gacha.desc) }}</p>
      </div>
    </article>

    <article class="card performance" data-reveal>
      <div class="fps">
        <p><b class="num">{{ cards.performance.fps }}</b>FPS</p>
        <p class="low">1% Low <span class="num">{{ cards.performance.low }}</span></p>
        <p class="low">GPU <span class="num">{{ cards.performance.temperature }}</span> °C</p>
      </div>
      <div class="chart" aria-hidden="true">
        <span class="num" style="top: 28.5%">120</span>
        <span class="num" style="top: 74.6%">60</span>
        <svg viewBox="0 0 800 130" preserveAspectRatio="none">
          <defs>
            <linearGradient id="fps-area" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0.2" stop-color="#f5b04c" stop-opacity="0.34" />
              <stop offset="1" stop-color="#f5b04c" stop-opacity="0" />
            </linearGradient>
          </defs>
          <path d="M0 37H800M0 97H800" />
          <polygon :points="area" fill="url(#fps-area)" />
          <polyline :points="line" pathLength="1" />
        </svg>
      </div>
      <div class="text">
        <h3>{{ t(cards.performance.title) }}</h3>
        <p>{{ t(cards.performance.desc) }}</p>
      </div>
    </article>

    <LinkBuilder class="card builder" data-reveal />

    <article class="card background" :class="`in-${sky}`" data-reveal>
      <i v-for="k in cards.background.skies" :key="k.id" class="sky" :class="[k.id, { on: sky === k.id }]" />
      <div class="skies" role="group" :aria-label="t({ zh: '换一种背景', en: 'Pick a background' })">
        <button v-for="k in cards.background.skies" :key="k.id" type="button" :class="k.id" :aria-pressed="sky === k.id" @click="sky = k.id">
          <span>{{ t(k.name) }}</span>
        </button>
      </div>
      <div class="text">
        <h3>{{ t(cards.background.title) }}</h3>
        <p>{{ t(cards.background.desc) }}</p>
      </div>
    </article>
  </div>
</template>

<style scoped>
.cards {
  display: grid;
  grid-template-columns: repeat(12, minmax(0, 1fr));
  gap: 20px;
  margin-top: 48px;
}
.card {
  position: relative;
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  gap: 40px;
  padding: 36px;
  border-radius: 22px;
  overflow: hidden;
}
h3 {
  margin: 0;
  font-size: clamp(1.4rem, 2vw, 1.75rem);
  line-height: 1.32;
  letter-spacing: -0.01em;
  font-weight: 700;
  word-break: keep-all;
  overflow-wrap: anywhere;
  text-wrap: balance;
}
.text p {
  margin: 10px 0 0;
  max-width: 29em;
  font-size: 16px;
  line-height: 1.7;
  color: var(--mw-ink-2);
}
/* 宽屏上中文只在标点处换行，免得末行剩一两个字；窄屏一行放不下一句，照常换 */
@media (min-width: 861px) {
  .text p {
    word-break: keep-all;
    overflow-wrap: anywhere;
    text-wrap: balance;
  }
}

/* —— 启动配置：白天的天空 —— */
.setups {
  grid-column: span 7;
  min-height: 420px;
  background: linear-gradient(168deg, #a9d3f0, #dcedf7 78%);
  --mw-ink-2: #30446a;
}
.dark .setups {
  background: linear-gradient(168deg, #27467f, #162a50 78%);
  --mw-ink-2: #b4c5de;
}
.icons {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 104px));
  justify-content: space-between;
  gap: 16px;
  margin: 0;
  padding: 0;
  list-style: none;
  text-align: center;
  font-size: 15px;
  font-weight: 600;
}
.icons .game-tile {
  margin-bottom: 12px;
  box-shadow: 0 14px 24px -10px rgb(20 35 65 / 0.55);
}

/* —— 局域网：两种主题下都是夜里 —— */
.lan {
  grid-column: span 5;
  background: linear-gradient(200deg, #1d3767, #0c1730 70%);
  color: #ebf7fa;
  --mw-ink-2: rgb(225 236 246 / 0.8);
}
.dark .lan {
  box-shadow: inset 0 0 0 1px var(--mw-line);
}
/* 左边是对方电脑，右边是这台；游戏沿着中间的线传过来，两边就都有了 */
.link {
  --tile: 104px;
  --far: calc(100cqw - var(--tile));
  container-type: inline-size;
  position: relative;
  height: calc(var(--tile) + 54px);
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
  border: 2px dashed rgb(240 255 255 / 0.34);
  border-radius: 20%;
}
.moving {
  translate: var(--far);
  box-shadow: 0 12px 26px -8px rgb(0 0 0 / 0.7);
  transition: translate 1.5s cubic-bezier(0.6, 0, 0.2, 1);
}
.wire {
  top: calc(var(--tile) / 2 - 1px);
  left: var(--tile);
  right: var(--tile);
  height: 2px;
  background: rgb(240 255 255 / 0.22);
}
.wire i {
  display: block;
  height: 100%;
  background: var(--mw-amber);
  transform-origin: left;
  transition: scale 1.5s cubic-bezier(0.6, 0, 0.2, 1);
}
.link button,
.here {
  bottom: 0;
  width: calc(var(--tile) + 28px);
  margin: 0 -14px;
  padding: 5px 0;
  border-radius: 17px;
  text-align: center;
  font-size: 15px;
  font-weight: 600;
  line-height: 24px;
}
.link button {
  left: 0;
  box-shadow: inset 0 0 0 1px rgb(240 255 255 / 0.36);
  transition: background-color 0.15s;
}
.link button:hover {
  background: rgb(240 255 255 / 0.14);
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

/* —— 快捷键 —— */
.keys {
  grid-column: 1 / -1;
  flex-direction: row;
  align-items: center;
  gap: 56px;
  padding: 44px 48px;
  background: var(--mw-sunken);
}
.keys .text {
  flex: 0 1 21em;
}
.board {
  flex: none;
}
.row {
  display: flex;
  align-items: flex-start;
  gap: 14px;
}
.row button {
  width: 96px;
  text-align: center;
}
.row button span {
  display: block;
  margin-top: 18px;
  font-size: 14px;
  line-height: 1.4;
  color: var(--mw-ink-2);
}
.row .on span {
  color: var(--mw-ink);
  font-weight: 600;
}
.what {
  min-height: 1.7em;
  margin: 18px 0 0 92px;
  font-size: 15px;
  line-height: 1.7;
  color: var(--mw-ink-2);
}
/* 键帽：上表面、侧壁和落在桌面上的影子 */
kbd {
  --side: #b9c9d6;
  --top: linear-gradient(#ffffff, #eef4f8);
  display: grid;
  place-items: center;
  width: 74px;
  height: 74px;
  margin: 0 auto;
  border-radius: 14px;
  background: var(--top);
  color: var(--mw-rabbit);
  font-family: var(--mw-font-display);
  font-size: 32px;
  font-weight: 500;
  box-shadow: inset 0 1px 0 #fff, 0 0 0 1px rgb(20 35 65 / 0.16), 0 6px 0 var(--side), 0 6px 0 1px rgb(20 35 65 / 0.2), 0 16px 18px -5px rgb(20 35 65 / 0.34);
  transition: transform 0.08s, box-shadow 0.08s;
}
kbd.alt {
  flex: none;
  width: 92px;
  margin-right: 10px;
  font-size: 21px;
}
.dark kbd {
  --side: #0d1730;
  --top: linear-gradient(#34486f, #243759);
  color: #eef7fb;
  box-shadow: inset 0 1px 0 rgb(255 255 255 / 0.22), 0 0 0 1px rgb(255 255 255 / 0.08), 0 6px 0 var(--side), 0 6px 0 1px rgb(0 0 0 / 0.4), 0 18px 20px -5px rgb(0 0 0 / 0.6);
}
button:active kbd,
.down kbd {
  transform: translateY(5px);
  box-shadow: inset 0 1px 0 rgb(255 255 255 / 0.5), 0 0 0 1px rgb(20 35 65 / 0.2), 0 1px 0 var(--side), 0 1px 0 1px rgb(20 35 65 / 0.2), 0 3px 4px -1px rgb(20 35 65 / 0.4);
}
/* 选中的键帽透出灯光 */
.on kbd {
  color: #b86f07;
  text-shadow: 0 0 14px rgb(245 176 76 / 0.9);
}
.dark .on kbd {
  color: #ffd08a;
}

/* —— 抽卡：一个圆点是一抽，最后一个是保底 —— */
.gacha {
  grid-column: span 5;
  background: var(--mw-surface);
  box-shadow: inset 0 0 0 1px var(--mw-line);
}
.figure {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 4px 12px;
  margin: 0 0 22px;
  font-size: 15px;
  color: var(--mw-ink-2);
}
.figure b {
  font-size: 84px;
  font-weight: 400;
  line-height: 0.95;
  letter-spacing: -0.03em;
  color: var(--mw-ink);
}
.pity svg {
  display: block;
  width: 100%;
}
.pity circle {
  fill: transparent;
  stroke: var(--mw-line-strong);
  stroke-width: 1.2;
}
.pity .full {
  fill: var(--mw-ink);
  stroke: var(--mw-ink);
}
.pity .last {
  fill: var(--mw-amber);
  stroke: var(--mw-amber);
}

/* —— 性能监控：两种主题下都是深色，像盖在游戏画面上 —— */
.performance {
  grid-column: span 7;
  min-height: 460px;
  background: #0a1122;
  color: #f4fafc;
  --mw-ink-2: rgb(230 240 248 / 0.8);
}
.dark .performance {
  background: #070c19;
  box-shadow: inset 0 0 0 1px var(--mw-line);
}
.fps {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 0 32px;
  margin-top: -4px;
  font-size: 18px;
}
.fps p {
  margin: 0;
}
.fps p:first-child {
  margin-right: auto;
}
.fps b {
  margin-right: 10px;
  font-size: 104px;
  font-weight: 400;
  line-height: 0.95;
  letter-spacing: -0.03em;
}
.low .num {
  margin-left: 4px;
  font-size: 30px;
}
.chart {
  position: relative;
  flex: 1;
  min-height: 130px;
  margin: 0 -36px;
}
.chart svg {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
}
.chart path {
  stroke: rgb(240 255 255 / 0.16);
  vector-effect: non-scaling-stroke;
}
.chart polyline {
  fill: none;
  stroke: var(--mw-amber);
  stroke-width: 2.5;
  stroke-linejoin: round;
  vector-effect: non-scaling-stroke;
}
.chart span {
  position: absolute;
  right: 14px;
  translate: 0 -110%;
  font-size: 13px;
  line-height: 1;
  color: rgb(240 255 255 / 0.55);
}

/* —— 自定义背景：整张卡片就是背景，点色块换一种天色 —— */
.background {
  grid-column: span 5;
  min-height: 400px;
  color: #142341;
  --mw-ink-2: rgb(20 35 65 / 0.86);
  transition: color 0.6s;
}
.in-night {
  color: #f4fafc;
  --mw-ink-2: rgb(230 240 248 / 0.84);
}
.background > :not(.sky) {
  position: relative;
}
.dawn { background: linear-gradient(#86afdc, #c9dbe8 44%, #f3e6d6 74%, #f8ecdc); }
.day { background: linear-gradient(#5fa5e2, #a4d0f1 52%, #e0f0f9); }
.dusk { background: linear-gradient(#1f3466, #5f80b2 36%, #d8c8ae 66%, #f4c983); }
.night { background: linear-gradient(#050914, #12234a 60%, #24407a); }
.sky {
  position: absolute;
  inset: 0;
  opacity: 0;
  transition: opacity 0.8s;
}
.sky.on {
  opacity: 1;
}
.skies {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 12px;
}
.skies button {
  position: relative;
  aspect-ratio: 4 / 3;
  border-radius: 12px;
  box-shadow: 0 0 0 1.5px rgb(255 255 255 / 0.5), 0 10px 20px -10px rgb(10 20 45 / 0.6);
  transition: box-shadow 0.2s, translate 0.2s;
}
.skies button:hover {
  translate: 0 -3px;
}
.skies [aria-pressed='true'] {
  box-shadow: 0 0 0 3.5px #fff, 0 12px 22px -8px rgb(10 20 45 / 0.7);
}
.skies span {
  position: absolute;
  inset: auto 0 7px;
  font-size: 13px;
  font-weight: 600;
  line-height: 1.2;
  color: #142341;
}
.skies .night span {
  color: #f4fafc;
}

/* —— 链接生成器 —— */
.builder {
  grid-column: span 7;
  gap: 0;
}

/* —— 卡片浮现时，里面的元素跟着动一次 —— */
[data-reveal='pre'] .icons li,
[data-reveal='pre'] .row button {
  opacity: 0;
  translate: 0 36px;
}
[data-reveal='in'] .icons li,
[data-reveal='in'] .row button {
  transition: opacity 0.5s, translate 0.7s cubic-bezier(0.2, 0.9, 0.25, 1);
  transition-delay: calc(0.25s + var(--i) * 0.08s);
}
/* 等卡片站稳了再开始传；之后点按钮重传不用等 */
[data-reveal='in'] .link:not(.again) .moving,
[data-reveal='in'] .link:not(.again) .wire i {
  transition-delay: 0.35s;
}
[data-reveal='pre'] .pity .full {
  fill: transparent;
  stroke: var(--mw-line-strong);
}
[data-reveal='in'] .pity .full {
  transition: fill 0.2s, stroke 0.2s;
  transition-delay: calc(0.3s + var(--i) * 0.016s);
}
[data-reveal='pre'] .chart polyline {
  stroke-dasharray: 1;
  stroke-dashoffset: 1;
}
[data-reveal='in'] .chart polyline {
  stroke-dasharray: 1;
  stroke-dashoffset: 0;
  transition: stroke-dashoffset 1.6s cubic-bezier(0.4, 0, 0.2, 1) 0.3s;
}
[data-reveal='pre'] .chart polygon {
  opacity: 0;
}
[data-reveal='in'] .chart polygon {
  transition: opacity 0.9s 1.3s;
}

@media (max-width: 1100px) {
  .keys { flex-direction: column; align-items: flex-start; gap: 36px; }
  .keys .text { flex: none; }
  /* 一行放不下三个数字，帧率单独占一行 */
  .fps p:first-child { flex-basis: 100%; }
}
@media (max-width: 860px) {
  .cards { gap: 14px; margin-top: 32px; }
  .card { grid-column: 1 / -1; padding: 28px; }
  .setups { min-height: 0; }
  .icons { justify-content: start; }
  .chart { margin: 0 -28px; }
}
@media (max-width: 640px) {
  .card { padding: 24px; border-radius: 18px; }
  .board { width: 100%; }
  /* 五个键排不下一行时，Alt 单独占左边，字母排成三列 */
  .row { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 22px 8px; }
  .row button { width: auto; }
  .row button span { margin-top: 14px; }
  kbd, kbd.alt { width: 64px; height: 64px; margin: 0 auto; font-size: 27px; }
  kbd.alt { font-size: 18px; }
  .what { margin-left: 0; min-height: 3.4em; }
  .performance { min-height: 440px; gap: 26px; }
  .chart { margin: 0 -24px; }
  .fps { font-size: 15px; }
  .fps b { font-size: 80px; }
  .low .num { font-size: 24px; }
  .link { --tile: 88px; }
  .figure b { font-size: 68px; }
}
@media (prefers-reduced-motion: reduce) {
  .moving, .wire i, .sky { transition: none; }
}
</style>
