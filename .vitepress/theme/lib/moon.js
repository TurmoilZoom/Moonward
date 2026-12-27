/** 某一时刻的月相，取 Meeus《天文算法》里的主要周期项，误差远小于肉眼可辨。 */

const rad = Math.PI / 180

/**
 * @param {number} time 毫秒时间戳
 * @returns {{ angle: number, lit: number, name: { zh: string, en: string } }}
 *   angle 为日月黄经差（弧度，0 新月、π 满月），lit 为被照亮的比例（0～1）
 */
export function moonPhase(time) {
  const T = (time / 86400000 + 2440587.5 - 2451545) / 36525
  const D = 297.8501921 + 445267.1114034 * T
  const M = 357.5291092 + 35999.0502909 * T
  const N = 134.9633964 + 477198.8675055 * T
  const sin = (deg) => Math.sin(deg * rad)
  const elongation =
    D + 6.289 * sin(N) - 2.1 * sin(M) + 1.274 * sin(2 * D - N) + 0.658 * sin(2 * D) + 0.214 * sin(2 * N) + 0.11 * sin(D)
  const deg = ((elongation % 360) + 360) % 360
  return { angle: deg * rad, lit: (1 - Math.cos(deg * rad)) / 2, name: names[Math.floor(((deg + 9) % 360) / 90) * 2 + (((deg + 9) % 90) < 18 ? 0 : 1)] }
}

/** 朔、弦、望各占前后 9 度，其余是中间的四种 */
const names = [
  { zh: '新月', en: 'New moon' },
  { zh: '蛾眉月', en: 'Waxing crescent' },
  { zh: '上弦月', en: 'First quarter' },
  { zh: '盈凸月', en: 'Waxing gibbous' },
  { zh: '满月', en: 'Full moon' },
  { zh: '亏凸月', en: 'Waning gibbous' },
  { zh: '下弦月', en: 'Last quarter' },
  { zh: '残月', en: 'Waning crescent' },
]

/** 从某一时刻起，过半个多月之后遇到的第一次满月，返回相隔的天数（约 15～45 天） */
export function daysToFull(time) {
  const lit = (days) => moonPhase(time + days * 86400000).angle
  let days = 15
  // 黄经差每天约走 12 度，跨过 180 度的那一刻就是满月
  while (!(lit(days) < Math.PI && lit(days + 0.1) >= Math.PI)) days += 0.1
  return days + 0.1
}

/** 离某一时刻最近的满月，返回相隔的天数；满月已经过去时是负数 */
export function daysToNearestFull(time) {
  let best = 0
  for (let days = -15; days <= 15; days += 0.1) {
    if (moonPhase(time + days * 86400000).lit > moonPhase(time + best * 86400000).lit) best = days
  }
  return best
}
