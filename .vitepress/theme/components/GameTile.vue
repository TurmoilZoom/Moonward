<script setup>
/** 游戏图标，和软件图标栏里的是同一套。图标归各游戏所有。 */
import bh3 from '../assets/game/bh3.webp'
import hk4e from '../assets/game/hk4e.webp'
import hkrpg from '../assets/game/hkrpg.webp'
import hyg from '../assets/game/hyg.webp'
import nap from '../assets/game/nap.webp'

defineProps({ game: { type: String, required: true } })
const icons = { hk4e, hkrpg, nap, bh3, hyg }
</script>

<template><img class="game-tile" :src="icons[game]" alt="" width="112" height="112" draggable="false" /></template>

<style scoped>
.game-tile {
  display: block;
  width: 100%;
  height: auto;
  aspect-ratio: 1;
  border-radius: 20%;
}
</style>
