// BUKA 安装器前端逻辑
function $(id) { return document.getElementById(id); }
function winCmd(cmd) { if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage(cmd); }

// 标题栏拖动
(function () {
  const bar = document.querySelector('.titlebar');
  if (!bar) return;
  const isCtrl = t => t && t.closest('.win-controls');
  bar.addEventListener('mousedown', e => { if (e.button === 0 && !isCtrl(e.target)) winCmd('drag'); });
})();

const Backend = (function () {
  const isWebView = !!(window.chrome && window.chrome.webview);
  let nextId = 1;
  const pending = new Map();
  if (isWebView) {
    window.chrome.webview.addEventListener('message', e => {
      const m = e.data;
      if (!m || typeof m !== 'object' || typeof m.t !== 'string') return;
      const p = pending.get(m.id);
      if (p) { pending.delete(m.id); p.resolve(m); }
    });
  }
  return {
    isWebView,
    invoke(type, extra) {
      return new Promise((resolve, reject) => {
        if (!isWebView) { reject(new Error('请在桌面安装器中运行')); return; }
        const id = String(nextId++);
        pending.set(id, { resolve, reject });
        window.chrome.webview.postMessage(Object.assign({ t: type, id }, extra || {}));
        setTimeout(() => { if (pending.has(id)) { pending.delete(id); reject(new Error(type + ' 超时')); } }, 600000);
      });
    },
  };
})();

let defaultDir = '';

async function refreshInfo() {
  const m = await Backend.invoke('get-info');
  defaultDir = m.defaultDir;
  $('dir').value = m.installedDir || m.defaultDir;
  $('info').textContent = '架构：' + m.arch + (m.installedDir ? ' · 已安装' : '');
  if (m.installedDir) {
    $('install').textContent = '重新安装';
    $('uninstall').style.display = '';
  }
}

$('browse').addEventListener('click', async () => {
  const m = await Backend.invoke('select-dir', { current: $('dir').value });
  if (m.dir) $('dir').value = m.dir;
});

$('install').addEventListener('click', async () => {
  const dir = $('dir').value.trim();
  if (!dir) { alert('请选择安装目录'); return; }
  const desktopIcon = $('desktopIcon').checked;
  const startMenu = $('startMenu').checked;
  $('install').disabled = true;
  $('progress').style.display = '';
  $('ptext').textContent = '正在解压安装（文件较大，请稍候）…';
  // 假进度动画（真实解压进度不可得，用脉冲）
  let p = 0;
  const timer = setInterval(() => { p = Math.min(p + 3, 92); $('fill').style.width = p + '%'; }, 120);
  try {
    const m = await Backend.invoke('install', { dir, desktopIcon, startMenu });
    clearInterval(timer);
    if (m.ok) {
      $('fill').style.width = '100%';
      $('ptext').textContent = '安装完成！';
      setTimeout(() => { $('progress').style.display = 'none'; }, 1200);
      $('install').disabled = false;
      $('install').textContent = '重新安装';
      $('uninstall').style.display = '';
      if (confirm('安装完成！是否立即启动 BUKA？')) Backend.invoke('launch', { exe: m.exe });
    } else {
      $('ptext').textContent = '安装失败：' + (m.error || '未知错误');
      $('install').disabled = false;
    }
  } catch (e) {
    clearInterval(timer);
    $('ptext').textContent = '安装失败：' + e.message;
    $('install').disabled = false;
  }
});

$('uninstall').addEventListener('click', async () => {
  if (!confirm('确定卸载 BUKA 吗？将删除安装目录和快捷方式。')) return;
  $('uninstall').disabled = true;
  try {
    const m = await Backend.invoke('uninstall');
    if (m.ok) {
      $('dir').value = defaultDir;
      $('install').textContent = '安装';
      $('uninstall').style.display = 'none';
      $('info').textContent = '架构：' + $('info').textContent.replace('架构：','');
      alert('已卸载');
    } else {
      alert('卸载失败：' + (m.error || '未知错误'));
    }
  } catch (e) { alert('卸载失败：' + e.message); }
  $('uninstall').disabled = false;
});

refreshInfo().catch(() => {});
