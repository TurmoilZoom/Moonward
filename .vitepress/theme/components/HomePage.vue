<script setup>
import { computed, onMounted, onUnmounted, reactive, ref } from 'vue'
import { featureGroups } from '../content/features'
import { cards, closing, hero, more, tray } from '../content/home'
import { createFollower } from '../lib/follow'
import { useT } from '../lib/i18n'
import { formatDate, formatSize, useReleases } from '../lib/releases'
import FeatureCards from './FeatureCards.vue'
import GameTile from './GameTile.vue'
import HeroMoon from './HeroMoon.vue'
import MoonCanvas from './MoonCanvas.vue'
import MoonDial from './MoonDial.vue'
import StarField from './StarField.vue'

const { t, to, isEn } = useT()
const { stable, preview, channel, arch, recommended } = useReleases()

const archName = computed(() => (arch.value === 'arm64' ? 'ARM64' : 'x64'))

/** 标题像被月光照着：亮处默认在月亮那一侧，鼠标移动时跟着走 */
const titleRef = ref(null)
function moveLight(e) {
  if (e.pointerType !== 'mouse') return
  const box = titleRef.value.getBoundingClientRect()
  // 光源不离开标题的范围，否则鼠标在远处时整行只剩暗色
  const near = (v, size) => `${Math.round(Math.min(Math.max(v, 0), size))}px`
  titleRef.value.style.setProperty('--lx', near(e.clientX - box.left, box.width))
  titleRef.value.style.setProperty('--ly', near(e.clientY - box.top, box.height))
}
function resetLight() {
  titleRef.value.style.removeProperty('--lx')
  titleRef.value.style.removeProperty('--ly')
}

/**
 * 跟着滚动走的两段动画：首屏的月相和结尾的月出。滚动位置先经过 createFollower 变得连贯，再写进 CSS 变量，
 * --p 是首屏停住的那一段走了多少，--q 是结尾月亮升起了多少，都是 0～1。
 * 宽屏上这两处会停住（.pin、.scene 是 sticky）；窄屏不停，按月亮在屏幕上的位置算。
 */
const heroRef = ref(null)
const closingRef = ref(null)
const scroll = reactive({ moon: 0, rise: 1 })
const pinned = ref(true)
const followers = [
  createFollower((v) => {
    heroRef.value.style.setProperty('--p', v.toFixed(5))
    // 停住的那段走完六成时，月亮正好到中间变成满月
    scroll.moon = Math.min(v / 0.6, 1)
  }, { time: 0.46 }),
  createFollower((v) => {
    closingRef.value.style.setProperty('--q', v.toFixed(5))
    scroll.rise = v
  }, { time: 0.5 }),
]
let frame = 0

/** 两段动画此刻应该走到哪里 */
function measure() {
  const span = (from, to) => Math.min(Math.max((scrollY - from) / (to - from), 0), 1)
  const [heroEl, closingEl] = [heroRef.value, closingRef.value]
  pinned.value = getComputedStyle(heroEl.firstElementChild).position === 'sticky'
  const top = closingEl.getBoundingClientRect().top + scrollY
  const end = top + closingEl.offsetHeight - innerHeight
  if (pinned.value) return [span(0, heroEl.offsetHeight - innerHeight), span(top - innerHeight * 0.4, top + (end - top) * 0.8)]
  // 量外层而不是画布：画布要等挂载后才有。月亮是正方形，在外层的最上面
  const moon = heroEl.querySelector('.hero-moon').getBoundingClientRect()
  return [
    span(0, Math.max(moon.top + moon.width / 2 + scrollY - innerHeight * 0.35, 200)) * 0.6,
    span(end - innerHeight * 0.45, end),
  ]
}
function track() {
  cancelAnimationFrame(frame)
  frame = requestAnimationFrame(() => measure().forEach((v, i) => followers[i].to(v)))
}
onMounted(() => {
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) return
  window.addEventListener('scroll', track, { passive: true })
  window.addEventListener('resize', track, { passive: true })
  measure().forEach((v, i) => followers[i].jump(v))
})
onUnmounted(() => {
  window.removeEventListener('scroll', track)
  window.removeEventListener('resize', track)
  cancelAnimationFrame(frame)
  followers.forEach((f) => f.stop())
})
</script>

