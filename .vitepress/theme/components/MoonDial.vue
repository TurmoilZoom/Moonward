<script setup>
import { computed, onMounted, onUnmounted, ref } from 'vue'
import moon from '../assets/moon-full.webp'
import { useT } from '../lib/i18n'

/** 月亮当 24 小时表盘：0 点在正上方，顺时针走。指针是访客此刻对应的北京时间。 */
const { t } = useT()
const ticks = Array.from({ length: 24 }, (_, h) => h)
const marks = [
  { hour: 0, label: { zh: '签到', en: 'Check-in' } },
  { hour: 4, label: { zh: '领时长', en: 'Free time' } },
]

/** 北京时间当天已过的分钟数；服务端渲染时为 null，避免两端内容不一致 */
const minutes = ref(null)
let timer = 0

function tick() {
  const now = new Date()
  minutes.value = (now.getUTCHours() * 60 + now.getUTCMinutes() + 480) % 1440
}

onMounted(() => {
  tick()
  timer = setInterval(tick, 15000)
})
onUnmounted(() => clearInterval(timer))

/** 角度 → 坐标；圆心 200,200 */
function at(hour, r) {
  const a = (hour / 24) * Math.PI * 2 - Math.PI / 2
  return { x: +(200 + Math.cos(a) * r).toFixed(2), y: +(200 + Math.sin(a) * r).toFixed(2) }
}

const hand = computed(() => (minutes.value === null ? null : at(minutes.value / 60, 166)))

const status = computed(() => {
  if (minutes.value === null) return ''
  const p = (n) => String(n).padStart(2, '0')
  const clock = `${p(Math.floor(minutes.value / 60))}:${p(minutes.value % 60)}`
  const left = 1440 - minutes.value
  const h = Math.floor(left / 60)
  const m = left % 60
  return t({
    zh: `现在是北京时间 ${clock}，${h ? `${h} 小时 ` : ''}${m} 分钟后开始新一天的签到`,
    en: `It is ${clock} in UTC+8. The next check-in day starts in ${h ? `${h} h ` : ''}${m} min`,
  })
})
</script>

<template>
  <figure class="dial">
    <svg viewBox="0 0 400 400" role="img" :aria-label="t({ zh: '24 小时表盘，标出 0 点签到和 4 点领取云游戏时长', en: '24-hour dial marking check-in at 0:00 and cloud time at 4:00' })">
      <image class="moon" :href="moon" x="42" y="42" width="316" height="316" />
      <circle class="shade" cx="200" cy="200" r="158" />
      <g class="ticks">
        <line
          v-for="h in ticks"
          :key="h"
          :x1="at(h, h % 6 ? 181 : 175).x"
          :y1="at(h, h % 6 ? 181 : 175).y"
          :x2="at(h, 190).x"
          :y2="at(h, 190).y"
          :class="{ major: h % 6 === 0 }"
        />
      </g>
      <g class="numbers">
        <text v-for="h in [6, 12, 18]" :key="h" :x="at(h, 134).x" :y="at(h, 134).y + 7">{{ h }}</text>
      </g>
      <g v-if="hand">
        <line class="hand" x1="200" y1="200" :x2="hand.x" :y2="hand.y" />
        <circle class="hub" cx="200" cy="200" r="7" />
      </g>
      <g v-for="m in marks" :key="m.hour" class="mark">
        <circle :cx="at(m.hour, 182).x" :cy="at(m.hour, 182).y" r="9" />
        <text :x="at(m.hour, 132).x" :y="at(m.hour, 132).y + 6">{{ t(m.label) }}</text>
      </g>
    </svg>
    <figcaption aria-live="off">{{ status }}&nbsp;</figcaption>
  </figure>
</template>

<style scoped>
.dial {
  margin: 0;
}
svg {
  display: block;
  width: 100%;
  height: auto;
}
.shade {
  fill: rgb(9 16 34 / 0.34);
}
.ticks line {
  stroke: rgb(240 255 255 / 0.42);
  stroke-width: 1.5;
  stroke-linecap: round;
}
.ticks .major {
  stroke: #f0ffff;
  stroke-width: 2.5;
}
text {
  fill: #fff;
  paint-order: stroke;
  stroke: rgb(9 16 34 / 0.72);
  stroke-width: 5;
  stroke-linejoin: round;
  text-anchor: middle;
  font-size: 19px;
  font-family: var(--mw-font-display);
}
.mark circle {
  fill: var(--mw-amber);
}
.mark text {
  font-size: 16px;
  font-weight: 600;
}
.hand {
  stroke: var(--mw-amber);
  stroke-width: 3;
  stroke-linecap: round;
}
.hub {
  fill: var(--mw-amber);
  stroke: #0a1226;
  stroke-width: 3;
}
figcaption {
  margin-top: 18px;
  text-align: center;
  font-size: 14px;
  color: rgb(240 255 255 / 0.78);
}
</style>
