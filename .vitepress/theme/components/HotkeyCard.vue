<script setup>
/** 快捷键卡片：一排平面的键帽，写着各自的用处。这张特意不做动画。 */
import { keys } from '../content/home'
import { useT } from '../lib/i18n'

const { t } = useT()
</script>

<template>
  <article class="hotkeys">
    <div class="text">
      <h3>{{ t(keys.title) }}</h3>
      <p>{{ t(keys.lead) }}</p>
    </div>
    <ul>
      <li v-for="k in keys.items" :key="k.key">
        <span class="combo"><kbd>Alt</kbd><kbd>{{ k.key }}</kbd></span>
        {{ t(k.title) }}
      </li>
    </ul>
  </article>
</template>

<style scoped>
article.hotkeys {
  flex-direction: row;
  align-items: center;
}
.text {
  flex: 0 1 24em;
}
ul {
  display: grid;
  grid-template-columns: repeat(4, auto);
  gap: 20px 40px;
  margin: 0;
  padding: 0;
  list-style: none;
}
li {
  font-size: 15px;
  line-height: 24px;
  color: var(--mw-ink-2);
}
.combo {
  display: flex;
  gap: 6px;
  margin-bottom: 12px;
}
kbd {
  display: grid;
  place-items: center;
  min-width: 46px;
  height: 46px;
  padding: 0 11px;
  border: 1.5px solid var(--mw-line-strong);
  border-radius: 11px;
  font-family: var(--mw-font-display);
  font-size: 19px;
  font-weight: 500;
  color: var(--mw-ink);
}
@media (max-width: 980px) {
  article.hotkeys { flex-direction: column; align-items: flex-start; }
  .text { flex: none; }
}
@media (max-width: 640px) {
  ul { grid-template-columns: repeat(2, auto); gap: 24px 36px; }
}
@media (max-width: 400px) {
  ul { column-gap: 20px; }
}
</style>
