/** 系统是否要求减少动画。只在浏览器里调用。 */
export const isStill = () => matchMedia('(prefers-reduced-motion: reduce)').matches

/**
 * 播一段动画，播完时兑现。系统要求减少动画时直接到终点，调用方的步骤照走。
 * @param {Element} el
 * @param {Keyframe[]} frames
 * @param {KeyframeAnimationOptions} options
 * @returns {Promise<unknown>}
 */
export function play(el, frames, options) {
  const still = isStill()
  return el.animate(frames, {
    fill: 'backwards',
    ...options,
    duration: still ? 0 : options.duration,
    delay: still ? 0 : (options.delay ?? 0),
  }).finished
}

/** 等一段时间，减少动画时不等。 */
export const pause = (ms) => new Promise((done) => setTimeout(done, isStill() ? 0 : ms))

/**
 * 让一个数从 from 走到 to，先快后慢，走到时兑现。减少动画时直接到终点。
 * @param {(value: number) => void} set 每一帧拿到当前值
 * @returns {Promise<void>}
 */
export function tween(from, to, ms, set) {
  return new Promise((done) => {
    const begin = performance.now()
    const step = (now) => {
      const k = isStill() ? 1 : Math.min(Math.max(now - begin, 0) / ms, 1)
      set(from + (to - from) * (1 - (1 - k) ** 3))
      if (k < 1) requestAnimationFrame(step)
      else done()
    }
    requestAnimationFrame(step)
  })
}

/**
 * 元素第一次露出一半时执行一次。
 * @returns {() => void} 取消等待
 */
export function onSeen(el, run) {
  const observer = new IntersectionObserver(
    (entries) => {
      // 滚得快时会一次送来几条，第一条可能还是「看不见」
      if (!entries.some((e) => e.isIntersecting)) return
      observer.disconnect()
      run()
    },
    { threshold: 0.5 },
  )
  observer.observe(el)
  return () => observer.disconnect()
}
