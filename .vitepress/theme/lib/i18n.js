import { computed } from 'vue'
import { useData, withBase } from 'vitepress'

/**
 * 站点文案都写成 `{ zh, en }` 放在一起，改一处就能看到另一种语言要不要跟着改。
 * @returns {{ t: (pair: {zh: string, en: string}) => string, isEn: import('vue').ComputedRef<boolean>, to: (path: string) => string }}
 */
export function useT() {
  const { lang } = useData()
  const isEn = computed(() => lang.value.startsWith('en'))
  return {
    isEn,
    t: (pair) => (isEn.value ? (pair.en ?? pair.zh) : pair.zh),
    /** 站内路径，英文界面自动加 /en 前缀。 */
    to: (path) => withBase(isEn.value ? `/en${path}` : path),
  }
}
