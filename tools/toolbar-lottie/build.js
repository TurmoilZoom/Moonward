// 重新生成首页功能栏图标：node build.js（需要 LottieGen：dotnet tool install -g LottieGen）
// 写入 src/Starward/static/Toolbar*.json 和 src/Starward/AnimatedVisuals/Toolbar*.cs
const fs = require('fs'), path = require('path');
const { execFileSync } = require('child_process');
const icons = require('./icons');

const app = path.join(__dirname, '../../src/Starward');
for (const [icon, json] of Object.entries(icons)) {
    const file = `Toolbar${icon}.json`;
    fs.writeFileSync(path.join(app, 'static', file), JSON.stringify(json));
    // 严格模式的参数实际叫 -Strict；LottieGen 帮助里写的 -StrictMode 会被当成无效参数
    execFileSync('LottieGen', ['-Language', 'CSharp', '-Namespace', 'Starward.AnimatedVisuals', '-Public', '-Strict', '-WinUIVersion', '3.0',
        '-InputFile', file, '-OutputFolder', path.join(app, 'AnimatedVisuals')], { cwd: path.join(app, 'static') });
}
