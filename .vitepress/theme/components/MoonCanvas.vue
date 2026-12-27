<script setup>
/**
 * 真实月面。贴图由 NASA 的月面照片和激光测高数据投影而来，三张灰度图上下拼接：反照率、法线 x、法线 y，
 * 着色器按传入的月相打光，环形山的影子跟着太阳方向变。只在月相、颜色、尺寸变化时重画，平时不占显卡。
 */
import { useData } from 'vitepress'
import { onMounted, onUnmounted, ref, watch } from 'vue'
import large from '../assets/moon-1200.webp'
import small from '../assets/moon-640.webp'
import full from '../assets/moon-full.webp'

const props = defineProps({
  /** 日月黄经差，弧度 */
  angle: { type: Number, required: true },
  /** 背景固定是夜空，不管当前是什么主题 */
  night: { type: Boolean, default: false },
  /** 0～1，月亮贴近地平线时被大气染黄的程度 */
  warm: { type: Number, default: 0 },
})
const { isDark } = useData()
const canvasRef = ref(null)
const ready = ref(false)
const failed = ref(false)
let draw = null
let observer = null
let release = null

const vertex = `#version 300 es
in vec2 a; out vec2 p; void main(){ p = a * 1.012; gl_Position = vec4(a, 0., 1.); }`
const fragment = `#version 300 es
precision highp float;
uniform sampler2D map; uniform vec3 sun; uniform float day; uniform float px; uniform float warm;
in vec2 p; out vec4 color;
float tile(vec2 q, float k) { return texture(map, vec2(q.x * .5 + .5, (k + clamp(.5 - q.y * .5, .002, .998)) / 3.)).r; }
void main() {
  float r = length(p);
  float mask = 1. - smoothstep(1. - px, 1. + px, r);
  if (mask <= 0.) { color = vec4(0.); return; }
  vec2 q = r > .998 ? p * (.998 / r) : p;
  float z = sqrt(1. - dot(q, q));
  vec2 slope = (vec2(tile(q, 1.), tile(q, 2.)) * 255. - 127.5) / 180.;
  vec2 xy = q + slope;
  vec3 n = normalize(vec3(xy, sqrt(max(.02, 1. - dot(xy, xy)))));
  float light = max(dot(n, sun), 0.);
  // 月壤是逆反射的，用 Lommel-Seeliger 而不是朗伯，满月时边缘才不会发黑
  float shade = 2. * light / (light + z + .03);
  shade *= smoothstep(-.07, .1, dot(vec3(q, z), sun));
  float albedo = tile(q, 0.) * 1.16;
  float lum = pow(clamp(albedo * shade, 0., 1.), .92);
  if (day > .5) {
    // 白天的月亮：暗处透出天空，只在新月前后留一点轮廓，免得整个消失
    float a = max(lum * .94, albedo * .17 * smoothstep(.2, 1., -sun.z)) * mask;
    color = vec4(vec3(1., 1., .995) * a, a);
  } else {
    // 暗处被地球反射的光照着，越接近新月越明显
    float earthshine = 1. + 2.6 * smoothstep(-.3, 1., -sun.z);
    vec3 c = lum * vec3(1., .982, .945) + albedo * vec3(.020, .026, .036) * earthshine;
    c *= mix(vec3(1.), vec3(1., .69, .4), warm);
    color = vec4(c * mask, mask);
  }
}`

onMounted(() => {
  const canvas = canvasRef.value
  const gl = canvas.getContext('webgl2', { alpha: true, premultipliedAlpha: true, antialias: false })
  if (!gl) {
    failed.value = true
    return
  }
  const program = gl.createProgram()
  for (const [type, source] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]]) {
    const shader = gl.createShader(type)
    gl.shaderSource(shader, source)
    gl.compileShader(shader)
    gl.attachShader(program, shader)
  }
  gl.linkProgram(program)
  if (!gl.getProgramParameter(program, gl.LINK_STATUS)) {
    failed.value = true
    return
  }
  // 显卡驱动重置后画布会变空，换成静态图
  const onLost = () => (failed.value = true)
  canvas.addEventListener('webglcontextlost', onLost)
  // 浏览器限制同时存在的上下文个数，来回切页面时要主动还掉
  release = () => {
    canvas.removeEventListener('webglcontextlost', onLost)
    gl.getExtension('WEBGL_lose_context')?.loseContext()
  }
  gl.useProgram(program)
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer())
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW)
  gl.enableVertexAttribArray(0)
  gl.bindAttribLocation(program, 0, 'a')
  gl.vertexAttribPointer(gl.getAttribLocation(program, 'a'), 2, gl.FLOAT, false, 0, 0)
  const at = (name) => gl.getUniformLocation(program, name)
  const [sun, day, px, warm] = [at('sun'), at('day'), at('px'), at('warm')]

  draw = () => {
    const size = Math.round(canvas.clientWidth * Math.min(devicePixelRatio || 1, 2))
    if (!size || !ready.value || failed.value) return
    if (canvas.width !== size) canvas.width = canvas.height = size
    gl.viewport(0, 0, size, size)
    // 晨昏线略微倾斜，和北半球夜里看到的差不多
    const s = Math.sin(props.angle)
    gl.uniform3f(sun, s * 0.972, s * 0.234, -Math.cos(props.angle))
    gl.uniform1f(day, isDark.value || props.night ? 0 : 1)
    gl.uniform1f(warm, props.warm)
    gl.uniform1f(px, 2 / size)
    gl.clearColor(0, 0, 0, 0)
    gl.clear(gl.COLOR_BUFFER_BIT)
    gl.drawArrays(gl.TRIANGLES, 0, 3)
  }

  const image = new Image()
  image.onload = () => {
    gl.bindTexture(gl.TEXTURE_2D, gl.createTexture())
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.R8, gl.RED, gl.UNSIGNED_BYTE, image)
    gl.generateMipmap(gl.TEXTURE_2D)
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR)
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE)
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE)
    ready.value = true
    draw()
  }
  image.onerror = () => (failed.value = true)
  image.src = canvas.clientWidth * (devicePixelRatio || 1) > 760 ? large : small

  observer = new ResizeObserver(() => draw())
  observer.observe(canvas)
})
onUnmounted(() => {
  observer?.disconnect()
  release?.()
})
watch([() => props.angle, () => props.warm, isDark], () => draw?.())
</script>

<template>
  <img v-if="failed" class="moon-canvas on" :src="full" alt="" />
  <canvas v-else ref="canvasRef" class="moon-canvas" :class="{ on: ready }" />
</template>

<style scoped>
.moon-canvas {
  display: block;
  width: 100%;
  aspect-ratio: 1;
  opacity: 0;
  transition: opacity 1.1s ease;
}
.on {
  opacity: 1;
}
</style>
