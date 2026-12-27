<script setup>
import { onMounted, onUnmounted, ref, watch } from 'vue'
import { featureGroups, featuresPage } from '../content/features'
import { useT } from '../lib/i18n'
import PageHead from './PageHead.vue'

const { t } = useT()
const current = ref(featureGroups[0].id)
const navRef = ref(null)
let observer = null

// 手机上目录是一条横向滚动条，当前组滚出去时带回来；桌面上不溢出，不会有动作
watch(current, () => {
  const nav = navRef.value
  const link = nav?.querySelector('[aria-current]')
  if (link) nav.scrollTo({ left: link.offsetLeft - nav.clientWidth / 2 + link.offsetWidth / 2 })
}, { flush: 'post' })

onMounted(() => {
  // 视口上方三分之一处所在的组，就是左侧目录里高亮的组
  observer = new IntersectionObserver(
    (entries) => {
      const hit = entries.find((e) => e.isIntersecting)
      if (hit) current.value = hit.target.id
    },
    { rootMargin: '-30% 0px -65% 0px' },
  )
  document.querySelectorAll('.group').forEach((el) => observer.observe(el))
})
onUnmounted(() => observer?.disconnect())
</script>

<template>
  <div>
    <PageHead :title="t(featuresPage.title)" :lead="t(featuresPage.lead)" />
    <div class="wrap layout">
      <nav ref="navRef" :aria-label="t({ zh: '功能分组', en: 'Feature groups' })">
        <a
          v-for="g in featureGroups"
          :key="g.id"
          :href="`#${g.id}`"
          :aria-current="current === g.id ? 'true' : undefined"
        >{{ t(g.name) }}</a>
      </nav>
      <div>
        <section v-for="g in featureGroups" :id="g.id" :key="g.id" class="group">
          <h2>{{ t(g.name) }}</h2>
          <div class="items">
            <article v-for="f in g.items" :id="f.id" :key="f.id">
              <h3><span>{{ t(f.name) }}</span><kbd v-for="k in f.keys" :key="k">{{ k }}</kbd></h3>
              <p>{{ t(f.desc) }}</p>
            </article>
          </div>
        </section>
      </div>
    </div>
  </div>
</template>

<style scoped>
.layout {
  display: grid;
  grid-template-columns: 180px minmax(0, 1fr);
  gap: 72px;
  padding: 56px 0 112px;
}
nav {
  position: sticky;
  top: calc(var(--vp-nav-height) + 32px);
  align-self: start;
  display: grid;
}
nav a {
  padding: 9px 14px;
  border-radius: 6px;
  font-size: 15px;
  color: var(--mw-ink-2);
}
nav a:hover {
  color: var(--mw-ink);
}
nav a[aria-current] {
  background: var(--mw-sunken);
  color: var(--mw-ink);
  font-weight: 600;
}
.group {
  padding: 40px 44px 44px;
  border-radius: 22px;
  background: var(--mw-surface);
  box-shadow: inset 0 0 0 1px var(--mw-line);
  scroll-margin-top: calc(var(--vp-nav-height) + 24px);
}
.dark .group {
  background: var(--mw-sunken);
}
.group + .group {
  margin-top: 20px;
}
h2 {
  margin: 0;
  font-size: 30px;
  line-height: 1.3;
  font-weight: 700;
  letter-spacing: -0.01em;
}
.items {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 0 48px;
  margin-top: 26px;
}
article {
  padding: 22px 0 26px;
  border-top: 1px solid var(--mw-line);
  scroll-margin-top: calc(var(--vp-nav-height) + 24px);
}
/* 从首页点进来时，标出跳到的是哪一条 */
article:target h3 {
  text-decoration: underline;
  text-decoration-color: var(--mw-amber);
  text-decoration-thickness: 4px;
  text-underline-offset: 7px;
}
h3 {
  margin: 0;
  font-size: 18px;
  line-height: 1.5;
  font-weight: 600;
}
kbd {
  display: inline-block;
  margin-right: 8px;
  padding: 1px 8px;
  border-radius: 6px;
  background: var(--mw-bg);
  box-shadow: 0 0 0 1px var(--mw-line-strong), 0 2px 0 1px var(--mw-line);
  font-family: var(--mw-font-display);
  font-size: 14px;
  font-weight: 500;
  line-height: 1.6;
  vertical-align: 1px;
  white-space: nowrap;
}
/* 间隔放在右边，换行后才能和标题左对齐 */
h3 span {
  margin-right: 10px;
}
article p {
  margin: 6px 0 0;
  font-size: 15.5px;
  line-height: 1.75;
  color: var(--mw-ink-2);
}
@media (max-width: 1080px) {
  .items { grid-template-columns: minmax(0, 1fr); }
}
@media (max-width: 860px) {
  .layout { grid-template-columns: minmax(0, 1fr); gap: 32px; padding: 0 0 72px; }
  nav {
    /* 960px 以下 VitePress 的顶栏不固定，目录直接吸在最上面 */
    top: 0;
    z-index: 5;
    display: flex;
    overflow-x: auto;
    scrollbar-width: none;
    margin-inline: -24px;
    padding: 8px 14px;
    background: var(--mw-bg);
    border-bottom: 1px solid var(--mw-line);
  }
  nav a { flex: none; }
  .group { padding: 28px 22px 18px; border-radius: 18px; scroll-margin-top: 72px; }
  .group + .group { margin-top: 14px; }
  article { padding: 18px 0 20px; scroll-margin-top: 60px; }
}
</style>
