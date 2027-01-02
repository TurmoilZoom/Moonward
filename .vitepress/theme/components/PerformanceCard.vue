<script setup>
/** 性能监控卡片：一条一直往左走的帧率曲线，上面的数字读的就是曲线最右端。 */
import { onMounted, onUnmounted, ref } from 'vue'
import { cards } from '../content/home'
import { useT } from '../lib/i18n'
import { isStill } from '../lib/motion'

const { t } = useT()
const copy = cards.performance

/** 画布 800×90，纵向一格是 1 帧；每个采样占 STEP 宽，曲线画到 END 为止 */
const STEP = 800 / 80
const END = 752
const HEIGHT = 90
/** 每秒几个采样 */
const PACE = 6

/** 第 i 个采样的帧率：几个正弦叠加出来的起伏，每隔 39 个左右掉一次帧。同样的 i 总是一样，服务端和浏览器画出来一致 */
function fpsAt(i) {
  const fps = 117 - Math.sin(i * 0.9) * 3 - Math.sin(i * 0.37 + 1) * 5 - Math.sin(i * 2.3) * 2
  const at = 31 + Math.round((i - 31) / 39) * 39
  return fps - Math.max(0, 34 - Math.abs(i - at) * 13)
}
/** 两个采样之间按直线取 */
function read(x) {
  const i = Math.floor(x)
  return fpsAt(i) + (fpsAt(i + 1) - fpsAt(i)) * (x - i)
}
const y = (fps) => 142 - fps
/** 最右端是 head 时，曲线的各个点 */
function curve(head) {
  const points = []
  for (let i = Math.floor(head - END / STEP); i < head; i++) points.push(`${(END - (head - i) * STEP).toFixed(1)},${y(fpsAt(i)).toFixed(1)}`)
  points.push(`${END},${y(read(head)).toFixed(1)}`)
  return points.join(' ')
}

/** 曲线最右端是第几个采样 */
let head = 96
const first = curve(head)
const fps = ref(Math.round(read(head)))
const heat = ref(copy.temperature)
const chartRef = ref(null)
const lineRef = ref(null)
const nowRef = ref(null)
const top = (v) => `${(y(v) / HEIGHT) * 100}%`

let frame = 0
let last = 0
let wrote = 0
function run(now) {
  frame = requestAnimationFrame(run)
  head += Math.min((now - last) / 1000, 0.05) * PACE
  last = now
  lineRef.value.setAttribute('points', curve(head))
  nowRef.value.style.top = top(read(head))
  // 数字换得太快看不清
  if (now - wrote < 300) return
  wrote = now
  fps.value = Math.round(read(head))
  heat.value = Math.round(copy.temperature + Math.sin(head * 0.045) * 1.8)
}

let visible = null
onMounted(() => {
  if (isStill()) return
  // 看不见时停下
  visible = new IntersectionObserver((entries) => {
    cancelAnimationFrame(frame)
    if (!entries.at(-1).isIntersecting) return
    last = performance.now()
    frame = requestAnimationFrame(run)
  })
  visible.observe(chartRef.value)
})
onUnmounted(() => {
  visible?.disconnect()
  cancelAnimationFrame(frame)
})
</script>

<template>
  <article>
    <div class="text">
      <h3>{{ t(copy.title) }}</h3>
      <p>{{ t(copy.desc) }}</p>
    </div>
    <div aria-hidden="true">
      <p class="now"><b class="num">{{ fps }}</b>FPS<span>GPU {{ heat }} °C</span></p>
      <div ref="chartRef" class="chart">
        <svg :viewBox="`0 0 800 ${HEIGHT}`" preserveAspectRatio="none"><polyline ref="lineRef" :points="first" /></svg>
        <i ref="nowRef" :style="{ left: `${END / 8}%`, top: top(read(96)) }" />
      </div>
    </div>
  </article>
</template>

<style scoped>
.now {
  display: flex;
  align-items: baseline;
  gap: 8px;
  margin: 0 0 20px;
  font-size: 15px;
  line-height: 24px;
  color: var(--mw-ink-2);
}
.now b {
  font-size: 72px;
  font-weight: 400;
  line-height: 0.9;
  letter-spacing: -0.03em;
  color: var(--mw-ink);
}
.now span {
  margin-left: auto;
}
/* 曲线贴着卡片的左右两边 */
.chart {
  position: relative;
  height: 90px;
  margin-inline: calc(-1 * var(--pad));
}
svg {
  display: block;
  width: 100%;
  height: 100%;
  overflow: visible;
}
polyline {
  fill: none;
  stroke: var(--mw-ink);
  stroke-width: 2;
  stroke-linejoin: round;
  vector-effect: non-scaling-stroke;
}
i {
  position: absolute;
  width: 12px;
  height: 12px;
  margin: -6px;
  border-radius: 50%;
  background: var(--accent);
}
</style>
