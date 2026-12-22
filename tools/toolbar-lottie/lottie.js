// Lottie 形状图层的最小构造器：几何（SVG 路径 → 贝塞尔）、填充描边、关键帧、图层。
// 画布 64×64，工具栏里显示为 32px，即 2 个单位 = 1px。
// 只用 LottieGen 严格模式能翻译的特性：形状图层、父子图层、修剪路径。

const FRAMES = 54;
const FPS = 60;

const round = n => Math.round(n * 1000) / 1000;
const hex = c => [1, 3, 5].map(i => round(parseInt(c.slice(i, i + 2), 16) / 255));

// ---------- 几何 ----------

/** SVG 椭圆弧转三次贝塞尔，返回 [[c1x,c1y,c2x,c2y,x,y], …]。 */
function arc(x1, y1, r, large, sweep, x2, y2) {
    const dx = (x1 - x2) / 2, dy = (y1 - y2) / 2;
    const d2 = dx * dx + dy * dy;
    r = Math.max(r, Math.sqrt(d2));
    const k = (large === sweep ? -1 : 1) * Math.sqrt(Math.max(0, (r * r - d2) / d2));
    const cx = k * dy + (x1 + x2) / 2, cy = -k * dx + (y1 + y2) / 2;
    const a1 = Math.atan2(y1 - cy, x1 - cx);
    let da = Math.atan2(y2 - cy, x2 - cx) - a1;
    if (sweep && da < 0) da += 2 * Math.PI;
    if (!sweep && da > 0) da -= 2 * Math.PI;
    const n = Math.max(1, Math.ceil(Math.abs(da) / (Math.PI / 2) - 1e-6));
    const t = 4 / 3 * Math.tan(da / n / 4);
    const out = [];
    for (let i = 0; i < n; i++) {
        const a = a1 + da * i / n, b = a1 + da * (i + 1) / n;
        out.push([
            cx + r * (Math.cos(a) - t * Math.sin(a)), cy + r * (Math.sin(a) + t * Math.cos(a)),
            cx + r * (Math.cos(b) + t * Math.sin(b)), cy + r * (Math.sin(b) - t * Math.cos(b)),
            cx + r * Math.cos(b), cy + r * Math.sin(b),
        ]);
    }
    return out;
}

/** 解析路径串（只支持绝对坐标 M L H V C A Z，A 只支持正圆弧），每个子路径一个 Lottie 贝塞尔。 */
function path(d) {
    const tok = d.match(/[MLHVCAZ]|-?\d*\.?\d+(?:e-?\d+)?/g);
    const subs = [];
    let cur, x = 0, y = 0, cmd, i = 0;
    const num = () => parseFloat(tok[i++]);
    const line = (nx, ny) => { cur.v.push([nx, ny]); cur.i.push([0, 0]); cur.o.push([0, 0]); x = nx; y = ny; };
    const curve = (a, b, c, e, nx, ny) => {
        cur.o[cur.o.length - 1] = [a - x, b - y];
        cur.v.push([nx, ny]); cur.i.push([c - nx, e - ny]); cur.o.push([0, 0]);
        x = nx; y = ny;
    };
    while (i < tok.length) {
        if (/[A-Z]/.test(tok[i])) cmd = tok[i++];
        if (cmd === 'M') { cur = { i: [], o: [], v: [], c: false }; subs.push(cur); line(num(), num()); cmd = 'L'; }
        else if (cmd === 'L') line(num(), num());
        else if (cmd === 'H') line(num(), y);
        else if (cmd === 'V') line(x, num());
        else if (cmd === 'C') curve(num(), num(), num(), num(), num(), num());
        else if (cmd === 'A') {
            const r = num(); num(); num();
            const lf = num(), sf = num(), nx = num(), ny = num();
            for (const s of arc(x, y, r, lf, sf, nx, ny)) curve(...s);
        } else if (cmd === 'Z') {
            // 末点与起点重合时并掉，否则接缝处的圆角连接会多出一个折点
            const n = cur.v.length - 1;
            if (n > 0 && Math.hypot(cur.v[n][0] - cur.v[0][0], cur.v[n][1] - cur.v[0][1]) < 0.01) {
                cur.i[0] = cur.i[n];
                cur.v.pop(); cur.i.pop(); cur.o.pop();
            }
            cur.c = true;
        }
    }
    const r2 = a => a.map(p => p.map(round));
    return subs.map(s => ({ ty: 'sh', ks: { a: 0, k: { i: r2(s.i), o: r2(s.o), v: r2(s.v), c: s.c } } }));
}

const circle = (cx, cy, r) => path(`M${cx} ${cy - r}A${r} ${r} 0 1 1 ${cx} ${cy + r}A${r} ${r} 0 1 1 ${cx} ${cy - r}Z`);

/** 圆角矩形；radii 为四角半径（左上、右上、右下、左下）或单个数。 */
function rrect(x, y, w, h, radii) {
    return poly([[x, y], [x + w, y], [x + w, y + h], [x, y + h]], radii);
}

