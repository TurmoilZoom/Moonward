<script setup>
/**
 * 启动链接卡片：链接本身就是画面，带下划线的三段点一下就翻到下一个值。
 * 「打开」是真的链接，装了 Moonward 的电脑会直接启动游戏。
 */
import { computed, nextTick, onUnmounted, reactive, ref } from 'vue'
import { link as copy, linkGames, linkProfiles, linkServers } from '../content/home'
import { useT } from '../lib/i18n'
import { play } from '../lib/motion'

const { t } = useT()
const picked = reactive({ game: 0, server: 0, profile: 0 })
const game = computed(() => linkGames[picked.game])
const server = computed(() => game.value.servers[picked.server])
const profile = computed(() => linkProfiles[picked.profile])

/** 可以换的三段，text 是链接里的原文 */
const parts = computed(() => [
  { id: 'game', text: game.value.id, name: game.value.name },
  { id: 'server', text: `_${server.value}`, name: linkServers[server.value] },
  { id: 'profile', text: `?profile=${profile.value.id}`, name: profile.value.name },
])
const url = computed(() => `moonward://startgame/${parts.value.map((p) => p.text).join('')}`)

function step(id) {
  const { length } = { game: linkGames, server: game.value.servers, profile: linkProfiles }[id]
  picked[id] = (picked[id] + 1) % length
  // 崩坏3 没有 B 服
  if (picked.server >= game.value.servers.length) picked.server = 0
}

/** 旧的往上翻走，新的从下面翻上来 */
async function swap(id, e) {
  const part = e.currentTarget
  const text = part.firstElementChild
  await play(text, [{ translate: '0 0', opacity: 1 }, { translate: '0 -60%', opacity: 0 }], { duration: 120, easing: 'ease-in' })
  const before = part.offsetWidth
  step(id)
  await nextTick()
  if (!part.isConnected) return
  play(part, [{ width: `${before}px` }, { width: `${part.offsetWidth}px` }], { duration: 220, easing: 'ease-out' })
  play(text, [{ translate: '0 60%', opacity: 0 }, { translate: '0 0', opacity: 1 }], { duration: 220, easing: 'ease-out' })
}

const copied = ref(false)
let timer = 0
async function copyLink() {
  try {
    await navigator.clipboard.writeText(url.value)
    copied.value = true
    clearTimeout(timer)
    timer = setTimeout(() => (copied.value = false), 1800)
  } catch {
    /* 剪贴板不可用时，还可以在「打开」上右键复制链接 */
  }
}
onUnmounted(() => clearTimeout(timer))
</script>

<template>
  <article>
    <div class="text">
      <h3>{{ t(copy.title) }}</h3>
      <p>{{ t(copy.desc) }}</p>
    </div>
    <div class="link">
      <span class="fixed">moonward://<wbr />startgame/</span><wbr />
      <button
        v-for="p in parts"
        :key="p.id"
        type="button"
        :aria-label="t(copy.change(t(copy.fields[p.id]), t(p.name)))"
        @click="swap(p.id, $event)"
      >
        <span>{{ p.text }}</span>
      </button>
    </div>
    <div class="acts">
      <a :href="url">{{ t(copy.open) }}</a>
      <button type="button" @click="copyLink">{{ t(copied ? copy.copied : copy.copy) }}</button>
    </div>
    <p class="visually-hidden" role="status">{{ url }}</p>
  </article>
</template>

<style scoped>
article {
  container-type: inline-size;
}
.link {
  display: flex;
  flex-wrap: wrap;
  font: 500 clamp(17px, 3.35cqi, 23px) / 1.9 var(--vp-font-family-mono);
  /* 「://」不要连成一个字形 */
  font-variant-ligatures: none;
  color: var(--mw-ink);
}
.fixed {
  color: var(--mw-ink-2);
}
.link button {
  overflow: hidden;
  white-space: nowrap;
  font: inherit;
  box-shadow: inset 0 -2px var(--accent);
  transition: background-color 0.15s;
}
.link button + button {
  margin-left: 3px;
}
.link button:hover {
  background: var(--faint);
}
.link button span {
  display: block;
}
.acts {
  display: flex;
  align-items: center;
  gap: 8px;
}
.acts > * {
  padding: 7px 20px;
  border-radius: 19px;
  font-size: 15px;
  font-weight: 600;
  line-height: 24px;
  transition: background-color 0.15s;
}
.acts a {
  background: var(--act);
  color: var(--act-ink);
}
.acts a:hover {
  background: var(--act-hover);
}
.acts button:hover {
  background: var(--faint);
}
/* 窄屏上固定的开头单独一行，能换的三段连在一起 */
@media (max-width: 640px) {
  .fixed { flex-basis: 100%; }
}
</style>
