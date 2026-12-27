<script setup>
import { useT } from '../lib/i18n'

const { t, to } = useT()
const repo = 'https://github.com/TurmoilZoom/Moonward'
</script>

<template>
  <footer>
    <div class="wrap">
      <p>
        {{
          t({
            zh: 'Moonward 是第三方开源软件，与米哈游没有关联。游戏名称和图标的权利归各自所有者。页面卡片里的数字都是示例。月面影像来自 NASA。',
            en: 'Moonward is third-party open-source software, not affiliated with miHoYo. Game names and icons belong to their owners. Numbers shown on the cards are examples. Moon imagery courtesy of NASA.',
          })
        }}
      </p>
      <nav :aria-label="t({ zh: '页脚', en: 'Footer' })">
        <a :href="to('/docs/')">{{ t({ zh: '文档', en: 'Docs' }) }}</a>
        <a :href="`${repo}/issues`">{{ t({ zh: '反馈问题', en: 'Report an issue' }) }}</a>
        <a :href="`${repo}/blob/rebase/develop/LICENSE`">{{ t({ zh: 'MIT 许可证', en: 'MIT License' }) }}</a>
        <a :href="`${repo}/blob/rebase/develop/docs/${t({ zh: 'Privacy.zh-CN.md', en: 'Privacy.md' })}`">{{ t({ zh: '隐私', en: 'Privacy' }) }}</a>
      </nav>
    </div>
  </footer>
</template>

<style scoped>
footer {
  padding: 32px 0 40px;
  background: #04070e;
  color: rgb(240 255 255 / 0.8);
  font-size: 14px;
}
.wrap {
  display: flex;
  flex-wrap: wrap;
  justify-content: space-between;
  gap: 14px 40px;
}
p {
  margin: 0;
  max-width: 52em;
}
nav {
  display: flex;
  flex-wrap: wrap;
  gap: 6px 22px;
}
a:hover {
  color: #fff;
  text-decoration: underline;
  text-underline-offset: 4px;
}
</style>
