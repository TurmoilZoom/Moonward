<script setup>
/**
 * 抽卡卡片：一轮月亮就是离保底的距离，抽得越多越圆，满月是 90 抽保底。
 * 点按钮再抽十次，出了五星就从新月重新开始。
 */
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { cards } from '../content/home'
import { useT } from '../lib/i18n'
import { isStill, onSeen, pause, tween } from '../lib/motion'

const { t } = useT()
const copy = cards.gacha
const PITY = 90
/** 月亮的半径，画布是 100×100 */
const R = 50

const cardRef = ref(null)
/** 已抽次数，动画途中有小数 */
const pulled = ref(copy.pulled)
/** 正停在出五星的那一刻 */
const hit = ref(false)
const busy = ref(false)
/** 动画停下后的结果，读给屏幕阅读器 */
const report = ref('')

const count = computed(() => Math.round(pulled.value))
const note = computed(() => t(hit.value ? copy.hit : copy.left(PITY - count.value)))
/** 亮的那部分：右边是月亮的边缘，左边是明暗交界线，随次数从右推到左 */
const lit = computed(() => {
  const k = Math.min(pulled.value / PITY, 1)
  return `M50 0A${R} ${R} 0 0 1 50 100A${(Math.abs(1 - 2 * k) * R).toFixed(2)} ${R} 0 0 ${k < 0.5 ? 0 : 1} 50 0Z`
})

/** 下一个五星在第几抽：前 73 抽概率很低，之后每抽多一截，第 90 抽必出 */
function roll() {
  for (let k = 1; k < PITY; k++) if (Math.random() < 0.006 + Math.max(0, k - 73) * 0.06) return k
  return PITY
}
let next = copy.first

/** 月亮走到第 to 抽 */
const wax = (to, ms) => tween(pulled.value, to, ms, (v) => (pulled.value = v))

async function pull() {
  if (busy.value) return
  busy.value = true
  let to = count.value + 10
  if (to >= next) {
    await wax(next, 700)
    hit.value = true
    // 减少动画时也要留出看清的时间
    await new Promise((done) => setTimeout(done, 1500))
    to -= next
    next = roll()
    hit.value = false
    await wax(0, 500)
  }
  // 连着两个五星离得很近时，这次先停在它前面
  await wax(Math.min(to, next - 1), 700)
  report.value = `${count.value} ${note.value}`
  busy.value = false
}

let stop = () => {}
onMounted(() => {
  // 还没滚到的从新月开始，滚到了再变圆
  if (isStill() || cardRef.value.getBoundingClientRect().top < innerHeight) return
  pulled.value = 0
  busy.value = true
  stop = onSeen(cardRef.value, async () => {
    await pause(250)
    await wax(copy.pulled, 1500)
    busy.value = false
  })
})
onUnmounted(() => stop())
</script>

<template>
  <article ref="cardRef">
    <div class="text">
      <h3>{{ t(copy.title) }}</h3>
      <p>{{ t(copy.desc) }}</p>
    </div>
    <div class="row">
      <div>
        <p class="count"><b class="num">{{ count }}</b>{{ note }}</p>
        <button type="button" :aria-disabled="busy" @click="pull">{{ t(copy.pull) }}</button>
      </div>
      <svg viewBox="0 0 100 100" :class="{ hit }" aria-hidden="true">
        <circle cx="50" cy="50" r="50" />
        <path :d="lit" />
      </svg>
    </div>
    <p class="visually-hidden" role="status">{{ report }}</p>
  </article>
</template>

<style scoped>
svg {
  flex: 0 1 190px;
  min-width: 0;
  overflow: visible;
}
circle {
  fill: var(--faint);
}
path {
  fill: var(--spot);
  transition: fill 0.3s;
}
.hit path {
  fill: var(--accent);
}
@media (max-width: 640px) {
  svg { flex-basis: 140px; }
}
</style>
