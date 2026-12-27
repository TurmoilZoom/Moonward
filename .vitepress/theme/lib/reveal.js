import { onMounted, onUnmounted } from 'vue'

/**
 * 让 [data-reveal] 的元素第一次滚进画面时浮现，同一批出现的依次错开。
 * 打开页面时已经在画面里的不处理；没有脚本或关了动画时，内容直接就是可见的。
 * 样式在 base.css，状态写在 data-reveal 上：pre 等待，in 已出现。
 */
export function useReveal(rootRef) {
  let observer = null
  onMounted(() => {
    if (matchMedia('(prefers-reduced-motion: reduce)').matches) return
    observer = new IntersectionObserver(
      (entries) => {
        entries.filter((e) => e.isIntersecting).forEach((e, i) => {
          e.target.style.setProperty('--order', i)
          e.target.dataset.reveal = 'in'
          observer.unobserve(e.target)
        })
      },
      { rootMargin: '0px 0px -14% 0px' },
    )
    for (const el of rootRef.value.querySelectorAll('[data-reveal]')) {
      if (el.getBoundingClientRect().top < innerHeight) continue
      el.dataset.reveal = 'pre'
      observer.observe(el)
    }
  })
  onUnmounted(() => observer?.disconnect())
}
