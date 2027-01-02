<script setup>
/**
 * 多区服共用文件卡片：两块是两个区服的游戏文件。共用时下面那块并进上面，空出来的位置写着省了多少。
 * 点按钮在「共用」和「分开」之间切换。
 */
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { cards } from '../content/home'
import { useT } from '../lib/i18n'
import { isStill, onSeen, pause, tween } from '../lib/motion'

const { t } = useT()
const copy = cards.share
const cardRef = ref(null)
const shared = ref(true)
/** 总大小，动画途中有小数 */
const total = ref(copy.shared)
/** 两个名字合在一起 */
const both = computed(() => copy.servers.map((s) => t(s)).join(' + '))

/** 每次切换加一；中途又点了，前一次的计数就不再写进来 */
let turn = 0
function set(on) {
  const mine = ++turn
  shared.value = on
  tween(total.value, on ? copy.shared : copy.apart, 800, (v) => mine === turn && (total.value = v))
}

let stop = () => {}
onMounted(() => {
  // 还没滚到的先分开放，滚到了再合起来
  if (isStill() || cardRef.value.getBoundingClientRect().top < innerHeight) return
  shared.value = false
  total.value = copy.apart
  stop = onSeen(cardRef.value, async () => {
    await pause(900)
    if (turn === 0) set(true)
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
        <p class="count"><b class="num">{{ Math.round(total) }}<small>GB</small></b>{{ t(copy.total) }}</p>
        <button type="button" @click="set(!shared)">{{ t(shared ? copy.split : copy.join) }}</button>
      </div>
      <div class="files" :class="{ shared }" aria-hidden="true">
        <span class="free">{{ t(copy.saved(copy.apart - copy.shared)) }}</span>
        <span class="moving">{{ t(copy.servers[1]) }}</span>
        <span>{{ shared ? both : t(copy.servers[0]) }}</span>
      </div>
    </div>
    <p class="visually-hidden" role="status">{{ shared ? both : copy.servers.map((s) => t(s)).join(t({ zh: '、', en: ', ' })) }} {{ shared ? copy.shared : copy.apart }} GB</p>
  </article>
</template>

<style scoped>
small {
  margin-left: 6px;
  font-size: 22px;
  letter-spacing: 0;
}
.files {
  --h: 90px;
  position: relative;
  flex: 0 1 190px;
  height: calc(var(--h) * 2 + 10px);
}
.files span {
  position: absolute;
  inset: 0 0 auto;
  display: grid;
  place-items: center;
  height: var(--h);
  padding: 0 6px;
  text-align: center;
  line-height: 1.35;
  border-radius: 16px;
  background: var(--spot);
  font-size: 15px;
  font-weight: 600;
  color: var(--mw-rabbit);
}
.files .moving {
  top: calc(var(--h) + 10px);
  transition: translate 0.7s cubic-bezier(0.6, 0, 0.2, 1);
}
.shared .moving {
  translate: 0 calc(-1 * var(--h) - 10px);
}
/* 腾出来的地方 */
.files .free {
  top: calc(var(--h) + 10px);
  background: var(--faint);
  font-weight: 400;
  color: var(--mw-ink-2);
}
@media (max-width: 640px) {
  .files { --h: 66px; flex-basis: 136px; }
  .files span { border-radius: 13px; font-size: 14px; }
}
/* 两列排不宽裕时，还有小屏手机上，数字小一号 */
@media (max-width: 400px), (min-width: 861px) and (max-width: 980px) {
  article.share .row .count b { font-size: 56px; }
  small { margin-left: 4px; font-size: 18px; }
  .files span { font-size: 13px; }
}
@media (prefers-reduced-motion: reduce) {
  .files .moving { transition: none; }
}
</style>
