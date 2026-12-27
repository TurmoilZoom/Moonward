/**
 * 让一个数值连贯地追上目标。
 * 滚轮是一格一格跳的，画面直接跟着滚动位置走就会一顿一顿。这里每帧按临界阻尼弹簧靠近目标：
 * 速度不会突变，连着滚几格会接成一段，停手后平稳收住，也不会冲过头。
 *
 * @param {(value: number) => void} onChange 数值每变一次调用一次
 * @param {{ time?: number, precision?: number }} options
 *   time 大约多少秒追上；precision 差距小于它就直接到位，按数值的量级给
 */
export function createFollower(onChange, { time = 0.3, precision = 0.0004 } = {}) {
  const rate = 2 / time
  let value = 0
  let target = 0
  let speed = 0
  let frame = 0
  let last = 0

  function step(now) {
    // 切到别的标签页再回来时，中间隔的时间不能算作一步
    const dt = Math.min(Math.max((now - last) / 1000, 0), 0.1)
    last = now
    const gap = value - target
    const push = speed + rate * gap
    const decay = Math.exp(-rate * dt)
    value = target + (gap + push * dt) * decay
    speed = (speed - rate * push * dt) * decay
    if (Math.abs(value - target) < precision && Math.abs(speed) < precision * 10) {
      value = target
      speed = 0
      frame = 0
    } else {
      frame = requestAnimationFrame(step)
    }
    onChange(value)
  }

  return {
    /** 平滑地走到新目标 */
    to(next) {
      if (next === target) return
      target = next
      if (frame) return
      last = performance.now()
      frame = requestAnimationFrame(step)
    },
    /** 直接到位，用于刚打开页面时 */
    jump(next) {
      this.stop()
      value = target = next
      speed = 0
      onChange(next)
    },
    stop() {
      cancelAnimationFrame(frame)
      frame = 0
    },
  }
}
