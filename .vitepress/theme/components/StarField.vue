<script setup>
/** 夜空里的星星。位置用固定种子算出来，服务端和浏览器得到同一片；暗星多、亮星少，和真实星空一样。 */
let seed = 20261226
const random = () => (seed = (seed * 48271) % 2147483647) / 2147483647
const stars = Array.from({ length: 170 }, () => {
  const bright = random() ** 5
  return { x: +(random() * 1600).toFixed(1), y: +(random() ** 1.25 * 820).toFixed(1), r: +(0.45 + bright * 1.15).toFixed(2), o: +(0.22 + bright * 0.72).toFixed(2), c: random() > 0.82 ? '#ffe3bd' : '#dbe8ff' }
})
</script>

<template>
  <svg viewBox="0 0 1600 820" preserveAspectRatio="xMidYMin slice" aria-hidden="true">
    <circle v-for="(s, i) in stars" :key="i" :cx="s.x" :cy="s.y" :r="s.r" :fill="s.c" :opacity="s.o" />
  </svg>
</template>
