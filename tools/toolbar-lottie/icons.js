// 首页右侧功能栏的六个图标（月兔：兔耳取自 Moonward 标志）。改完运行 node build.js 写回工程。
const { path, circle, rrect, crescent, fill, stroke, pivot, group, trim, layer, doc } = require('./lottie');

// ---------- 动作（首尾姿态相同：悬停播完停在末帧，移开跳回首帧，都不突兀） ----------

const M = {
    /** 弹跳幅度按图标顶部留白取，超出 64×64 画布的部分会被播放器裁掉 */
    bob: h => ({ dy: [[0, 0], [12, -h], [26, h * .3], [38, -h * .15], [50, 0]] }),
    press: t => ({ s: [[0, 100], [t, 100], [t + 7, 74], [t + 17, 112], [t + 27, 100]] }),
    rock: { r: [[0, 0], [12, -14], [26, 8], [38, -3], [50, 0]] },
    buzz: { r: [[0, 0], [30, 0], [35, -7], [40, 6], [45, -3], [51, 0]] },
    sweep: { r: [[0, 0], [6, 0, 'inout'], [38, 360]] },
    hop: h => ({ dy: [[0, 0], [5, 0, 'rise'], [16, -h, 'fall'], [25, 0]], s: [[0, 100], [5, [108, 92]], [14, [96, 105]], [25, [100, 100]], [29, [110, 88]], [36, [97, 103]], [44, 100]] }),
    thud: { s: [[0, 100], [25, 100], [30, [101, 93]], [38, [100, 102]], [46, 100]] },
    lift: { dy: [[0, 0], [14, -6.5, 'inout'], [27, 0]], r: [[0, 0], [14, -9, 'inout'], [27, 0]] },
    squash: { s: [[0, 100], [6, [104, 95]], [14, [98, 103]], [27, 100], [31, [104, 93]], [39, [99, 102]], [47, 100]] },
    nod: { s: [[0, 100], [25, 100], [31, [103, 94]], [39, [99, 102]], [47, 100]] },
    blink: { o: [[0, 100, 'hold'], [11, 0, 'hold'], [14, 100]] },
    ear: t => ({ r: [[0, 0], [t, 0], [t + 7, -15], [t + 16, 11], [t + 25, -5], [t + 34, 0]] }),
};
/** 打勾先擦除再重新画出。 */
const redraw = () => trim([[0, 0], [11, 100, 'hold'], [12, 0]], [[0, 100, 'hold'], [12, 0], [29, 100]]);

/** 地图针：圆头加收尖的下半部分 */
const PIN = (cx, cy, r, tip) => path(`M${cx} ${tip}C${cx - r * .32} ${tip - r * .42} ${cx - r} ${cy + r * .85} ${cx - r} ${cy}A${r} ${r} 0 1 1 ${cx + r} ${cy}C${cx + r} ${cy + r * .85} ${cx + r * .32} ${tip - r * .42} ${cx} ${tip}Z`);

// ---------- 图标 ----------

