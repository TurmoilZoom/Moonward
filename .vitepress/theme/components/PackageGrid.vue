<script setup>
import { computed } from 'vue'
import { useT } from '../lib/i18n'
import { downloadUrl, formatSize, useReleases } from '../lib/releases'

/** 一个版本的四个安装包：x64 / ARM64 × 安装版 / 便携版 */
const props = defineProps({
  tag: { type: String, required: true },
  packages: { type: Array, required: true },
})

const { t } = useT()
const { channel, arch } = useReleases()

const columns = computed(() =>
  [
    { id: 'x64', name: 'x64', who: { zh: '绝大多数电脑', en: 'Most PCs' } },
    { id: 'arm64', name: 'ARM64', who: { zh: '骁龙等 ARM 处理器的电脑', en: 'Snapdragon and other ARM PCs' } },
  ].map((c) => ({ ...c, files: ['setup', 'portable']
      .map((kind) => props.packages.find((p) => p.arch === c.id && p.kind === kind))
      .filter(Boolean),
  })),
)

const kinds = {
  setup: { name: { zh: '安装版', en: 'Installer' }, note: { zh: '推荐', en: 'Recommended' } },
  portable: { name: { zh: '便携版', en: 'Portable' }, note: { zh: '解压后直接运行', en: 'Unzip and run' } },
}
</script>

<template>
  <div class="grid">
    <section v-for="c in columns" :key="c.id" :class="{ mine: c.id === arch }">
      <header>
        <h3>{{ c.name }}</h3>
        <p>{{ t(c.who) }}</p>
      </header>
      <a
        v-for="f in c.files"
        :key="f.name"
        :href="downloadUrl(channel, props.tag, f.name)"
        :class="{ main: f.kind === 'setup' && c.id === arch }"
      >
        <span><strong>{{ t(kinds[f.kind].name) }}</strong>{{ t(kinds[f.kind].note) }}</span>
        <span class="num">{{ formatSize(f.size) }}</span>
      </a>
    </section>
  </div>
</template>

<style scoped>
.grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 24px;
}
section {
  padding: 24px;
  border-radius: 8px;
  background: var(--mw-surface);
  box-shadow: 0 0 0 1px var(--mw-line);
}
section.mine {
  box-shadow: 0 0 0 2px var(--mw-ink);
}
header {
  display: flex;
  align-items: baseline;
  gap: 12px;
  margin-bottom: 18px;
}
h3 {
  margin: 0;
  font-family: var(--mw-font-display);
  font-size: 26px;
  font-weight: 500;
}
header p {
  margin: 0;
  font-size: 14px;
  color: var(--mw-ink-2);
}
a {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  min-height: 58px;
  padding: 0 18px;
  border-radius: 7px;
  font-size: 14px;
  color: var(--mw-ink-2);
  box-shadow: inset 0 0 0 1px var(--mw-line-strong);
}
a + a {
  margin-top: 10px;
}
a:hover {
  background: var(--mw-sunken);
}
strong {
  margin-right: 10px;
  font-size: 17px;
  font-weight: 600;
  color: var(--mw-ink);
}
.num {
  font-size: 17px;
}
a.main {
  background: var(--mw-rabbit);
  color: rgb(240 255 255 / 0.8);
  box-shadow: none;
}
a.main strong {
  color: #f0ffff;
}
a.main:hover {
  background: #21376a;
}
.dark a.main {
  background: #f0ffff;
  color: #3a4c6d;
}
.dark a.main strong {
  color: #142341;
}
.dark a.main:hover {
  background: #cfeaf3;
}
@media (max-width: 720px) {
  .grid { grid-template-columns: minmax(0, 1fr); gap: 16px; }
  section { padding: 18px; }
}
</style>
