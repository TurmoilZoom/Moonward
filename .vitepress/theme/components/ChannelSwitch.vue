<script setup>
import { useT } from '../lib/i18n'
import { channels, useReleases } from '../lib/releases'

const { t } = useT()
const { channel, setChannel } = useReleases()
</script>

<template>
  <div class="switch" role="radiogroup" :aria-label="t({ zh: '下载线路', en: 'Download source' })">
    <button
      v-for="c in channels"
      :key="c.id"
      type="button"
      role="radio"
      :aria-checked="channel === c.id"
      @click="setChannel(c.id)"
    >
      <strong>{{ c.name }}</strong> {{ t(c.hint) }}
    </button>
  </div>
</template>

<style scoped>
.switch {
  display: inline-flex;
  padding: 3px;
  border-radius: 8px;
  background: var(--mw-sunken);
}
button {
  min-height: 38px;
  padding: 0 14px;
  border-radius: 6px;
  font-size: 14px;
  color: var(--mw-ink-2);
}
button strong {
  font-weight: 600;
}
button[aria-checked='true'] {
  background: var(--mw-surface);
  color: var(--mw-ink);
  box-shadow: 0 1px 3px rgb(20 35 65 / 0.18);
}
</style>