const ICE = '#EFFCFF', SKY = '#8CCBF0', DEEP = '#6FB6E4', NAVY = '#152642';
const f = (p, c) => group(p, fill(c));
/** 同色描边把所有尖角磨圆，圆角半径为 w/2；几何要按 w/2 内缩 */
const soft = (p, c, w) => group(p, stroke(c, w), fill(c));
/** 兔耳：以耳根为原点的独立图层，悬停时抖动。圆头，中段最宽，耳根略收 */
const ear = (name, x, y, ang, t, parent, { len = 17, w = 5.4, c = ICE, inner = SKY } = {}) => {
    const shape = (l, r, up) => path(`M${-r * .74} ${-up}C${-r * .9} ${-l * .3} ${-r} ${-l * .45} ${-r} ${r - l}A${r} ${r} 0 0 1 ${r} ${r - l}C${r} ${-l * .45} ${r * .9} ${-l * .3} ${r * .74} ${-up}Z`);
    return layer(name, pivot(x, y, M.ear(t), { r: ang, local: true }), [f(shape(len, w, -3), c), f(shape(len - 3, w * .46, 2), inner)], parent);
};
const eyes = (x1, x2, y, r) => f([...circle(x1, y, r), ...circle(x2, y, r)], NAVY);
const LAYERS = {
    CloudGame: [
        layer('Cloud', pivot(32, 56, M.bob(2.4)), []),
        ear('EarL', 25.4, 25.4, -11, 2, 'Cloud', { len: 19.4 }),
        ear('EarR', 38.6, 25.4, 13, 6, 'Cloud', { len: 19.4 }),
        layer('Body', pivot(32, 56), [f(path('M18 57.4C10.6 57.4 5 52.2 5 45.4C5 39.6 8.8 35 14.4 33.8C16.6 33.3 17.4 32.4 18.4 30.6C21 25.4 26 22 32 22C38 22 43 25.4 45.6 30.6C46.6 32.4 47.4 33.3 49.6 33.8C55.2 35 59 39.6 59 45.4C59 52.2 53.4 57.4 46 57.4Z'), ICE)], 'Cloud'),
        layer('Pad', pivot(22, 44.4, M.press(6)), [group(path('M22 40V48.8M17.6 44.4H26.4'), stroke(NAVY, 5))], 'Cloud'),
        layer('DotA', pivot(37.6, 47.6, M.press(14)), [f(circle(37.6, 47.6, 3.4), NAVY)], 'Cloud'),
        layer('DotB', pivot(45, 41.2, M.press(20)), [f(circle(45, 41.2, 3.4), NAVY)], 'Cloud'),
    ],
    DailyNote: [
        layer('Rabbit', pivot(42, 34, { dy: [[0, 0], [6, 3], [17, -5], [28, 1], [38, 0]] }), []),
        ear('EarL', 38.4, 24.4, -12, 6, 'Rabbit', { len: 14.6, w: 4.7, c: SKY, inner: ICE }),
        ear('EarR', 47, 24.4, 14, 10, 'Rabbit', { len: 14.6, w: 4.7, c: SKY, inner: ICE }),
        layer('Head', pivot(42.6, 31), [f(path('M42.6 20.4C49.8 20.4 54.2 25.2 54.2 31.2C54.2 37.6 49.6 42 42.6 42C35.6 42 31 37.6 31 31.2C31 25.2 35.4 20.4 42.6 20.4Z'), SKY), eyes(39, 47.2, 30, 2.1)], 'Rabbit'),
        layer('Moon', pivot(30, 36, M.rock), [soft(crescent(29, 35.6, 19.8, 41, 23.4, 19.6), ICE, 5.4)]),
    ],
    TimeNode: [
        layer('Watch', pivot(32, 40, M.buzz), [group(path('M19.6 53L17 56M44.4 53L47 56'), stroke(SKY, 6))]),
        ear('EarL', 25, 23.4, -15, 0, 'Watch', { len: 18 }),
        ear('EarR', 39, 23.4, 15, 4, 'Watch', { len: 18 }),
        layer('Face', pivot(32, 39), [f(circle(32, 38.6, 19.8), ICE), group(circle(32, 38.6, 14.7), stroke(SKY, 2.6))], 'Watch'),
        layer('Hand', pivot(32, 38.6, M.sweep), [group(path('M32 38.6V29.8'), stroke(NAVY, 4.2))], 'Watch'),
        layer('Hour', pivot(32, 38.6), [group(path('M32 38.6H38.2'), stroke(NAVY, 4.2))], 'Watch'),
    ],
    MapTool: [
        // 折线地图改成波浪边的软地图；中间一折只换深浅，不再是硬折角
        layer('Map', pivot(32, 57, M.thud), [
            f(path('M7 40.4C7 36.4 9.6 34 13.2 33C17.2 31.8 20.4 31 23.8 31C29.6 31 34.4 35 40.2 35C43.4 35 46.4 33.8 49.4 32.6C53.6 31 57 33.4 57 37.8V48C57 52 54.4 54.2 50.8 55.4C47 56.6 43.6 57.6 40.2 57.6C34.4 57.6 29.6 53.6 23.8 53.6C20.6 53.6 17.6 54.8 14.6 56C10.4 57.6 7 55.2 7 50.8Z'), SKY),
            f(path('M23.8 31C29.6 31 34.4 35 40.2 35V57.6C34.4 57.6 29.6 53.6 23.8 53.6Z'), DEEP),
        ]),
        layer('Pin', pivot(32, 47, M.hop(2.2)), []),
        ear('EarL', 26.6, 18, -13, 14, 'Pin', { len: 13, w: 4.9 }),
        ear('EarR', 37.4, 18, 13, 17, 'Pin', { len: 13, w: 4.9 }),
        layer('PinBody', pivot(32, 47), [soft(PIN(32, 26, 8.9, 42.8), ICE, 8), eyes(27.6, 36.4, 26, 2.4)], 'Pin'),
    ],
    RedeemCode: [
        layer('Box', pivot(32, 58, M.squash), [f(rrect(11.4, 32, 41.2, 26.2, [3, 3, 10.5, 10.5]), ICE), f(rrect(28.2, 32, 7.6, 26.2, 0), NAVY)]),
        layer('Lid', pivot(52, 34, M.lift), []),
        ear('EarL', 29.4, 24.8, -27, 8, 'Lid', { len: 19.4, w: 5.8 }),
        ear('EarR', 34.6, 24.8, 27, 11, 'Lid', { len: 19.4, w: 5.8 }),
        layer('LidBody', pivot(32, 28), [f(rrect(7, 22.4, 50, 12, 6), SKY), f(rrect(28.2, 22.4, 7.6, 12, 0), NAVY)], 'Lid'),
    ],
    SignIn: [
        layer('Calendar', pivot(32, 58, M.nod), []),
        ear('EarL', 22.4, 20.4, -8, 14, 'Calendar', { len: 16 }),
        ear('EarR', 41.6, 20.4, 8, 18, 'Calendar', { len: 16 }),
        // 白页上缘自带圆角，露出下面的天蓝页眉
        layer('Page', pivot(32, 58), [f(rrect(8.6, 18, 46.8, 22, [13.5, 13.5, 0, 0]), SKY), f(rrect(8.6, 29.6, 46.8, 28.6, [5, 5, 13.5, 13.5]), ICE)], 'Calendar'),
        layer('Check', pivot(32, 43.6, M.blink), [group([...path('M23.4 43.8L29.8 49.6L40.8 38.4'), redraw()], stroke(NAVY, 5.6))], 'Calendar'),
    ],
};

/** { 图标: Lottie 文档 } */
module.exports = Object.fromEntries(Object.entries(LAYERS).map(([icon, layers]) => [icon, doc(`Moonward Rabbit ${icon}`, layers)]));