<template>
  <div class="home">
    <section ref="heroRef" class="hero" @pointermove="moveLight" @pointerleave="resetLight">
      <div class="pin">
        <StarField class="stars" />
        <div class="wrap hero-grid">
          <div class="hero-text">
            <h1 ref="titleRef" class="lit">{{ t(hero.title) }}</h1>
            <p class="lead">{{ t(hero.lead) }}</p>
            <div class="actions">
              <a class="btn primary" :href="recommended.url">
                {{ t({ zh: '下载 Moonward', en: 'Download Moonward' }) }}
                <span class="num">{{ stable.tag }}</span>
              </a>
              <a class="btn" :href="to('/download')">{{ t({ zh: '其他版本', en: 'Other builds' }) }}</a>
            </div>
            <p class="meta">
              Windows {{ archName }} · {{ formatSize(recommended.size) }} ·
              {{ channel === 'cnb' ? t({ zh: '国内线路 CNB', en: 'via CNB' }) : t({ zh: 'GitHub 线路', en: 'via GitHub' }) }} ·
              {{ formatDate(stable.publishedAt, isEn) }}
            </p>
          </div>
          <HeroMoon class="hero-moon" :scroll="scroll" :nearest="!pinned" />
        </div>
        <ul class="games" :aria-label="t({ zh: '支持的游戏', en: 'Supported games' })">
          <li v-for="(g, i) in hero.games" :key="g.id" :style="{ '--i': i }">
            <GameTile v-if="g.id" :game="g.id" /><span v-else class="plus" aria-hidden="true" />
            {{ t(g.name) }}
          </li>
        </ul>
      </div>
    </section>

    <section class="wrap features">
      <h2 class="lit">{{ t(cards.title) }}</h2>
      <FeatureCards />
    </section>

    <section class="tray" data-night>
      <div class="wrap tray-grid">
        <MoonDial />
        <div>
          <header class="head">
            <h2 class="lit">{{ t(tray.title) }}</h2>
            <p>{{ t(tray.lead) }}</p>
          </header>
          <dl>
            <div v-for="e in tray.events" :key="e.title.zh">
              <dt>
                <span class="num">{{ typeof e.time === 'string' ? e.time : t(e.time) }}</span>
                <span>{{ t(e.title) }}</span>
              </dt>
              <dd>{{ t(e.desc) }}</dd>
            </div>
          </dl>
          <p class="note">{{ t(tray.note) }}</p>
        </div>
      </div>
    </section>

    <section class="wrap more">
      <h2 class="lit">{{ t(more.title) }}</h2>
      <div class="more-list">
        <div v-for="g in featureGroups" :key="g.id" class="more-row">
          <h3>{{ t(g.name) }}</h3>
          <ul>
            <li v-for="f in g.items" :key="f.id">
              <a :href="`${to('/features')}#${f.id}`">{{ t(f.name) }}</a>
            </li>
          </ul>
        </div>
      </div>
      <a class="btn" :href="to('/features')">{{ t(more.all) }}</a>
    </section>

    <section ref="closingRef" class="closing" data-night>
      <div class="scene">
        <StarField class="sky" />
        <div class="moonrise" aria-hidden="true"><MoonCanvas night :angle="Math.PI" :warm="1 - scroll.rise" /></div>
        <div class="wrap">
          <h2 class="lit">{{ t(closing.title) }}</h2>
          <p>{{ t(closing.lead) }}</p>
          <div class="actions">
            <a class="btn primary" :href="recommended.url">
              {{ t({ zh: '下载 Moonward', en: 'Download Moonward' }) }}
              <span class="num">{{ stable.tag }}</span>
            </a>
            <a class="btn" href="https://github.com/TurmoilZoom/Moonward" target="_blank" rel="noreferrer">{{ t(closing.source) }}</a>
          </div>
          <p v-if="preview" class="meta">
            {{ t({ zh: '想先试新功能？', en: 'Want new features early?' }) }}
            <a :href="`${to('/download')}#preview`">{{ t({ zh: `预览版 ${preview.tag}`, en: `Preview ${preview.tag}` }) }}</a>
          </p>
        </div>
      </div>
    </section>
  </div>
