<script setup>
/** 启动配置卡片：一个图标是一套配置。点哪个，哪个跳一下，下面写出这一套存了什么。 */
import { computed, ref } from 'vue'
import { cards, hero } from '../content/home'
import { useT } from '../lib/i18n'
import { play } from '../lib/motion'
import GameTile from './GameTile.vue'

const { t } = useT()
const copy = cards.setups
const picked = ref(0)
const kept = computed(() => {
  const { account, args, program } = copy.icons[picked.value]
  return [account, args, program].map((v) => t(v)).join(' · ')
})
const gameName = (s) => t(hero.games.find((g) => g.id === s.game).name)

function start(i, e) {
  picked.value = i
  play(
    e.currentTarget.querySelector('.game-tile'),
    [
      { translate: '0 0', easing: 'cubic-bezier(.2,.7,.4,1)' },
      { translate: '0 -18px', offset: 0.4, easing: 'cubic-bezier(.6,0,.8,.3)' },
      { translate: '0 0', offset: 0.75 },
      { translate: '0 -4px', offset: 0.87 },
      { translate: '0 0' },
    ],
    { duration: 560 },
  )
}
</script>

<template>
  <article>
    <div class="text">
      <h3>{{ t(copy.title) }}</h3>
      <p>{{ t(copy.desc) }}</p>
    </div>
    <div>
      <ul>
        <li v-for="(s, i) in copy.icons" :key="i">
          <button type="button" :aria-label="`${t(s.name)}${t({ zh: '，', en: ', ' })}${gameName(s)}`" :aria-pressed="picked === i" @click="start(i, $event)">
            <GameTile :game="s.game" />{{ t(s.name) }}
          </button>
        </li>
      </ul>
      <p class="kept" role="status">{{ kept }}</p>
    </div>
  </article>
</template>

<style scoped>
ul {
  display: flex;
  justify-content: space-between;
  margin: 0;
  padding: 0;
  list-style: none;
}
button {
  width: 96px;
  text-align: center;
  font-size: 15px;
  line-height: 24px;
  color: var(--mw-ink-2);
}
.game-tile {
  margin-bottom: 10px;
  transition: opacity 0.25s;
}
/* 没选中的淡下去，画面里只有一个图标是醒目的 */
button:not([aria-pressed='true']) .game-tile {
  opacity: 0.38;
}
button:not([aria-pressed='true']):hover .game-tile {
  opacity: 0.75;
}
[aria-pressed='true'] {
  font-weight: 600;
  color: var(--mw-ink);
}
.kept {
  margin: 20px 0 0;
  font-size: 15px;
  line-height: 24px;
  color: var(--mw-ink-2);
}
@media (max-width: 640px) {
  button { width: 64px; font-size: 14px; }
}
@media (max-width: 400px) {
  button { width: 56px; }
}
</style>