/** 圆角多边形，每个角用一段三次曲线过渡。 */
function poly(pts, radii) {
    const n = pts.length, rs = Array.isArray(radii) ? radii : pts.map(() => radii);
    let d = '';
    pts.forEach((p, i) => {
        const a = pts[(i + n - 1) % n], b = pts[(i + 1) % n], r = rs[i];
        const to = q => { const l = Math.hypot(q[0] - p[0], q[1] - p[1]); return [(q[0] - p[0]) / l, (q[1] - p[1]) / l]; };
        const u = to(a), v = to(b);
        const s = [p[0] + u[0] * r, p[1] + u[1] * r], e = [p[0] + v[0] * r, p[1] + v[1] * r];
        d += `${i ? 'L' : 'M'}${s.join(' ')}`;
        if (r) d += `C${s[0] - u[0] * r * .552} ${s[1] - u[1] * r * .552} ${e[0] - v[0] * r * .552} ${e[1] - v[1] * r * .552} ${e.join(' ')}`;
    });
    return path(d.replace(/(\d)-/g, '$1 -') + 'Z');
}

/** 月牙：大圆被右上方的小圆咬掉一块。 */
function crescent(cx, cy, R, bx, by, Rb) {
    const dx = bx - cx, dy = by - cy, d = Math.hypot(dx, dy);
    const a = (d * d + R * R - Rb * Rb) / (2 * d), h = Math.sqrt(R * R - a * a);
    const mx = cx + a * dx / d, my = cy + a * dy / d;
    const p = [mx + h * dy / d, my - h * dx / d], q = [mx - h * dy / d, my + h * dx / d];
    const big = d * d + Rb * Rb < R * R ? 1 : 0;
    return path(`M${p.join(' ')}A${R} ${R} 0 ${a > 0 ? 1 : 0} 0 ${q.join(' ')}A${Rb} ${Rb} 0 ${big} 1 ${p.join(' ')}Z`);
}

// ---------- 上色 ----------

const fill = (c, o = 100, rule = 1) => ({ ty: 'fl', nm: 'Paint', c: { a: 0, k: [...hex(c), 1] }, o: { a: 0, k: o }, r: rule });
const stroke = (c, w, o = 100) => ({ ty: 'st', nm: 'Paint', c: { a: 0, k: [...hex(c), 1] }, o: { a: 0, k: o }, w: { a: 0, k: w }, lc: 2, lj: 2 });
// ---------- 动画 ----------

const EASE = { soft: [.33, 0, .2, 1], inout: [.6, 0, .25, 1], fall: [.55, 0, .9, .6], rise: [.15, .6, .35, 1] };

/**
 * 关键帧属性。kfs 为 [[帧, 值, 到下一帧的缓动?], …]，缓动可写 'hold'；单个值即静态。
 * 单轴偏移由调用方先展开成向量。
 */
function prop(kfs) {
    if (!Array.isArray(kfs) || !Array.isArray(kfs[0])) return { a: 0, k: kfs };
    const arr = v => Array.isArray(v) ? v.map(round) : [round(v)];
    return {
        a: 1,
        k: kfs.map(([t, v, ease = 'soft'], i) => {
            const k = { t, s: arr(v) };
            if (i === kfs.length - 1) return k;
            if (ease === 'hold') return { ...k, h: 1 };
            const [a, b, c, d] = EASE[ease];
            return { ...k, i: { x: [c], y: [d] }, o: { x: [a], y: [b] } };
        }),
    };
}

/** 绕 (x,y) 的变换：r 旋转、s 缩放（数或 [x,y]）、dy/dx 位移、o 不透明度，均为关键帧数组。 */
function pivot(x, y, m = {}, base = {}) {
    const xy = v => Array.isArray(v) ? [...v, 100] : [v, v, 100];
    let p = [x, y, 0];
    if (m.dy) p = m.dy.map(([t, v, e]) => [t, [x, y + v, 0], e]);
    if (m.d) p = m.d.map(([t, v, e]) => [t, [x + v[0], y + v[1], 0], e]);
    const add = base.r ?? 0;
    return {
        o: prop(m.o ?? 100),
        r: prop(m.r ? m.r.map(([t, v, e]) => [t, v + add, e]) : add),
        p: prop(p),
        a: prop(base.local ? [0, 0, 0] : [x, y, 0]),
        s: prop(m.s ? m.s.map(([t, v, e]) => [t, xy(v), e]) : [100, 100, 100]),
    };
}

/** 一组路径加上色；书写顺序为自下而上。 */
const group = (paths, ...paints) => ({
    ty: 'gr', nm: 'Shape',
    it: [...paths, ...paints, { ty: 'tr', p: { a: 0, k: [0, 0] }, a: { a: 0, k: [0, 0] }, s: { a: 0, k: [100, 100] }, r: { a: 0, k: 0 }, o: { a: 0, k: 100 } }],
});

const trim = (s, e) => ({ ty: 'tm', nm: 'Trim', s: prop(s), e: prop(e), o: { a: 0, k: 0 }, m: 1 });

/** 图层；groups 自下而上书写。 */
const layer = (name, ks, groups, parent) => ({ name, ks, groups, parent });

/** 组装成 Lottie 文档；layers 自下而上书写。 */
function doc(name, layers) {
    const ind = Object.fromEntries(layers.map((l, i) => [l.name, layers.length - i]));
    return {
        v: '5.9.6', fr: FPS, ip: 0, op: FRAMES, w: 64, h: 64, nm: name, ddd: 0, assets: [],
        layers: layers.map(l => ({
            ddd: 0, ind: ind[l.name], ty: 4, nm: l.name, ...(l.parent ? { parent: ind[l.parent] } : {}), sr: 1,
            ks: l.ks, ao: 0, shapes: [...l.groups].reverse(), ip: 0, op: FRAMES, st: 0, bm: 0,
        })).reverse(),
    };
}

module.exports = { path, circle, rrect, crescent, fill, stroke, pivot, group, trim, layer, doc };