</template>

<style scoped>
/* —— 首屏：白天是浅蓝天空和淡月，深色主题是夜空 —— */
.hero {
  position: relative;
  margin-top: calc(var(--vp-nav-height) * -1);
  padding: calc(var(--vp-nav-height) + 28px) 0 104px;
  background: linear-gradient(#84bbe6, #b4d8f0 46%, var(--mw-bg) 96%);
  --mw-ink-2: #30446a;
  /* 不能用 hidden，那会让里面的 sticky 失效 */
  overflow: clip;
}
.dark .hero {
  background: linear-gradient(#050914, #0a1429 58%, var(--mw-bg) 96%);
  --mw-ink-2: #a9bbd4;
}
.stars {
  position: absolute;
  inset: 0 0 auto;
  display: none;
}
.dark .stars {
  display: block;
}
.hero-grid {
  position: relative;
  display: grid;
  grid-template-columns: minmax(0, 7fr) minmax(0, 5fr);
  gap: 40px;
  align-items: center;
}
.hero-moon {
  width: 100%;
  max-width: 500px;
  justify-self: end;
}
h1 {
  margin: 0;
  font-size: clamp(2.6rem, 5.3vw, 4.9rem);
  line-height: 1.17;
  letter-spacing: -0.03em;
  font-weight: 700;
  word-break: keep-all;
  overflow-wrap: anywhere;
  text-wrap: balance;
}
.lead {
  margin: 22px 0 0;
  max-width: 30em;
  font-size: 18px;
  line-height: 1.75;
  color: var(--mw-ink-2);
}
.actions {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  margin-top: 32px;
}
.meta {
  margin: 14px 0 0;
  font-size: 14px;
  color: var(--mw-ink-2);
}
.meta a {
  color: var(--vp-c-brand-1);
  text-decoration: underline;
  text-underline-offset: 3px;
}
.games {
  position: relative;
  display: flex;
  flex-wrap: wrap;
  justify-content: center;
  gap: 22px 40px;
  margin: 56px 24px 0;
  padding: 0;
  list-style: none;
  font-size: 14px;
  font-weight: 600;
  text-align: center;
  white-space: nowrap;
}
.games li {
  display: grid;
  justify-items: center;
  gap: 9px;
}
.games .game-tile,
.plus {
  width: 60px;
  max-width: none;
  height: 60px;
  box-shadow: 0 10px 20px -8px rgb(12 28 60 / 0.6);
}
.plus {
  border-radius: 20%;
  background:
    linear-gradient(var(--mw-ink), var(--mw-ink)) 50% / 22px 2px no-repeat,
    linear-gradient(var(--mw-ink), var(--mw-ink)) 50% / 2px 22px no-repeat,
    rgb(255 255 255 / 0.36);
}
.dark .plus {
  background-color: rgb(160 190 235 / 0.2);
}

/*
 * 宽屏上首屏会停住一段：文字淡出，月亮走到中间变成满月，支持的游戏沿着轨道绕到它下面。
 * 动画都是暂停的，用负的延迟定在 --p 对应的那一刻；时长 1 秒就是停住的整段，0.32s 即其中的三成多。
 * 屏幕太矮、关了动画或没有脚本时，用上面的静态布局。
 */
@media (min-width: 861px) and (min-height: 620px) and (prefers-reduced-motion: no-preference) and (scripting: enabled) {
  .hero {
    --p: 0;
    height: 250vh;
    padding: 0;
    background: linear-gradient(#84bbe6, #a5cfed 62%, #b4d8f0 84%, var(--mw-bg));
  }
  .dark .hero {
    background: linear-gradient(#050914, #0a1429 70%, var(--mw-bg));
  }
  .pin {
    --m: min(500px, 37cqw, 56vh);
    --cy: calc(50vh + 6px);
    --r: calc(var(--m) / 2 + 60px);
    position: sticky;
    top: 0;
    height: 100vh;
    container-type: inline-size;
    overflow: clip;
  }
  .hero-grid {
    height: 100%;
    padding-top: var(--vp-nav-height);
  }
  .hero-text {
    animation: leave 0.32s linear calc((0.02 - var(--p)) * 1s) both paused;
  }
  .hero-moon {
    position: absolute;
    top: calc(var(--cy) - var(--m) / 2);
    right: 0;
    width: var(--m);
    animation: center 0.52s ease-in-out calc((0.06 - var(--p)) * 1s) both paused;
  }
  .games {
    position: absolute;
    left: 50%;
    top: var(--cy);
    margin: 0;
  }
  /* 轨道 */
  .games::before {
    content: '';
    position: absolute;
    inset: calc(var(--r) * -1);
    border-radius: 50%;
    border: 1px solid color-mix(in srgb, var(--mw-ink) 30%, transparent);
    mask: linear-gradient(transparent 46%, #000 62%);
    animation: show 0.16s linear calc((0.5 - var(--p)) * 1s) both paused;
  }
  .games li {
    --a: calc(165deg - var(--i) * 30deg + var(--orbit-offset));
    position: absolute;
    left: 0;
    top: 0;
    transform: translate(-50%, -30px) translate(calc(cos(var(--a)) * var(--r)), calc(sin(var(--a)) * var(--r)));
    animation: orbit 0.24s ease-out calc((0.5 + var(--i) * 0.03 - var(--p)) * 1s) both paused;
  }
}
@property --orbit-offset {
  syntax: '<angle>';
  inherits: false;
  initial-value: 0deg;
}
@keyframes leave {
  to { opacity: 0; translate: 0 -90px; visibility: hidden; }
}
@keyframes center {
  to { translate: calc((min(1240px, 100cqw - 48px) - var(--m)) / -2); }
}
@keyframes show {
  from { opacity: 0; }
}
/* Firefox 在自定义角度的关键帧里遇到 var() 会跳变，因此只对固定的角度偏移量做插值。 */
@keyframes orbit {
  from { --orbit-offset: -80deg; opacity: 0; }
  40% { opacity: 1; }
  to { --orbit-offset: 0deg; }
}

/* —— 通用段落 —— */
.head {
  max-width: 40em;
}
h2 {
  margin: 0;
  font-size: clamp(1.9rem, 3.5vw, 3.1rem);
  line-height: 1.24;
  letter-spacing: -0.02em;
  font-weight: 700;
  word-break: keep-all;
  overflow-wrap: anywhere;
  text-wrap: balance;
}
.head p {
  margin: 14px 0 0;
  font-size: 17px;
  line-height: 1.75;
  color: var(--mw-ink-2);
}
.features,
.more {
  padding-top: 112px;
  padding-bottom: 112px;
}
/* —— 托盘：两种主题下都是夜里 —— */
.tray {
  padding: 112px 0;
  background: linear-gradient(#050914, #0d1a35);
  color: var(--mw-moon);
}
.tray-grid {
  display: grid;
  grid-template-columns: minmax(0, 5fr) minmax(0, 7fr);
  gap: 88px;
  align-items: center;
}
.tray .head p,
.tray dd,
.tray .note {
  color: rgb(240 255 255 / 0.78);
}
dl {
  margin: 36px 0 0;
}
dl > div {
  display: grid;
  grid-template-columns: 13em 1fr;
  gap: 4px 24px;
  padding: 18px 0;
  border-top: 1px solid rgb(240 255 255 / 0.16);
}
dt {
  display: flex;
  font-size: 18px;
  font-weight: 600;
}
dt .num {
  flex: none;
  min-width: 4em;
  color: var(--mw-amber);
}
dd {
  margin: 0;
  font-size: 15px;
  line-height: 1.7;
}
.note {
  margin: 18px 0 0;
  font-size: 13.5px;
}

/* —— 其余功能 —— */
.more-list {
  margin: 36px 0 32px;
}
.more-row {
  display: grid;
  grid-template-columns: 10em 1fr;
  gap: 8px 24px;
  padding: 18px 0;
  border-top: 1px solid var(--mw-line);
}
.more-row h3 {
  margin: 0;
  font-size: 16px;
  font-weight: 600;
  line-height: 1.8;
}
.more-row ul {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 26px;
  margin: 0;
  padding: 0;
  list-style: none;
}
.more-row a {
  font-size: 16px;
  line-height: 1.8;
  color: var(--mw-ink-2);
}
.more-row a:hover {
  color: var(--vp-c-brand-1);
  text-decoration: underline;
  text-underline-offset: 4px;
}

/* —— 收尾：月亮从地平线后面升起，越升越亮，两种主题下都是夜里 —— */
.closing {
  --mw-ink: #ebf7fa;
  --mw-ink-2: rgb(225 236 246 / 0.82);
  --mw-line: rgb(240 255 255 / 0.14);
  --mw-line-strong: rgb(240 255 255 / 0.34);
  --vp-c-brand-1: #a5d8ec;
  background: #04070e;
  color: var(--mw-ink);
}
.scene {
  /* 月亮的直径，和露出地平线的高度 */
  --m: min(1040px, 130vw);
  --cap: calc(var(--m) * 0.36);
  position: relative;
  padding: 112px 0 calc(var(--cap) + 56px);
  background: linear-gradient(#050914, #0d1a35 72%, #142549);
  overflow: clip;
  text-align: center;
}
.sky {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
}
.moonrise {
  position: absolute;
  left: calc(50% - var(--m) / 2);
  top: calc(100% - var(--cap));
  width: var(--m);
  translate: 0 calc((1 - var(--q, 1)) * (var(--cap) + 24px));
}
/* 地平线附近的雾气，也让月亮的切口融进页脚 */
.scene::after {
  content: '';
  position: absolute;
  inset: auto 0 0;
  height: 34%;
  background: linear-gradient(transparent, rgb(4 7 14 / 0.62) 62%, #04070e);
  pointer-events: none;
}
/* 宽屏上画面先停住，月亮再升起来 */
@media (min-width: 861px) and (min-height: 620px) and (prefers-reduced-motion: no-preference) and (scripting: enabled) {
  .closing {
    height: 175vh;
  }
  .scene {
    --m: min(1040px, 84vw);
    --cap: calc(100vh - max(58vh, 456px));
    position: sticky;
    top: 0;
    height: 100vh;
    padding: max(15vh, 104px) 0 0;
  }
}
.closing .wrap {
  position: relative;
  z-index: 1;
}
.closing h2,
.closing p {
  margin-inline: auto;
}
/* 标题的光从下面升起的月亮照过来 */
.closing h2 {
  --lx: 50%;
  --ly: 100%;
}
.closing p {
  max-width: 32em;
  margin-top: 18px;
  font-size: 17px;
  line-height: 1.75;
  color: var(--mw-ink-2);
}
.closing .actions {
  justify-content: center;
}
.closing .meta {
  font-size: 14px;
}
.closing .btn.primary {
  background: #f0ffff;
  color: #142341;
}

@media (max-width: 1080px) {
  .tray-grid { gap: 48px; }
  dl > div { grid-template-columns: 1fr; }
}
@media (max-width: 860px) {
  .hero { padding-bottom: 64px; }
  .hero-grid,
  .tray-grid { grid-template-columns: minmax(0, 1fr); }
  .hero-grid { gap: 28px; }
  .hero-moon { max-width: min(400px, 82vw); justify-self: center; }
  .features, .more { padding-top: 72px; padding-bottom: 72px; }
  .tray { padding: 72px 0; }
  .dial { max-width: 340px; margin-inline: auto; }
  .lead, .head p { font-size: 16px; }
  .scene { padding-top: 80px; }
}
@media (max-width: 560px) {
  .more-row { grid-template-columns: 1fr; }
  .games { display: grid; grid-template-columns: repeat(3, 1fr); gap: 22px 8px; margin-top: 40px; font-size: 13px; }
}
</style>
