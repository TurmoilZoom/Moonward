<script setup>
import { useData, useRoute } from 'vitepress'
import DefaultTheme from 'vitepress/theme-without-fonts'
import { nextTick, onMounted, onUnmounted, watch } from 'vue'
import SiteFooter from './components/SiteFooter.vue'

const { frontmatter } = useData()
const route = useRoute()

/** 顶栏边缘的高光跟着鼠标，位置交给 CSS 画 */
function moveGlint(e) {
  const bar = e.pointerType === 'mouse' && e.clientY < 160 && document.querySelector('.VPNavBar')
  if (!bar) return
  const box = bar.getBoundingClientRect()
  bar.style.setProperty('--nav-x', `${Math.round(e.clientX - box.left)}px`)
  bar.style.setProperty('--nav-y', `${Math.round(e.clientY - box.top)}px`)
}

/** 顶栏压到标了 data-night 的深色区块上时，玻璃换成深色，文字才看得清 */
let night = null
function watchNight() {
  night?.disconnect()
  const root = document.documentElement
  root.classList.remove('nav-night')
  // 只看顶栏中线那 2 像素高的一条
  night = new IntersectionObserver(
    (entries) => {
      for (const e of entries) e.target.dataset.under = e.isIntersecting ? '1' : ''
      root.classList.toggle('nav-night', !!document.querySelector('[data-night][data-under="1"]'))
    },
    { rootMargin: `-40px 0px ${42 - window.innerHeight}px` },
  )
  document.querySelectorAll('[data-night]').forEach((el) => night.observe(el))
}

onMounted(() => {
  watchNight()
  window.addEventListener('pointermove', moveGlint, { passive: true })
  window.addEventListener('resize', watchNight, { passive: true })
})
onUnmounted(() => {
  night?.disconnect()
  window.removeEventListener('pointermove', moveGlint)
  window.removeEventListener('resize', watchNight)
})
watch(() => route.path, () => nextTick(watchNight))
</script>

<template>
  <DefaultTheme.Layout>
    <template #layout-bottom>
      <!-- 文档页有固定侧栏，页脚会被压在下面，只在整宽页面显示 -->
      <SiteFooter v-if="frontmatter.layout === 'page'" />
    </template>
  </DefaultTheme.Layout>
</template>
