<script setup>
/**
 * 首屏的月亮：默认是访客此刻的月相，拖滑块可以看前后半个月。
 * 往下滚时月相跟着走，最后正好是满月。
 * 指着月亮时描出月面阴影里的玉兔，也就是 Logo 的来历。
 */
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { createFollower } from '../lib/follow'
import { useT } from '../lib/i18n'
import { daysToFull, daysToNearestFull, moonPhase } from '../lib/moon'
import MoonCanvas from './MoonCanvas.vue'

const props = defineProps({
  /** 首页的滚动状态，moon 是月相走了多少，0～1。传对象而不是数值，每帧变化时首页不用跟着重新渲染 */
  scroll: { type: Object, required: true },
  /** 走到最近的满月，不经过新月。窄屏上月亮直接滚过去，中途变暗会像是空了一块 */
  nearest: { type: Boolean, default: false },
})
const { t, isEn } = useT()
/** 服务端不知道访客的时间，挂载后再取，避免两端内容不一致 */
const now = ref(0)
/** 滑块的位置，和月亮实际走到的位置；后者平滑地跟着前者 */
const wanted = ref(0)
const offset = ref(0)
const follower = createFollower((v) => (offset.value = v), { time: 0.16, precision: 0.01 })
let still = false
onMounted(() => {
  now.value = Date.now()
  still = matchMedia('(prefers-reduced-motion: reduce)').matches
})
onUnmounted(() => follower.stop())
watch(wanted, (v) => (still ? follower.jump(v) : follower.to(v)))

/** 从滑块选中的那天到满月相隔几天 */
const ahead = computed(() => (now.value ? (props.nearest ? daysToNearestFull : daysToFull)(now.value + offset.value * 86400000) : 0))
const days = computed(() => offset.value + ahead.value * props.scroll.moon)
const time = computed(() => now.value + days.value * 86400000)
const phase = computed(() => moonPhase(time.value))
const date = computed(() =>
  days.value === 0
    ? t({ zh: '今晚的月亮', en: 'Tonight’s moon' })
    : new Intl.DateTimeFormat(isEn.value ? 'en-US' : 'zh-CN', { month: isEn.value ? 'short' : 'long', day: 'numeric' }).format(time.value),
)
const summary = computed(() => `${t(phase.value.name)} ${Math.round(phase.value.lit * 100)}%`)
</script>

<template>
  <div class="hero-moon">
    <div class="disc" :style="{ '--lit': now ? phase.lit.toFixed(3) : 1 }">
      <MoonCanvas v-if="now" :angle="phase.angle" />
      <svg class="rabbit" viewBox="0 0 1000 1000" aria-hidden="true">
        <path pathLength="1" d="M655 470C632 430 640 372 690 352C742 332 800 356 818 402C830 434 822 470 800 492C836 508 884 520 912 566C932 600 920 640 894 640C860 640 834 588 790 548" />
        <path pathLength="1" d="M790 548C812 590 822 640 800 668C782 690 752 682 742 652C732 620 736 570 716 530C694 526 672 502 655 470" />
        <path pathLength="1" d="M655 470C620 440 560 430 520 400C470 372 440 330 380 330C300 330 262 380 214 430C176 470 170 540 206 570C250 600 300 560 344 520" />
        <path pathLength="1" d="M690 352C668 300 700 250 676 214C640 170 580 196 540 250C500 200 440 130 350 130C230 130 120 230 92 360C72 460 90 560 150 606" />
      </svg>
    </div>
    <div class="dial">
      <p><span>{{ date }}</span><span class="num">{{ now ? summary : '' }}&nbsp;</span></p>
      <input v-model.number="wanted" type="range" min="-15" max="15" step="any" :aria-label="t({ zh: '查看前后半个月的月相', en: 'See the phase up to 15 days either way' })" :aria-valuetext="`${date}，${summary}`" @dblclick="wanted = 0" />
    </div>
  </div>
</template>

<style scoped>
.disc {
  position: relative;
  /* 画布挂载后才有，先占好位置 */
  aspect-ratio: 1;
  isolation: isolate;
}
/* 夜里月亮周围有一圈很淡的光，越圆越亮；白天没有。要垫在月亮后面，否则暗面会发灰 */
.dark .disc::before {
  content: '';
  position: absolute;
  z-index: -1;
  inset: -34%;
  opacity: calc(0.12 + var(--lit) * 0.88);
  background: radial-gradient(closest-side, rgb(196 214 240 / 0.17) 55%, rgb(150 180 225 / 0.07) 72%, transparent);
}
.rabbit {
  position: absolute;
  inset: 0;
  width: 100%;
  fill: none;
  stroke: #ffdc9b;
  stroke-width: 3.5;
  stroke-linecap: round;
  stroke-dasharray: 1;
  stroke-dashoffset: 1;
  opacity: 0;
  transition: stroke-dashoffset 1.3s cubic-bezier(0.5, 0, 0.2, 1), opacity 0.4s;
}
@media (hover: hover) {
  .disc:hover .rabbit { opacity: 0.95; stroke-dashoffset: 0; }
}
.dial {
  position: relative;
  width: 280px;
  max-width: 100%;
  margin: 18px auto 0;
  color: var(--mw-ink);
  font-size: 13.5px;
}
.dial p {
  display: flex;
  justify-content: space-between;
  align-items: baseline;
  margin: 0;
  white-space: nowrap;
}
.dial .num {
  font-size: 15px;
}
/* 滑轨画成三十天的刻度，中间是今天 */
input {
  appearance: none;
  display: block;
  width: 100%;
  height: 26px;
  margin: 2px 0 0;
  background:
    linear-gradient(var(--mw-ink), var(--mw-ink)) 50% 50% / 1px 14px no-repeat,
    repeating-linear-gradient(90deg, var(--mw-ink-2) 0 1px, transparent 1px calc((100% - 1px) / 30)) 0 50% / 100% 6px no-repeat;
  cursor: grab;
}
input:active {
  cursor: grabbing;
}
input::-webkit-slider-thumb {
  appearance: none;
  width: 3px;
  height: 22px;
  border-radius: 2px;
  background: var(--mw-amber);
  box-shadow: 0 0 0 5px transparent;
}
input::-moz-range-thumb {
  width: 3px;
  height: 22px;
  border: 0;
  border-radius: 2px;
  background: var(--mw-amber);
}
/* 往下滚时先收起滑轨，月亮走到中间后日期也让出来，给游戏图标 */
@media (min-width: 861px) and (min-height: 620px) and (prefers-reduced-motion: no-preference) and (scripting: enabled) {
  input {
    animation: hide 0.14s linear calc(var(--p) * -1s) both paused;
  }
  .dial {
    animation: hide 0.1s linear calc((0.5 - var(--p)) * 1s) both paused;
  }
}
@keyframes hide {
  to { opacity: 0; visibility: hidden; }
}
@media (prefers-reduced-motion: reduce) {
  .rabbit { transition: opacity 0.2s; }
}
</style>
