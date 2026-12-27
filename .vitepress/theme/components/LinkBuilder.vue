<script setup>
import { computed, ref, watch } from 'vue'
import { linkGames, linkProfiles, linkServers } from '../content/home'
import { useT } from '../lib/i18n'

const { t } = useT()

const gameId = ref('hk4e')
const server = ref('cn')
const profile = ref('config1')
const uid = ref('')
const copied = ref(false)

const game = computed(() => linkGames.find((g) => g.id === gameId.value))

watch(game, (g) => {
  if (!g.servers.includes(server.value)) server.value = 'cn'
})

// 按 UID 登录只有国服可用（见 docs/UrlProtocol.md），其他区服不写进链接
const uidUsable = computed(() => server.value === 'cn')

const link = computed(() => {
  const q = new URLSearchParams()
  if (profile.value) q.set('profile', profile.value)
  if (uidUsable.value && uid.value) q.set('uid', uid.value)
  const qs = q.toString()
  return `moonward://startgame/${gameId.value}_${server.value}${qs ? `?${qs}` : ''}`
})

function onUid(e) {
  uid.value = e.target.value.replace(/\D/g, '').slice(0, 10)
  e.target.value = uid.value
}

async function copy() {
  try {
    await navigator.clipboard.writeText(link.value)
    copied.value = true
    setTimeout(() => (copied.value = false), 1800)
  } catch {
    /* 剪贴板不可用时，链接文字本身可以选中复制 */
  }
}
</script>

<template>
  <div class="builder">
    <h3>{{ t({ zh: '拼一条启动链接', en: 'Build a launch link' }) }}</h3>
    <div class="fields">
      <label>
        <span>{{ t({ zh: '游戏', en: 'Game' }) }}</span>
        <select v-model="gameId">
          <option v-for="g in linkGames" :key="g.id" :value="g.id">{{ t(g.name) }}</option>
        </select>
      </label>
      <label>
        <span>{{ t({ zh: '区服', en: 'Server' }) }}</span>
        <select v-model="server">
          <option v-for="s in game.servers" :key="s" :value="s">{{ t(linkServers[s]) }}</option>
        </select>
      </label>
      <label>
        <span>{{ t({ zh: '启动配置', en: 'Setup' }) }}</span>
        <select v-model="profile">
          <option v-for="p in linkProfiles" :key="p.id" :value="p.id">{{ t(p.name) }}</option>
        </select>
      </label>
      <label>
        <span>{{ t({ zh: '登录账号 UID（仅国服）', en: 'Account UID (CN only)' }) }}</span>
        <input
          :value="uid"
          inputmode="numeric"
          autocomplete="off"
          :disabled="!uidUsable"
          :placeholder="t({ zh: '可不填', en: 'Optional' })"
          @input="onUid"
        />
      </label>
    </div>
    <div class="result">
      <code>{{ link }}</code>
      <button type="button" @click="copy">
        {{ copied ? t({ zh: '已复制', en: 'Copied' }) : t({ zh: '复制', en: 'Copy' }) }}
      </button>
    </div>
    <p class="hint">
      {{
        t({
          zh: '先在 Moonward 设置里打开「URL 协议」，链接才会生效。',
          en: 'Links work once “URL protocol” is turned on in Moonward settings.',
        })
      }}
    </p>
  </div>
</template>

<style scoped>
/* 外边距、圆角跟首页卡片走，见 FeatureCards.vue */
.builder {
  background: var(--mw-surface);
  box-shadow: inset 0 0 0 1px var(--mw-line);
}
h3 {
  margin: 0;
  font-size: clamp(1.4rem, 2vw, 1.75rem);
  line-height: 1.32;
  letter-spacing: -0.01em;
  font-weight: 700;
}
.fields {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 16px;
  margin: 24px 0;
}
label span {
  display: block;
  margin-bottom: 6px;
  font-size: 13px;
  color: var(--mw-ink-2);
}
select,
input {
  width: 100%;
  height: 42px;
  padding: 0 12px;
  border: 1px solid var(--mw-line-strong);
  border-radius: 6px;
  background: var(--mw-bg);
  color: var(--mw-ink);
  font-size: 15px;
}
select {
  appearance: auto;
}
input:disabled {
  opacity: 0.5;
}
.result {
  display: flex;
  align-items: center;
  gap: 12px;
  /* 卡片被旁边撑高时，链接和提示一起靠底 */
  margin-top: auto;
  padding: 8px 8px 8px 14px;
  border-radius: 6px;
  background: var(--mw-night);
  color: var(--mw-moon);
}
.result code {
  flex: 1;
  min-width: 0;
  overflow-wrap: anywhere;
  font-family: var(--vp-font-family-mono);
  font-size: 13.5px;
  line-height: 1.5;
}
.result button {
  flex: none;
  min-width: 68px;
  height: 36px;
  border-radius: 5px;
  background: var(--mw-moon);
  color: var(--mw-night);
  font-size: 14px;
  font-weight: 600;
}
.hint {
  margin: 12px 0 0;
  font-size: 13px;
  color: var(--mw-ink-2);
}
@media (max-width: 480px) {
  .fields { grid-template-columns: 1fr; }
}
</style>
