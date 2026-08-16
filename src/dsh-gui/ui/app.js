  // ===== harness backend bridge (WebView2 <-> C# <-> dsh web) =====
  function $(id) { return document.getElementById(id); }
  const Backend = (function () {
    const isWebView = !!(window.chrome && window.chrome.webview);
    let nextId = 1;
    const pending = new Map();
    const streams = new Map();
    const progressHandlers = new Map();
    let status = { connected: false, error: null };
    let onStatus = null;
    if (isWebView) {
      window.chrome.webview.addEventListener('message', e => {
        const m = e.data;
        if (!m || typeof m !== 'object' || typeof m.t !== 'string') return;
        if (m.t === 'rpc') { const p = pending.get(m.id); if (p) { pending.delete(m.id); p.resolve(m.result); } }
        else if (m.t === 'rpc-err') { const p = pending.get(m.id); if (p) { pending.delete(m.id); p.reject(new Error(m.error)); } }
        else if (m.t === 'frame') { const s = streams.get(m.id); if (s) s.onFrame(m.frame); }
        else if (m.t === 'stream-closed') { streams.delete(m.id); }
        else if (m.t === 'status') { status = m; if (onStatus) onStatus(m); }
        else if (m.t === 'version' || m.t === 'update-result' || m.t === 'ocr-result') { const p = pending.get(m.id); if (p) { pending.delete(m.id); p.resolve(m); } }
        else if (m.t === 'ollama-status' || m.t === 'ollama-result') { const p = pending.get(m.id); if (p) { pending.delete(m.id); progressHandlers.delete(m.id); p.resolve(m); } }
        else if (m.t === 'ollama-progress') { const h = progressHandlers.get(m.id); if (h) h(m.msg); }
        else if (m.t === 'dl-list') { const p = pending.get(m.id); if (p) { pending.delete(m.id); p.resolve(m); } }
        else if (m.t === 'dl-update') { handleDlUpdate(m.task); }
        else if (m.t === 'search' || m.t === 'skill-search' || m.t === 'skill-install' || m.t === 'mcp-search' || m.t === 'mcp-install' || m.t === 'provider-save' || m.t === 'provider-discover' || m.t === 'kb-list' || m.t === 'kb-upload' || m.t === 'kb-delete' || m.t === 'kb-search' || m.t === 'github-test' || m.t === 'file-extract' || m.t === 'secret-encrypt' || m.t === 'secret-decrypt' || m.t === 'backup-export' || m.t === 'backup-import' || m.t === 'ms-download') { const p = pending.get(m.id); if (p) { pending.delete(m.id); p.resolve(m); } }
      });
    }
    return {
      isWebView,
      get connected() { return status.connected; },
      setStatusHandler(fn) { onStatus = fn; },
      call(method, payload) {
        return new Promise((resolve, reject) => {
          if (!isWebView) { reject(new Error('未在 WebView 中运行，请在桌面程序中打开')); return; }
          const id = String(nextId++);
          pending.set(id, { resolve, reject });
          window.chrome.webview.postMessage({ t: 'rpc', id, method, payload: payload || {} });
          setTimeout(() => { if (pending.has(id)) { pending.delete(id); reject(new Error(method + ' 超时')); } }, 180000);
        });
      },
      respond(rpcId, value) { if (isWebView) window.chrome.webview.postMessage({ t: 'respond', rpcId, value }); },
      send(type, extra) { if (isWebView) window.chrome.webview.postMessage(Object.assign({ t: type }, extra || {})); },
      invoke(type, extra) {
        return new Promise((resolve, reject) => {
          if (!isWebView) { reject(new Error('未在 WebView 中运行')); return; }
          const id = String(nextId++);
          pending.set(id, { resolve, reject });
          window.chrome.webview.postMessage(Object.assign({ t: type, id }, extra || {}));
          setTimeout(() => { if (pending.has(id)) { pending.delete(id); reject(new Error(type + ' 超时')); } }, 300000);
        });
      },
      invokeProgress(type, extra, onProgress) {
        return new Promise((resolve, reject) => {
          if (!isWebView) { reject(new Error('未在 WebView 中运行')); return; }
          const id = String(nextId++);
          pending.set(id, { resolve, reject });
          if (onProgress) progressHandlers.set(id, onProgress);
          window.chrome.webview.postMessage(Object.assign({ t: type, id }, extra || {}));
          setTimeout(() => { if (pending.has(id)) { pending.delete(id); progressHandlers.delete(id); reject(new Error(type + ' 超时')); } }, 1800000);
        });
      },
      openStream(stream, onFrame) {
        if (!isWebView) return () => {};
        const id = String(nextId++);
        streams.set(id, { onFrame });
        window.chrome.webview.postMessage({ t: 'open', id, stream });
        return () => { streams.delete(id); window.chrome.webview.postMessage({ t: 'close', id }); };
      },
    };
  })();

  function rpc(method, payload) {
    return Backend.call(method, payload || {}).then(result => {
      if (result && result.ok === true) return result.value;
      const msg = result && result.error ? (result.error.message || result.error.code) : ('RPC ' + method + ' 失败');
      throw new Error(msg);
    });
  }
  function setConn(state, text, title) {
    const el = $('conn'); if (!el) return;
    el.textContent = text || '';
    el.className = 'conn ' + state;
    if (title) el.title = title;
  }
  function hash(s) { let h = 0; for (let i = 0; i < s.length; i++) { h = (h * 31 + s.charCodeAt(i)) | 0; } return Math.abs(h); }
  function switchView(name) {
    document.querySelectorAll('.nav-item').forEach(x => x.classList.toggle('active', x.dataset.view === name));
    document.querySelectorAll('.view').forEach(v => v.classList.toggle('active', v.dataset.view === name));
  }

  function winCmd(cmd) { if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage(cmd); }
  function togglePin() {
    const btn = document.getElementById('pinBtn');
    if (btn) btn.classList.toggle('pinned');
    winCmd('pin');
  }
  // Frameless window drag: titlebar mousedown initiates a native window move.
  (function () {
    const bar = document.querySelector('.titlebar');
    if (!bar) return;
    const isControl = t => t && (t.closest('.win-controls') || t.closest('.conn'));
    bar.addEventListener('mousedown', e => { if (e.button === 0 && !isControl(e.target)) winCmd('drag'); });
    bar.addEventListener('dblclick', e => { if (!isControl(e.target)) winCmd('maximize'); });
  })();
  // Frameless window resize: detect edge proximity and drive native resize.
  (function () {
    const B = 8;
    const CURSORS = { l:'ew-resize', r:'ew-resize', t:'ns-resize', b:'ns-resize', tl:'nwse-resize', tr:'nesw-resize', bl:'nesw-resize', br:'nwse-resize' };
    function edgeDir(e) {
      const w = window.innerWidth, h = window.innerHeight;
      let d = '';
      if (e.clientY <= B) d += 't'; else if (e.clientY >= h - B) d += 'b';
      if (e.clientX <= B) d += 'l'; else if (e.clientX >= w - B) d += 'r';
      return d;
    }
    document.addEventListener('mousemove', e => {
      const d = edgeDir(e);
      document.body.style.cursor = d ? (CURSORS[d] || 'default') : '';
    });
    document.addEventListener('mousedown', e => {
      if (e.button !== 0) return;
      const d = edgeDir(e);
      if (d) winCmd('resize:' + d);
    });
  })();
  function toast(m) { const t = document.getElementById('toast'); t.textContent = m; t.classList.add('show'); clearTimeout(t._h); t._h = setTimeout(() => t.classList.remove('show'), 1800); }
  function esc(s) { return String(s).replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;'); }

  // ---- markdown ----
  const KW = {
    js:['const','let','var','function','return','if','else','for','while','class','extends','new','import','export','from','default','this','true','false','null','async','await','try','catch','throw','typeof','instanceof','in','of'],
    ts:['const','let','var','function','return','if','else','for','while','class','extends','new','import','export','from','default','this','true','false','null','async','await','try','catch','throw','typeof','instanceof','in','of','interface','type','enum','readonly','implements'],
    py:['def','return','if','elif','else','for','while','class','import','from','as','try','except','finally','with','lambda','pass','break','continue','None','True','False','and','or','not','in','is','global','nonlocal','async','await'],
    sh:['if','then','else','fi','for','while','do','done','case','esac','function','echo','cd','ls','pwd','export','set','unset','local','return','exit','grep','sed','awk'],
    bash:['if','then','else','fi','for','while','do','done','case','esac','function','echo','cd','ls','pwd','export','set','unset','local','return','exit','grep','sed','awk'],
  };
  function highlight(code, lang) {
    const e = esc(code);
    const kws = KW[lang]; if (!kws) return e;
    const pattern = /(\/\/[^\n]*|\/\*[\s\S]*?\*\/|#.*|"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)*'|`(?:[^`\\]|\\.)*`|\b\d+(?:\.\d+)?\b|\b(?:KEYWORDS)\b)/g;
    const re = new RegExp(pattern.source.replace('KEYWORDS', kws.join('|')), 'g');
    return e.replace(re, m => {
      let c = 'pln';
      if (/^\/\//.test(m) || /^\/\*/.test(m) || /^#/.test(m)) c = 'com';
      else if (/^["'`]/.test(m)) c = 'str';
      else if (/^\d/.test(m)) c = 'num';
      else c = 'kwd';
      return '<span class="tok-' + c + '">' + m + '</span>';
    });
  }
  function inline(s) {
    let h = esc(s);
    h = h.replace(/`([^`]+)`/g, '<code>$1</code>');
    h = h.replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>');
    h = h.replace(/\[([^\]]+)\]\(([^)]+)\)/g, (m, text, url) => {
      const safe = safeUrl(url);
      return safe === null ? text : '<a href="' + safe + '" target="_blank" rel="noopener">' + text + '</a>';
    });
    return h;
  }
  function safeUrl(url) {
    const u = String(url).trim();
    if (/^https?:\/\//i.test(u)) return u;              // 允许 http/https 绝对链接
    if (/^[a-z][a-z0-9+.-]*:/i.test(u)) return null;    // 拒绝 javascript:、data: 等任意协议
    return u;                                           // 其余视为相对路径，允许
  }
  function renderTable(rows) {
    const parse = r => r.trim().replace(/^\||\|$/g,'').split('|').map(c => c.trim());
    const data = rows.map(parse);
    let h = '<table><thead><tr>'; data[0].forEach(c => { h += '<th>' + inline(c) + '</th>'; }); h += '</tr></thead><tbody>';
    let start = 1; if (data[1] && data[1].every(c => /^[-:]+$/.test(c))) start = 2;
    for (let r = start; r < data.length; r++) { h += '<tr>'; data[r].forEach(c => { h += '<td>' + inline(c) + '</td>'; }); h += '</tr>'; }
    return h + '</tbody></table>';
  }
  function markdown(text) {
    const lines = String(text).split('\n');
    let html = '', i = 0, inFence = false, lang = '', buf = [];
    const flush = () => { html += '<div class="code-block"><div class="code-head"><span>' + esc(lang || 'code') + '</span><button class="copy-btn">复制</button></div><pre><code>' + highlight(buf.join('\n'), lang) + '</code></pre></div>'; buf = []; };
    while (i < lines.length) {
      const line = lines[i].replace(/\r$/, '');
      const fm = line.match(/^```([\w+-]*)\s*$/);
      if (fm) { if (!inFence) { inFence = true; lang = fm[1]; buf = []; } else { inFence = false; flush(); } i++; continue; }
      if (inFence) { buf.push(line); i++; continue; }
      if (/^\s*$/.test(line)) { i++; continue; }
      const hd = line.match(/^(#{1,6})\s+(.*)/);
      if (hd) { html += '<h' + hd[1].length + '>' + inline(hd[2]) + '</h' + hd[1].length + '>'; i++; continue; }
      if (/^\s*(---+|\*\*\*+)\s*$/.test(line)) { html += '<hr>'; i++; continue; }
      if (/^\s*[-*+]\s+/.test(line)) { html += '<ul>'; while (i < lines.length && (m = lines[i].match(/^\s*[-*+]\s+(.*)/))) { html += '<li>' + inline(m[1]) + '</li>'; i++; } html += '</ul>'; continue; }
      if (/^\s*\d+[.)]\s+/.test(line)) { html += '<ol>'; while (i < lines.length && (m = lines[i].match(/^\s*\d+[.)]\s+(.*)/))) { html += '<li>' + inline(m[1]) + '</li>'; i++; } html += '</ol>'; continue; }
      if (/^\s*>\s?/.test(line)) { html += '<blockquote>' + inline(line.replace(/^\s*>\s?/, '')) + '</blockquote>'; i++; continue; }
      if (/^\s*\|.+\|\s*$/.test(line)) { const rows = []; while (i < lines.length && /^\s*\|.+\|\s*$/.test(lines[i])) { rows.push(lines[i]); i++; } html += renderTable(rows); continue; }
      html += '<p>' + inline(line) + '</p>'; i++;
    }
    if (inFence) flush();
    return html;
  }
  function bindCopy(root) {
    root.querySelectorAll('.code-block').forEach(cb => {
      const btn = cb.querySelector('.copy-btn'), pre = cb.querySelector('pre');
      btn.addEventListener('click', () => {
        navigator.clipboard.writeText(pre.textContent).then(() => { btn.textContent = '已复制'; setTimeout(() => btn.textContent = '复制', 1200); }).catch(() => {});
      });
    });
  }

  // ---- working modes / skills (dynamic, backed by harness) ----
  const FALLBACK_SKILLS = [
    { name:'bug-hunt', description:'复现并定位问题，给出最小修复和验证路径。' },
    { name:'code-review', description:'审查代码变更，优先发现缺陷、回归和缺失测试。' },
    { name:'cordis-plugin-development', description:'创建、修改、调试动态 Cordis 插件。' },
    { name:'editing-cordis-compositions', description:'创建、修改、校验 harness 的 Cordis 组合。' },
    { name:'frontend-polish', description:'优化界面细节、响应式状态和视觉一致性。' },
    { name:'minimax-docx', description:'专业 Word 文档的创建、编辑与排版。' },
    { name:'minimax-pdf', description:'高质量 PDF 生成、表单填写、设计重排。' },
    { name:'minimax-xlsx', description:'Excel 读写、分析、公式重算、专业格式。' },
    { name:'pptx-generator', description:'生成、编辑、读取 PowerPoint 演示文稿。' },
    { name:'release-notes', description:'整理面向用户的发布说明和升级注意事项。' },
  ];
  let SKILLS = FALLBACK_SKILLS;
  let MODES = [
    { id:'chat', name:'聊天模式', ds:'纯对话，不调用工具。' },
    { id:'standard', name:'标准模式', ds:'功能完整的编码 Agent。' },
    { id:'code', name:'PTC 模式', ds:'标准模式 + Code Mode SDK。' },
    { id:'minimal', name:'极简模式', ds:'双工具编码 Agent。' },
    { id:'cordis', name:'创造模式', ds:'自定义 Agent preset。' },
  ];
  let curMode = 'cordis';
  let workspace = null;
  function modePresetId() { return curMode === 'chat' ? undefined : curMode; }
  function renderModeSelect() {
    const sel = document.getElementById('modeSelect'); sel.innerHTML = '';
    MODES.forEach(m => { const o = document.createElement('option'); o.value = m.id; o.textContent = m.name; sel.appendChild(o); });
    sel.value = curMode;
  }
  function renderWorkmodes() {
    const box = document.getElementById('workmodes'); box.innerHTML = '';
    MODES.forEach(m => { const c = document.createElement('div'); c.className = 'wm-card glass' + (m.id === curMode ? ' active' : ''); c.innerHTML = '<div class="nm">' + esc(m.name) + '</div><div class="ds">' + esc(m.ds) + '</div>'; c.addEventListener('click', () => setMode(m.id)); box.appendChild(c); });
  }
  function setMode(id) { curMode = id; renderModeSelect(); renderWorkmodes(); persistMeta(); toast('已切换到「' + MODES.find(x => x.id === id).name + '」'); }
  function renderSkills() {
    const grid = document.getElementById('skillGrid'); grid.innerHTML = '';
    SKILLS.forEach(s => { const c = document.createElement('div'); c.className = 'skill-card glass'; c.setAttribute('draggable','true'); c.innerHTML = '<div class="name">' + esc(s.name) + '</div><div class="desc">' + esc(s.description || s.whenToUse || '') + '</div><span class="tag">可拖拽</span>'; grid.appendChild(c); });
  }
  async function refreshSkills(sessionId) {
    try {
      const res = await rpc('skill.list', { sessionId });
      if (res.skills && res.skills.length) { SKILLS = res.skills; renderSkills(); }
    } catch (e) {}
  }

  // ---- conversations + persistence (harness-backed) + groups (project) ----
  let groups = [];
  try { const g = localStorage.getItem('dsh-groups'); if (g) groups = JSON.parse(g); } catch (e) {}
  if (!Array.isArray(groups) || !groups.length) groups = [{ id: 1, name: '默认分组' }];
  let activeGroupId = groups[0].id;
  try { const ag = localStorage.getItem('dsh-active-group'); if (ag) { const n = Number(ag); if (groups.some(x => x.id === n)) activeGroupId = n; } } catch (e) {}

  let convs = [ { id:1, sessionId:null, title:'新会话', msgs:[], closed:false, createdAt: Date.now(), loaded:true, mode:null, groupId: groups[0].id } ];
  let activeId = 1, seq = 2, groupSeq = Math.max(...groups.map(g => g.id)) + 1;
  function meta(c) { return { id:c.id, sessionId:c.sessionId, title:c.title, closed:c.closed, createdAt:c.createdAt, mode:c.mode, groupId:c.groupId }; }
  function persistMeta() { try { localStorage.setItem('dsh-convs', JSON.stringify(convs.map(meta))); localStorage.setItem('dsh-active', String(activeId)); localStorage.setItem('dsh-mode', curMode); localStorage.setItem('dsh-groups', JSON.stringify(groups)); localStorage.setItem('dsh-active-group', String(activeGroupId)); } catch(e){} }
  function openConvs() { return convs.filter(c => !c.closed && c.groupId === activeGroupId); }
  function convBySession(sessionId) { return convs.find(c => c.sessionId === sessionId); }
  function renderGroupTabs() {
    const bar = document.getElementById('groupBar'); bar.innerHTML = '';
    groups.forEach(g => {
      const t = document.createElement('button'); t.className = 'group-tab' + (g.id === activeGroupId ? ' active' : '');
      t.textContent = g.name;
      t.addEventListener('click', () => { activeGroupId = g.id; const c = openConvs()[0]; if (c) activeId = c.id; persistMeta(); renderGroupTabs(); renderTabs(); renderMsgs(); applyCtxBar(); refreshKb(); });
      bar.appendChild(t);
    });
    const add = document.createElement('button'); add.className = 'group-add'; add.textContent = '＋ 分组';
    add.addEventListener('click', createGroup);
    bar.appendChild(add);
  }
  function createGroup() {
    document.getElementById('groupName').value = '';
    document.getElementById('groupModal').classList.add('show');
    document.getElementById('groupName').focus();
  }
  function confirmCreateGroup() {
    const name = document.getElementById('groupName').value.trim();
    if (!name) { toast('请输入分组名称'); return; }
    document.getElementById('groupModal').classList.remove('show');
    const g = { id: groupSeq++, name };
    groups.push(g);
    activeGroupId = g.id;
    const c = { id: seq++, sessionId:null, title:'新会话', msgs:[], closed:false, createdAt: Date.now(), loaded:true, mode:null, groupId: g.id };
    convs.push(c); activeId = c.id;
    persistMeta(); renderGroupTabs(); renderTabs(); renderMsgs(); applyCtxBar();
  }
  document.getElementById('groupOk').addEventListener('click', confirmCreateGroup);
  document.getElementById('groupCancel').addEventListener('click', () => document.getElementById('groupModal').classList.remove('show'));
  document.getElementById('groupClose').addEventListener('click', () => document.getElementById('groupModal').classList.remove('show'));
  document.getElementById('groupName').addEventListener('keydown', e => { if (e.key === 'Enter') confirmCreateGroup(); });
  function renderTabs() {
    const bar = document.getElementById('convTabs'); bar.innerHTML = '';
    openConvs().forEach(c => { const t = document.createElement('button'); t.className = 'conv-tab' + (c.id === activeId ? ' active' : ''); t.innerHTML = '<span>' + esc(c.title) + '</span><span class="x" data-close="' + c.id + '">×</span>'; t.addEventListener('click', e => { if (e.target.dataset.close) { closeConv(Number(e.target.dataset.close)); return; } activeId = c.id; persistMeta(); renderTabs(); renderMsgs(); applyCtxBar(); refreshModelSelect(); if (c.sessionId && !c.loaded) loadHistory(c); }); bar.appendChild(t); });
    const add = document.createElement('button'); add.className = 'conv-add'; add.textContent = '+';
    add.addEventListener('click', newConv);
    bar.appendChild(add);
  }
  function newConv() {
    const c = { id: seq++, sessionId:null, title:'新会话', msgs:[], closed:false, createdAt: Date.now(), loaded:true, mode:null, groupId: activeGroupId };
    convs.push(c); activeId = c.id;
    persistMeta(); renderTabs(); renderMsgs(); applyCtxBar();
  }
  function closeConv(id) { if (openConvs().length <= 1) { toast('至少保留一个会话'); return; } const c = convs.find(x => x.id === id); if (c) c.closed = true; if (activeId === id) activeId = openConvs()[0].id; persistMeta(); renderTabs(); renderMsgs(); applyCtxBar(); }
  function openConv(id) { const c = convs.find(x => x.id === id); if (c) c.closed = false; activeId = id; persistMeta(); renderTabs(); renderMsgs(); switchView('chat'); applyCtxBar(); }
  function activeConv() { return convs.find(c => c.id === activeId) || openConvs()[0]; }

  function renderEmpty() {
    const box = document.getElementById('chatMsgs');
    box.innerHTML = '<div class="empty"><h1>BUKA</h1><p>液态玻璃风格的 Agent · 当前工作方式：' + esc(MODES.find(m => m.id === curMode).name) + '</p><div class="suggestions">' +
      '<button class="sugg glass">介绍一下这个项目的结构</button>' +
      '<button class="sugg glass">帮我调试一个报错</button>' +
      '<button class="sugg glass">写一段代码并解释</button>' +
      '<button class="sugg glass">优化现有代码</button>' +
      '</div></div>';
    box.querySelectorAll('.sugg').forEach(b => b.addEventListener('click', () => { const inp = document.getElementById('chatInput'); inp.value = b.textContent.trim(); inp.focus(); }));
  }
  function renderAtts(atts) {
    if (!atts || !atts.length) return '';
    let h = '<div class="msg-atts">';
    atts.forEach(a => { if (a.isImg) h += '<div class="att img"><img src="' + a.dataUrl + '"></div>'; else h += '<div class="att file">📄 ' + esc(a.name) + '</div>'; });
    return h + '</div>';
  }
  function toolCardEl(t) {
    const card = document.createElement('div'); card.className = 'tool-card';
    const st = t.error ? '✕' : (t.done ? '✓' : '⠿');
    const stColor = t.error ? '#ff9aa8' : (t.done ? '#8fe7c5' : '#9ecbff');
    const dur = t.done && t.ms ? (t.ms / 1000).toFixed(1) + 's' : '…';
    card.innerHTML = '<div class="tool-head"><span class="st" style="color:' + stColor + '">' + st + '</span><span class="tname">' + esc(t.name) + '</span><span class="tcmd">' + esc((t.args || '').slice(0, 80)) + '</span><span class="tdur">' + dur + '</span></div>' + (t.output ? '<div class="tool-body" style="display:none">' + esc(t.output) + '</div>' : '');
    if (t.output) card.querySelector('.tool-head').addEventListener('click', () => { const b = card.querySelector('.tool-body'); b.style.display = b.style.display === 'none' ? 'block' : 'none'; });
    return card;
  }
  function renderMsgs() {
    const box = document.getElementById('chatMsgs');
    const conv = activeConv();
    if (!conv || conv.msgs.length === 0) { renderEmpty(); return; }
    box.innerHTML = '';
    conv.msgs.forEach(m => {
      if (m.role === 'tool') { box.appendChild(toolCardEl(m)); return; }
      if (m.role === 'compaction') { box.appendChild(compactionCardEl(m)); return; }
      const d = document.createElement('div'); d.className = 'msg ' + (m.role === 'user' ? 'user' : 'ai');
      if (m.role === 'user') d.innerHTML = esc(m.text || '').replace(/\n/g, '<br>') + renderAtts(m.attachments);
      else d.innerHTML = '<div class="md">' + markdown(m.text || '') + '</div>';
      box.appendChild(d);
    });
    bindCopy(box); box.scrollTop = box.scrollHeight;
  }

  // ---- live streaming (harness-backed) ----
  let muxClose = null;
  let live = null; // { conv, segs:[], elBySeg:[], container, settled, rafPending }
  function ensureMux() { if (!muxClose) muxClose = Backend.openStream('mux', handleFrame); }
  function blockText(content) {
    if (!Array.isArray(content)) return '';
    return content.map(b => (b && b.type === 'text') ? (b.text || '') : '').join('');
  }
  // ---- auto-compaction surfacing + context pressure ----
  let ctxPressureBySession = {};
  let lastCompactionTokens = {};
  function compactionSummary(content) {
    const text = Array.isArray(content) ? content.map(b => (b && b.type === 'text') ? (b.text || '') : '').join('\n') : '';
    const m = text.match(/<compacted-summary>\s*([\s\S]*?)\s*<\/compacted-summary>/);
    return m ? m[1].trim() : text.trim();
  }
  function compactionCardEl(msg) {
    const card = document.createElement('div'); card.className = 'compact-card';
    const note = msg.tokens ? (' · 已压缩 ~' + msg.tokens + ' tokens') : '';
    card.innerHTML = '<div class="compact-head">上下文已自动精简<span class="compact-note">' + esc(note) + '</span><button class="compact-toggle">查看精简内容</button><button class="compact-btn" title="复制精简内容到剪贴板">复制</button><button class="compact-btn" title="下载精简内容为 .md 文件">下载</button></div><div class="compact-body" style="display:none"><div class="md">' + markdown(msg.text || '') + '</div></div>';
    card.querySelector('.compact-toggle').addEventListener('click', () => {
      const b = card.querySelector('.compact-body');
      const open = b.style.display !== 'none';
      b.style.display = open ? 'none' : 'block';
      card.querySelector('.compact-toggle').textContent = open ? '查看精简内容' : '收起精简内容';
    });
    card.querySelectorAll('.compact-btn').forEach(btn => {
      btn.addEventListener('click', () => {
        const text = msg.text || '';
        if (btn.textContent === '复制') {
          navigator.clipboard.writeText(text).then(() => toast('已复制精简内容'), () => toast('复制失败'));
        } else {
          downloadFile('compacted-summary.md', text);
          toast('已开始下载（保存到 Downloads 文件夹）');
        }
      });
    });
    return card;
  }
  function applyCtxBar() {
    const bar = document.getElementById('ctxBar'), fill = document.getElementById('ctxFill'), label = document.getElementById('ctxLabel');
    if (!bar) return;
    const conv = activeConv();
    const p = conv && ctxPressureBySession[conv.sessionId];
    if (!p || !p.contextWindow) { bar.classList.add('hidden'); return; }
    const used = p.projectedTokens !== undefined ? p.projectedTokens : p.pressureTokens;
    if (used === undefined) { bar.classList.add('hidden'); return; }
    bar.classList.remove('hidden');
    const pct = Math.min(100, Math.round(used / p.contextWindow * 100));
    fill.style.width = pct + '%';
    fill.className = 'ctx-fill' + (pct >= 90 ? ' danger' : pct >= 70 ? ' warn' : '');
    label.textContent = '上下文 ' + pct + '%' + (pct >= 70 ? '（接近上限，将自动精简）' : '');
  }
  function handleProjection(frame) {
    const p = frame.payload; if (!p || p.key !== 'contextPressure') return;
    ctxPressureBySession[p.sessionId] = (p.value && typeof p.value === 'object') ? p.value : null;
    const conv = activeConv(); if (conv && conv.sessionId === p.sessionId) applyCtxBar();
  }
  function handleCompactionCheckpoint(conv, data) {
    const text = compactionSummary(data && data.content);
    const tokens = lastCompactionTokens[conv.sessionId] || null;
    if (live && live.conv === conv && !live.settled) {
      appendSeg(live, { kind:'compaction', text, tokens });
    } else {
      conv.msgs.push({ role:'compaction', text, tokens });
      renderMsgs();
    }
    toast('上下文已自动精简');
  }
  function commitLive(l) {
    l.segs.forEach(s => {
      if (s.kind === 'text') l.conv.msgs.push({ role:'ai', text: s.text });
      else if (s.kind === 'compaction') l.conv.msgs.push({ role:'compaction', text: s.text, tokens: s.tokens });
      else l.conv.msgs.push(s);
    });
    persistMeta();
  }
  function ensureLive(conv) {
    if (live && live.conv === conv) return live;
    if (live) { const old = live; live = null; old.settled = true; commitLive(old); }
    const box = document.getElementById('chatMsgs');
    const th = box.querySelector('.thinking'); if (th) th.remove();
    const container = document.createElement('div');
    box.appendChild(container);
    live = { conv, segs: [], elBySeg: [], container, settled: false, rafPending: false };
    return live;
  }
  function appendSeg(l, seg) {
    l.segs.push(seg);
    let el;
    if (seg.kind === 'text') {
      const msg = document.createElement('div'); msg.className = 'msg ai';
      const inner = document.createElement('div'); inner.className = 'md';
      msg.appendChild(inner);
      l.container.appendChild(msg);
      el = { seg, msg, inner };
    } else if (seg.kind === 'compaction') {
      const card = compactionCardEl(seg);
      l.container.appendChild(card);
      el = { seg, card };
    } else {
      const card = toolCardEl(seg);
      l.container.appendChild(card);
      el = { seg, card };
    }
    l.elBySeg.push(el);
    return el;
  }
  function textSeg(l) {
    const last = l.elBySeg[l.elBySeg.length - 1];
    if (last && last.seg.kind === 'text') return last.seg;
    return appendSeg(l, { kind: 'text', text: '' }).seg;
  }
  function paintLive(l) {
    // In-place update only: elements are created once and stay put, so the
    // .msg fade-in never restarts (the source of the flicker).
    const box = document.getElementById('chatMsgs');
    l.elBySeg.forEach(el => {
      if (el.seg.kind !== 'text') return;
      const isLast = el === l.elBySeg[l.elBySeg.length - 1];
      el.inner.innerHTML = markdown(el.seg.text || '') + (!l.settled && isLast ? '<span class="cursor"></span>' : '');
    });
    bindCopy(l.container);
    box.scrollTop = box.scrollHeight;
  }
  function schedulePaint(l) {
    if (l.rafPending) return;
    l.rafPending = true;
    requestAnimationFrame(() => {
      l.rafPending = false;
      if (live === l) paintLive(l);
    });
  }
  function refreshToolCard(el) {
    const seg = el.seg;
    el.card.innerHTML = toolCardEl(seg).innerHTML;
    if (seg.output) {
      el.card.querySelector('.tool-head').addEventListener('click', () => {
        const b = el.card.querySelector('.tool-body');
        b.style.display = b.style.display === 'none' ? 'block' : 'none';
      });
    }
  }
  function handleChunk(conv, chunk) {
    if (!chunk || chunk.type !== 'text-delta') return;
    const l = ensureLive(conv);
    textSeg(l).text += (chunk.text || '');
    schedulePaint(l);
  }
  function handleAssistantMessage(conv, message) {
    const l = ensureLive(conv);
    const finalText = blockText(message && message.content);
    if (finalText) textSeg(l).text = finalText;
    schedulePaint(l);
  }
  const toolCalls = new Map();   // callId -> { name, args }，供审批卡片关联展示具体动作
  function handleToolCall(conv, data) {
    const l = ensureLive(conv);
    if (data.callId) toolCalls.set(data.callId, { name: data.name, args: data.arguments });
    appendSeg(l, { role:'tool', kind:'tool', name:data.name, args:data.arguments, callId:data.callId, output:'', error:false, done:false, start:Date.now() });
    const box = document.getElementById('chatMsgs'); box.scrollTop = box.scrollHeight;
  }
  function handleToolResult(conv, data) {
    if (!live || live.conv !== conv) return;
    const msg = data.message;
    const block = msg && msg.content && msg.content[0];
    const callId = block && block.toolCallId ? block.toolCallId : null;
    const output = block && block.type === 'tool-result' ? blockText(block.content) : (block ? blockText([block]) : '');
    for (let i = live.elBySeg.length - 1; i >= 0; i--) {
      const el = live.elBySeg[i];
      const s = el.seg;
      if (s.kind === 'tool' && s.callId === callId) { s.output = output; s.error = !!data.error || (block && block.isError === true); s.done = true; s.ms = Date.now() - s.start; refreshToolCard(el); break; }
    }
    const box = document.getElementById('chatMsgs'); box.scrollTop = box.scrollHeight;
  }
  function handleTurnEnd(conv) {
    if (live && live.conv === conv) {
      const l = live; live = null; l.settled = true;
      paintLive(l);
      commitLive(l);
      refreshHistory();
    }
  }
  function handleFrame(frame) {
    if (!frame || typeof frame !== 'object') return;
    if (frame.method === 'approval/requested') { handleApproval(frame); return; }
    if (frame.method === 'question/requested') { handleQuestion(frame); return; }
    if (frame.method === 'session/projection') { handleProjection(frame); return; }
    if (frame.method !== 'session/event') return;
    const f = frame.payload; if (!f) return;
    const conv = convBySession(f.sessionId); if (!conv) return;
    const ev = f.event; if (!ev) return;
    if (ev.type === 'compaction/summary') {
      lastCompactionTokens[f.sessionId] = (ev.data && ev.data.shadowedTokenCount) || 0;
    }
    if (conv.id !== activeId) return; // only live-render the visible conversation
    if (ev.type === 'user/message' && ev.data && ev.data.source && ev.data.source.plugin === 'compact') {
      handleCompactionCheckpoint(conv, ev.data);
      return;
    }
    if (ev.type === 'assistant/chunk') handleChunk(conv, ev.data && ev.data.chunk);
    else if (ev.type === 'assistant/message') handleAssistantMessage(conv, ev.data && ev.data.message);
    else if (ev.type === 'tool/call') handleToolCall(conv, ev.data);
    else if (ev.type === 'tool/result') handleToolResult(conv, ev.data);
    else if (ev.type === 'turn/end') handleTurnEnd(conv);
  }
  function handleApproval(frame) {
    const f = frame.payload || {};
    const conv = convBySession(f.sessionId); if (!conv) return;
    const box = document.getElementById('chatMsgs');
    const card = document.createElement('div'); card.className = 'msg ai';
    const reason = f.reason ? ('<div class="approval-reason">' + esc(f.reason) + '</div>') : '';
    // 通过 callId 关联已呈现的工具卡片，展示具体要执行的动作（参数）
    const tc = f.callId ? toolCalls.get(f.callId) : null;
    let argsHtml = '';
    if (tc && tc.args != null) {
      try {
        const argText = typeof tc.args === 'string' ? tc.args : JSON.stringify(tc.args, null, 2);
        argsHtml = '<div class="approval-args"><div class="approval-args-title">要执行的操作：</div><pre>' + esc(String(argText).slice(0, 800)) + '</pre></div>';
      } catch (e) {}
    }
    card.innerHTML =
      '<div class="md"><p><strong>🔐 需要你的授权</strong></p>' +
      '<p>工具「' + esc(f.toolName || '未知工具') + '」请求执行。</p>' + argsHtml + reason +
      '<div class="approval-actions">' +
      '<button class="glass-btn primary" data-outcome="allowed-once">允许</button>' +
      '<button class="glass-btn danger" data-outcome="rejected">拒绝</button>' +
      '</div></div>';
    card.querySelector('[data-outcome="allowed-once"]').addEventListener('click', () => {
      Backend.respond(frame.rpcId, { sessionId: f.sessionId, approvalId: f.approvalId, outcome: 'allowed-once' });
      card.innerHTML = '<div class="md"><p>✅ 已允许执行「' + esc(f.toolName || '') + '」</p></div>';
    });
    card.querySelector('[data-outcome="rejected"]').addEventListener('click', () => {
      Backend.respond(frame.rpcId, { sessionId: f.sessionId, approvalId: f.approvalId, outcome: 'rejected' });
      card.innerHTML = '<div class="md"><p>🚫 已拒绝。</p></div>';
    });
    box.appendChild(card); box.scrollTop = box.scrollHeight;
  }
  function handleQuestion(frame) {
    const f = frame.payload || {};
    const conv = convBySession(f.sessionId); if (!conv) return;
    const box = document.getElementById('chatMsgs');
    const card = document.createElement('div'); card.className = 'msg ai';
    let html = '<div class="md"><p><strong>需要你的选择：</strong></p>';
    (f.questions || []).forEach(q => {
      html += '<p>' + esc(q.question) + '</p>';
      (q.options || []).forEach(o => { html += '<button class="glass-btn qopt" data-qid="' + esc(q.id) + '" data-label="' + esc(o.label) + '">' + esc(o.label) + '</button>'; });
    });
    html += '</div>';
    card.innerHTML = html;
    card.querySelectorAll('.qopt').forEach(b => b.addEventListener('click', () => {
      const qid = b.dataset.qid, label = b.dataset.label;
      const answer = { answers: (f.questions || []).map(q => ({ id: q.id, selected: q.id === qid ? [label] : [] })) };
      Backend.respond(frame.rpcId, { sessionId: f.sessionId, answer });
      card.innerHTML = '<div class="md"><p>已选择：' + esc(label) + '</p></div>';
    }));
    box.appendChild(card); box.scrollTop = box.scrollHeight;
  }
  async function sendPrompt(conv, text, atts) {
    ensureMux();
    const box = document.getElementById('chatMsgs');
    const think = document.createElement('div'); think.className = 'thinking'; think.innerHTML = '<span class="spin"></span> 思考中…';
    box.appendChild(think); box.scrollTop = box.scrollHeight;
    try {
      if (!conv.sessionId) {
        const created = await rpc('session.create', { workspaceId: workspace ? workspace.workspaceId : undefined, agentPreset: modePresetId() });
        conv.sessionId = created.sessionId; conv.mode = curMode; persistMeta(); renderTabs();
        refreshSkills(conv.sessionId); refreshModelSelect();
      }
      const directive = !webEnabled ? '（用户设置：本次请勿使用联网搜索或网页抓取工具。）\n\n' : '';
      const images = (atts || []).filter(a => a.isImg);
      let body = text || '';
      // 知识库检索：把当前分组的相关片段注入上下文（RAG）
      if (text) {
        try {
          const kbRes = await Backend.invoke('kb-search', { groupId: String(activeGroupId), query: text, topK: 5 });
          let hits = [];
          try { hits = typeof kbRes.items === 'string' ? JSON.parse(kbRes.items) : (kbRes.items || []); } catch (e) {}
          if (hits.length) {
            body = '【知识库参考】\n' + hits.map((h, i) => (i + 1) + '. [' + h.doc + '] ' + h.snippet).join('\n') + '\n\n' + body;
          }
        } catch (e) {}
      }
      // 附件文字（PDF / Word / 文本文件）注入上下文
      const docTexts = (atts || []).filter(a => !a.isImg && a.text).map(a => '【附件：' + a.name + '】\n' + a.text);
      if (docTexts.length) body = docTexts.join('\n\n') + (body ? '\n\n' + body : '');
      if (ocrEngine !== 'off' && images.length) {
        const parts = [];
        for (const img of images) {
          try {
            const res = await Backend.invoke('ocr', { dataUrl: img.dataUrl, engine: ocrEngine });
            if (res && res.text && res.text.trim()) parts.push('[图片 OCR 内容]\n' + res.text.trim());
          } catch (e) {}
        }
        if (parts.length) body = parts.join('\n\n') + (body ? '\n\n' + body : '');
      }
      const content = [];
      if (body) content.push({ type: 'text', text: directive + body });
      else if (directive) content.push({ type: 'text', text: directive.trim() });
      if (ocrEngine === 'off') {
        images.forEach(a => content.push({ type: 'image', mediaType: a.mediaType || 'image/png', data: String(a.dataUrl).split(',')[1] || '', name: a.name }));
      }
      if (!content.length) content.push({ type: 'text', text: '' });
      await rpc('session.prompt', { sessionId: conv.sessionId, mode: 'queue', content });
    } catch (e) {
      const th = box.querySelector('.thinking'); if (th) th.remove();
      const err = document.createElement('div'); err.className = 'msg ai'; err.innerHTML = '<div class="md"><p>⚠️ ' + esc(e.message || String(e)) + '</p></div>';
      box.appendChild(err); box.scrollTop = box.scrollHeight;
    }
  }
  function sendChat() {
    const area = document.getElementById('chatInput'); const v = area.value.trim();
    if (!v && pendingAttachments.length === 0) return;
    if (!Backend.connected) { toast(Backend.isWebView ? '后端未连接，请稍候重试' : '请在桌面程序中运行'); return; }
    const conv = activeConv();
    conv.msgs.push({ role:'user', text: v, attachments: pendingAttachments.slice() });
    if (conv.title === '新会话') conv.title = (v || (pendingAttachments[0] ? pendingAttachments[0].name : '附件')).slice(0, 20);
    const atts = pendingAttachments.slice();
    pendingAttachments = []; renderAttachChips();
    area.value = ''; persistMeta(); renderTabs(); renderMsgs();
    sendPrompt(conv, v, atts);
  }
  document.getElementById('chatSend').addEventListener('click', sendChat);
  document.getElementById('chatInput').addEventListener('keydown', e => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); sendChat(); } });

  // ---- file attachments ----
  let pendingAttachments = [];
  function renderAttachChips() {
    const box = document.getElementById('attachChips'); box.innerHTML = '';
    pendingAttachments.forEach((a, i) => {
      const c = document.createElement('div'); c.className = 'att-chip';
      const status = a.extracting ? '（提取中…）' : (a.text ? '（已提取文字）' : (a.error ? '（提取失败）' : ''));
      c.innerHTML = (a.isImg ? '<img src="' + a.dataUrl + '">' : '📄') + '<span class="nm">' + esc(a.name) + status + '</span><span class="rm" data-i="' + i + '">×</span>';
      c.querySelector('.rm').addEventListener('click', () => { pendingAttachments.splice(i, 1); renderAttachChips(); });
      box.appendChild(c);
    });
  }
  function addFiles(list) {
    [...list].forEach(f => {
      if (f.type.startsWith('image/')) {
        const r = new FileReader();
        r.onload = () => { pendingAttachments.push({ name: f.name, isImg: true, dataUrl: r.result, mediaType: f.type, size: f.size }); renderAttachChips(); };
        r.readAsDataURL(f);
      } else {
        const ext = (f.name.split('.').pop() || '').toLowerCase();
        if (['pdf', 'docx', 'txt', 'md', 'markdown'].includes(ext)) {
          const att = { name: f.name, isImg: false, size: f.size, text: null, extracting: true };
          pendingAttachments.push(att); renderAttachChips();
          const r = new FileReader();
          r.onload = async () => {
            try {
              const base64 = String(r.result).split(',')[1] || String(r.result);
              const m = await Backend.invoke('file-extract', { name: f.name, data: base64 });
              att.extracting = false; att.text = m.ok ? m.text : null; att.error = m.error || '未知错误';
              renderAttachChips();
              toast(m.ok ? ('已提取 ' + f.name + ' 的文字') : ('提取失败：' + att.error));
            } catch (err) {
              att.extracting = false; att.text = null; att.error = err.message;
              renderAttachChips();
              toast('提取失败：' + err.message);
            }
          };
          r.readAsDataURL(f);
        } else {
          pendingAttachments.push({ name: f.name, isImg: false, size: f.size }); renderAttachChips();
        }
      }
    });
  }
  document.getElementById('attachBtn').addEventListener('click', () => document.getElementById('fileInput').click());
  document.getElementById('fileInput').addEventListener('change', e => { addFiles(e.target.files); e.target.value = ''; });
  const composer = document.getElementById('composer');
  composer.addEventListener('dragover', e => { e.preventDefault(); });
  composer.addEventListener('drop', e => { e.preventDefault(); if (e.dataTransfer.files.length) addFiles(e.dataTransfer.files); });

  // ---- topic history (harness session.list / session.history) ----
  let historyItems = [];
  function titleOf(s) { return (s && s.projections && s.projections.values && s.projections.values.title) || (s && s.sessionId ? s.sessionId.slice(0, 13) : ''); }
  async function refreshHistory() {
    try {
      const res = await rpc('session.list', {});
      historyItems = (res.items || []).filter(s => !s.blank).sort((a, b) => b.updatedAt - a.updatedAt);
      renderHistory('');
    } catch (e) {}
  }
  function renderHistory(filter) {
    const list = document.getElementById('histList');
    const q = (filter || '').toLowerCase();
    const items = historyItems.filter(s => titleOf(s).toLowerCase().includes(q));
    list.innerHTML = '';
    if (!items.length) { list.innerHTML = '<div style="color:var(--text-dim);font-size:12.5px;padding:10px">没有匹配的话题</div>'; return; }
    items.forEach(s => {
      const row = document.createElement('div'); row.className = 'hist-row glass';
      row.innerHTML = '<div class="nm">' + esc(titleOf(s)) + '</div><div class="sn">' + esc(s.agentPreset || s.cwd || '') + '</div><div class="tm">' + (s.running ? '运行中 · ' : '') + new Date(s.updatedAt).toLocaleString() + '</div>';
      row.addEventListener('click', () => openSession(s.sessionId));
      list.appendChild(row);
    });
  }
  document.getElementById('histSearch').addEventListener('input', e => renderHistory(e.target.value));

  function foldEvents(events) {
    // First pass: compaction checkpoints shadow (replace) an earlier surface span,
    // and compaction/summary records how many tokens each checkpoint condensed.
    const shadowed = new Set();
    const shadowTokens = {};
    for (const e of events) {
      if (!e) continue;
      if (e.type === 'compaction/summary' && e.data && e.data.compactionId) shadowTokens[e.data.compactionId] = e.data.shadowedTokenCount || 0;
      if (e.type === 'user/message' && e.data && e.data.source && e.data.source.plugin === 'compact' && Array.isArray(e.sourceEventSeqs)) {
        e.sourceEventSeqs.forEach(s => shadowed.add(s));
      }
    }
    const out = [];
    for (const e of events) {
      if (!e || !e.data) continue;
      if (shadowed.has(e.seq)) continue;
      if (e.type === 'user/message' && e.data.source && e.data.source.plugin === 'compact') {
        out.push({ role:'compaction', text: compactionSummary(e.data.content), tokens: shadowTokens[e.data.source.compactionId] || null });
      } else if (e.type === 'user/message' && e.data.source && e.data.source.kind === 'user') {
        out.push({ role:'user', text: blockText(e.data.content), attachments: [] });
      } else if (e.type === 'assistant/message' && e.data.message) {
        const t = blockText(e.data.message.content);
        if (t) out.push({ role:'ai', text: t });
      } else if (e.type === 'tool/call') {
        out.push({ role:'tool', kind:'tool', name: e.data.name, args: e.data.arguments, callId: e.data.callId, output:'', error:false, done:true, ms:0 });
      } else if (e.type === 'tool/result') {
        const msg = e.data.message; const block = msg && msg.content && msg.content[0];
        const callId = block && block.toolCallId ? block.toolCallId : null;
        const output = block && block.type === 'tool-result' ? blockText(block.content) : (block ? blockText([block]) : '');
        for (let i = out.length - 1; i >= 0; i--) {
          const m = out[i];
          if (m.role === 'tool' && m.callId === callId) { m.output = output; m.error = !!e.data.error || (block && block.isError === true); break; }
        }
      }
    }
    return out;
  }
  async function openSession(sessionId) {
    let conv = convBySession(sessionId);
    if (!conv) { conv = { id: seq++, sessionId, title:'加载中…', msgs:[], closed:false, createdAt: Date.now(), loaded:false, mode:null }; convs.push(conv); }
    conv.closed = false;
    activeId = conv.id;
    persistMeta(); renderTabs(); renderMsgs(); switchView('chat'); applyCtxBar();
    if (!conv.loaded) await loadHistory(conv);
  }
  async function loadHistory(conv) {
    try {
      const res = await rpc('session.history', { sessionId: conv.sessionId, maxMessages: 500 });
      conv.msgs = foldEvents((res.events || []).map(h => h.event));
      conv.loaded = true;
      if (res.projections && res.projections.values && res.projections.values.contextPressure) {
        ctxPressureBySession[conv.sessionId] = res.projections.values.contextPressure;
      }
      const t = titleOf(historyItems.find(s => s.sessionId === conv.sessionId) || {});
      conv.title = t || conv.sessionId.slice(0, 13);
      persistMeta(); renderTabs(); renderMsgs(); applyCtxBar(); refreshModelSelect();
    } catch (e) { toast('加载历史失败：' + e.message); }
  }

  // ---- sidebar ----
  document.querySelectorAll('.nav-item').forEach(n => {
    const lbl = n.querySelector('.label');
    n.setAttribute('data-short', (lbl ? lbl.textContent : n.textContent).trim().charAt(0));
  });
  document.querySelectorAll('.nav-item').forEach(b => b.addEventListener('click', () => {
    document.querySelectorAll('.nav-item').forEach(x => x.classList.remove('active')); b.classList.add('active');
    document.querySelectorAll('.view').forEach(v => v.classList.remove('active'));
    document.querySelector('.view[data-view="' + b.dataset.view + '"]').classList.add('active');
    if (b.dataset.view === 'history') renderHistory(document.getElementById('histSearch').value);
  }));
  document.getElementById('collapseBtn').addEventListener('click', () => { const s = document.getElementById('sidebar'); s.classList.toggle('collapsed'); document.getElementById('collapseBtn').innerHTML = s.classList.contains('collapsed') ? '&#8250;' : '&#8249;'; });
  document.getElementById('modeSelect').addEventListener('change', e => setMode(e.target.value));

  // ---- custom background ----
  function setCustomBg(dataUrl) {
    const bd = document.getElementById('backdrop'), cb = document.getElementById('customBg');
    if (dataUrl) { cb.style.backgroundImage = 'url(' + dataUrl + ')'; bd.classList.add('custom'); try { localStorage.setItem('dsh-bg', dataUrl); } catch(e){} }
    else { cb.style.backgroundImage = ''; bd.classList.remove('custom'); try { localStorage.removeItem('dsh-bg'); } catch(e){} }
  }
  document.getElementById('bgApply').addEventListener('click', () => { const u = document.getElementById('bgUrl').value.trim(); if (u) { setCustomBg(u); toast('背景已更新'); } });
  document.getElementById('bgPick').addEventListener('click', () => document.getElementById('bgFile').click());
  document.getElementById('bgCrop').addEventListener('click', () => {
    let bg = null; try { bg = localStorage.getItem('dsh-bg'); } catch (e) {}
    if (bg && bg.indexOf('data:') === 0) openCrop(bg);
    else document.getElementById('bgFile').click();
  });
  document.getElementById('bgFile').addEventListener('change', e => { const f = e.target.files[0]; if (!f) return; const r = new FileReader(); r.onload = () => openCrop(r.result); r.readAsDataURL(f); });

  // ---- background crop ----
  let cropState = null;
  function openCrop(dataUrl) {
    const modal = document.getElementById('cropModal');
    const img = document.getElementById('cropImg');
    img.src = dataUrl;
    modal.classList.add('show');
    cropState = { img, box: document.getElementById('cropBox') };
    if (img.complete) initCropBox(); else img.onload = initCropBox;
  }
  function initCropBox() {
    if (!cropState) return;
    const img = cropState.img, box = cropState.box;
    const iw = img.clientWidth, ih = img.clientHeight;
    if (!iw || !ih) return;
    const ratio = (window.innerWidth || 1320) / (window.innerHeight || 860);
    let bw = iw * (parseInt(document.getElementById('cropScale').value, 10) / 100);
    let bh = bw / ratio;
    if (bh > ih) { bh = ih; bw = bh * ratio; }
    box.style.width = bw + 'px'; box.style.height = bh + 'px';
    box.style.left = ((iw - bw) / 2) + 'px'; box.style.top = ((ih - bh) / 2) + 'px';
    box.onmousedown = e => {
      e.preventDefault();
      const sx = e.clientX, sy = e.clientY, l = box.offsetLeft, t = box.offsetTop;
      function mv(ev) {
        box.style.left = Math.max(0, Math.min(iw - box.offsetWidth, l + (ev.clientX - sx))) + 'px';
        box.style.top = Math.max(0, Math.min(ih - box.offsetHeight, t + (ev.clientY - sy))) + 'px';
      }
      function up() { document.removeEventListener('mousemove', mv); document.removeEventListener('mouseup', up); }
      document.addEventListener('mousemove', mv); document.addEventListener('mouseup', up);
    };
  }
  document.getElementById('cropScale').addEventListener('input', initCropBox);
  document.getElementById('cropApply').addEventListener('click', () => {
    if (!cropState) return;
    const img = cropState.img, box = cropState.box;
    const iw = img.clientWidth, ih = img.clientHeight;
    const nw = img.naturalWidth, nh = img.naturalHeight;
    if (!iw || !ih || !nw || !nh) return;
    const sx = box.offsetLeft / iw * nw, sy = box.offsetTop / ih * nh;
    const sw = box.offsetWidth / iw * nw, sh = box.offsetHeight / ih * nh;
    const c = document.createElement('canvas');
    c.width = Math.max(1, Math.round(sw)); c.height = Math.max(1, Math.round(sh));
    const ctx = c.getContext('2d');
    ctx.drawImage(img, sx, sy, sw, sh, 0, 0, c.width, c.height);
    setCustomBg(c.toDataURL('image/png'));
    document.getElementById('cropModal').classList.remove('show');
    toast('背景已更新');
  });
  document.getElementById('cropCancel').addEventListener('click', () => document.getElementById('cropModal').classList.remove('show'));
  document.getElementById('bgReset').addEventListener('click', () => { setCustomBg(null); toast('已恢复默认背景'); });

  // ---- skills drag ----
  const grid = document.getElementById('skillGrid'), zone = document.getElementById('dropzone'); let dragged = null;
  grid.addEventListener('dragstart', e => { dragged = e.target.closest('.skill-card'); if (dragged) dragged.classList.add('dragging'); });
  grid.addEventListener('dragend', () => { if (dragged) dragged.classList.remove('dragging'); dragged = null; });
  zone.addEventListener('dragover', e => { e.preventDefault(); zone.classList.add('over'); });
  zone.addEventListener('dragleave', () => zone.classList.remove('over'));
  zone.addEventListener('drop', e => { e.preventDefault(); zone.classList.remove('over'); if (dragged) toast('已加入技能：' + dragged.querySelector('.name').textContent); });

  // ---- skill market (GitHub 社区) ----
  function renderMarket(items, error) {
    const list = document.getElementById('marketList');
    if (error) { list.innerHTML = '<div class="market-hint">搜索失败：' + esc(error) + '</div>'; return; }
    if (!items || !items.length) { list.innerHTML = '<div class="market-hint">没有找到相关技能，换个关键词试试</div>'; return; }
    list.innerHTML = '';
    items.forEach(it => {
      const row = document.createElement('div');
      row.className = 'market-item';
      row.innerHTML =
        '<div class="mi-info"><div class="mi-name">' + esc(it.name) + '</div>' +
        '<div class="mi-desc">' + esc(it.description || '') + '</div>' +
        '<div class="mi-meta">★ ' + (it.stars || 0) + ' · ' + esc(it.owner || '') + '</div></div>' +
        '<button class="bg-btn mi-install" data-full="' + esc(it.fullName) + '" data-branch="' + esc(it.branch || 'main') + '">安装</button>';
      list.appendChild(row);
    });
    list.querySelectorAll('.mi-install').forEach(btn => btn.addEventListener('click', () => installSkill(btn)));
  }

  function doSkillSearch() {
    const q = document.getElementById('skillSearch').value.trim();
    const list = document.getElementById('marketList');
    list.innerHTML = '<div class="market-hint">搜索中…</div>';
    Backend.invoke('skill-search', { query: q }).then(m => {
      let arr = m.items;
      if (typeof arr === 'string') { try { arr = JSON.parse(arr || '[]'); } catch (e) { arr = []; } }
      renderMarket(arr, m.error);
    }).catch(e => renderMarket([], e.message));
  }

  async function installSkill(btn) {
    const fullName = btn.dataset.full, branch = btn.dataset.branch;
    btn.disabled = true; btn.textContent = '安装中…';
    try {
      const m = await Backend.invoke('skill-install', { fullName, branch, mirrors: activeGhMirrors() });
      btn.disabled = false; btn.textContent = '安装';
      if (m.ok) {
        toast('已安装技能：' + m.name);
        const conv = activeConv();
        if (conv && conv.sessionId) refreshSkills(conv.sessionId);
      } else {
        toast('安装失败：' + (m.error || '未知错误'));
      }
    } catch (e) {
      btn.disabled = false; btn.textContent = '安装';
      toast('安装失败：' + e.message);
    }
  }

  document.getElementById('skillSearchBtn').addEventListener('click', doSkillSearch);
  document.getElementById('skillSearch').addEventListener('keydown', e => { if (e.key === 'Enter') doSkillSearch(); });

  // ---- market fold（收起/展开）----
  function bindMarketFold(foldBtnId, bodyId) {
    const btn = document.getElementById(foldBtnId), body = document.getElementById(bodyId);
    btn.addEventListener('click', () => {
      const collapsed = body.style.display === 'none';
      body.style.display = collapsed ? '' : 'none';
      btn.textContent = collapsed ? '收起' : '展开';
    });
  }
  bindMarketFold('skillMarketFold', 'skillMarketBody');
  bindMarketFold('mcpMarketFold', 'mcpMarketBody');

  // ---- MCP market (GitHub) ----
  function renderMcpMarket(items, error) {
    const list = document.getElementById('mcpMarketList');
    if (error) { list.innerHTML = '<div class="market-hint">搜索失败：' + esc(error) + '</div>'; return; }
    if (!items || !items.length) { list.innerHTML = '<div class="market-hint">没有找到相关 MCP 服务器，换个关键词试试</div>'; return; }
    list.innerHTML = '';
    items.forEach(it => {
      const row = document.createElement('div');
      row.className = 'market-item';
      row.innerHTML =
        '<div class="mi-info"><div class="mi-name">' + esc(it.name) + '</div>' +
        '<div class="mi-desc">' + esc(it.description || '') + '</div>' +
        '<div class="mi-meta">★ ' + (it.stars || 0) + ' · ' + esc(it.owner || '') + '</div></div>' +
        '<button class="bg-btn mi-install" data-full="' + esc(it.fullName) + '" data-branch="' + esc(it.branch || 'main') + '">下载</button>';
      list.appendChild(row);
    });
    list.querySelectorAll('.mi-install').forEach(btn => btn.addEventListener('click', () => downloadMcp(btn)));
  }

  function doMcpSearch() {
    const q = document.getElementById('mcpSearch').value.trim();
    const list = document.getElementById('mcpMarketList');
    list.innerHTML = '<div class="market-hint">搜索中…</div>';
    Backend.invoke('mcp-search', { query: q }).then(m => {
      let arr = m.items;
      if (typeof arr === 'string') { try { arr = JSON.parse(arr || '[]'); } catch (e) { arr = []; } }
      renderMcpMarket(arr, m.error);
    }).catch(e => renderMcpMarket([], e.message));
  }

  async function downloadMcp(btn) {
    const fullName = btn.dataset.full, branch = btn.dataset.branch;
    btn.disabled = true; btn.textContent = '下载中…';
    try {
      const m = await Backend.invoke('mcp-install', { fullName, branch, mirrors: activeGhMirrors() });
      btn.disabled = false; btn.textContent = '下载';
      if (m.ok) toast('MCP 已下载到：' + m.dir);
      else toast('下载失败：' + (m.error || '未知错误'));
    } catch (e) {
      btn.disabled = false; btn.textContent = '下载';
      toast('下载失败：' + e.message);
    }
  }

  document.getElementById('mcpSearchBtn').addEventListener('click', doMcpSearch);
  document.getElementById('mcpSearch').addEventListener('keydown', e => { if (e.key === 'Enter') doMcpSearch(); });

  // ---- web search (多引擎：免 key 抓取 + 需 key API) ----
  function currentSearchEngine() { return document.getElementById('searchProvider').value; }
  function searchKeyStorageKey(provider) { return 'dsh-search-key-' + provider; }
  function persistSearchKey() {
    const p = currentSearchEngine();
    const v = document.getElementById('searchApiKey').value;
    const save = val => { try { localStorage.setItem(searchKeyStorageKey(p), val); } catch (e) {} };
    if (!v) { try { localStorage.removeItem(searchKeyStorageKey(p)); } catch (e) {} return; }
    Backend.invoke('secret-encrypt', { value: v }).then(m => {
      if (m.ok) save(m.value); else save(v);   // 加密失败降级明文
    }).catch(() => save(v));
  }
  function loadSearchKey(p, cb) {
    let stored = '';
    try { stored = localStorage.getItem(searchKeyStorageKey(p)) || ''; } catch (e) {}
    if (!stored) { cb(''); return; }
    Backend.invoke('secret-decrypt', { value: stored }).then(m => {
      cb(m.ok ? m.value : stored);   // 解密失败（可能是明文兜底）原样返回
    }).catch(() => cb(stored));
  }
  function updateSearchEngineUi() {
    const p = currentSearchEngine();
    const needsKey = ['bing', 'google', 'brave', 'tavily', 'serper'].includes(p);
    document.getElementById('searchKeyRow').style.display = needsKey ? '' : 'none';
    document.getElementById('searchCxRow').style.display = (p === 'google') ? '' : 'none';
    const keyEl = document.getElementById('searchApiKey');
    keyEl.value = '';
    if (needsKey) loadSearchKey(p, v => { keyEl.value = v; });
    const label = document.querySelector('#searchProvider option:checked');
    keyEl.placeholder = needsKey ? ('输入 ' + (label ? label.textContent : p) + ' 的 API Key') : '';
  }
  document.getElementById('searchProvider').addEventListener('change', updateSearchEngineUi);
  document.getElementById('searchApiKey').addEventListener('change', persistSearchKey);
  document.getElementById('searchCx').addEventListener('input', () => { try { localStorage.setItem('dsh-search-cx', document.getElementById('searchCx').value); } catch (e) {} });
  function doWebSearch() {
    const q = document.getElementById('webSearchInput').value.trim();
    if (!q) { toast('请输入搜索关键词'); return; }
    const provider = currentSearchEngine();
    persistSearchKey();
    const apiKey = document.getElementById('searchApiKey').value.trim();
    const cx = document.getElementById('searchCx').value.trim();
    const box = document.getElementById('searchResults');
    box.innerHTML = '<div class="market-hint">搜索中…</div>';
    Backend.invoke('search', { query: q, count: 8, provider, apiKey, cx }).then(m => {
      let items = [];
      try { items = typeof m.items === 'string' ? JSON.parse(m.items) : (m.items || []); } catch (e) {}
      renderSearchResults(items, m.error);
    }).catch(e => { box.innerHTML = '<div class="market-hint">搜索失败：' + esc(e.message) + '</div>'; });
  }
  function sendToChat(item) {
    const area = document.getElementById('chatInput');
    const title = item.title || item.doc || '';
    const url = item.url || '';
    const text = item.snippet || item.content || '';
    const block = (title ? '【' + title + '】' : '') + (url ? '\n' + url : '') + (text ? '\n' + text : '');
    area.value = (area.value ? area.value + '\n\n' : '') + block.trim();
    switchView('chat');
    area.focus();
    toast('已放入输入框，可编辑后发送');
  }
  function renderSearchResults(items, error) {
    const box = document.getElementById('searchResults');
    if (error) { box.innerHTML = '<div class="market-hint">' + esc(error) + '</div>'; return; }
    if (!items.length) { box.innerHTML = '<div class="market-hint">没有搜索到结果</div>'; return; }
    box.innerHTML = '';
    items.forEach(r => {
      const el = document.createElement('div');
      el.className = 'search-item glass';
      el.innerHTML =
        '<a class="nm" href="' + esc(r.url || '#') + '" target="_blank" rel="noopener">' + esc(r.title || '') + '</a>' +
        '<div class="url">' + esc(r.url || '') + '</div>' +
        '<div class="sn">' + esc(r.snippet || '') + '</div>' +
        '<button class="bg-btn send-btn" data-send="1">发送到会话</button>';
      el.querySelector('[data-send]').addEventListener('click', () => sendToChat(r));
      box.appendChild(el);
    });
  }
  document.getElementById('webSearchBtn').addEventListener('click', doWebSearch);
  document.getElementById('webSearchInput').addEventListener('keydown', e => { if (e.key === 'Enter') doWebSearch(); });

  // ---- knowledge base (per-group, 向量语义 + 关键词兜底) ----
  function activeGroupName() { return (groups.find(g => g.id === activeGroupId) || {}).name || '默认分组'; }
  async function refreshKbEmbedStatus() {
    const el = document.getElementById('kbEmbedText');
    if (!el) return;
    try {
      const r = await Backend.invoke('ollama-status');
      if (!r.installed) { el.textContent = '未安装内置 Ollama（当前为关键词检索）'; return; }
      if (!r.running) { el.textContent = 'Ollama 未启动（当前为关键词检索）'; return; }
      let models = [];
      try { const d = JSON.parse(r.models || '[]'); models = d.models || []; } catch (e) {}
      const emb = models.find(m => /nomic-embed|bge-|mxbai|all-minilm|embed/i.test(m.name || ''));
      el.textContent = emb ? ('已就绪：' + emb.name) : '已启动但无 embedding 模型（可下载 nomic-embed-text / bge-m3 启用语义检索）';
    } catch (e) { el.textContent = '—'; }
  }
  async function refreshKb() {
    const gname = document.getElementById('kbGroupName');
    if (gname) gname.textContent = activeGroupName();
    refreshKbEmbedStatus();
    const box = document.getElementById('kbList');
    try {
      const m = await Backend.invoke('kb-list', { groupId: String(activeGroupId) });
      let items = [];
      try { items = typeof m.items === 'string' ? JSON.parse(m.items) : (m.items || []); } catch (e) {}
      renderKbList(items);
    } catch (e) { box.innerHTML = '<div class="market-hint">加载失败：' + esc(e.message) + '</div>'; }
  }
  function renderKbList(items) {
    const box = document.getElementById('kbList');
    if (!items.length) { box.innerHTML = '<div class="market-hint">当前分组还没有文档，点上方「上传文档」添加</div>'; return; }
    box.innerHTML = '';
    items.forEach(d => {
      const el = document.createElement('div');
      el.className = 'kb-item glass';
      el.innerHTML = '<div class="info"><div class="nm">📄 ' + esc(d.name) + '</div><div class="md">' + fmtBytes(d.size) + ' · ' + esc(d.modified) + '</div></div><button class="bg-btn" data-del="' + esc(d.name) + '">删除</button>';
      el.querySelector('[data-del]').addEventListener('click', () => deleteKbDoc(d.name));
      box.appendChild(el);
    });
  }
  async function deleteKbDoc(name) {
    try {
      await Backend.invoke('kb-delete', { groupId: String(activeGroupId), name });
      toast('已删除 ' + name);
      refreshKb();
    } catch (e) { toast('删除失败：' + e.message); }
  }
  document.getElementById('kbUploadBtn').addEventListener('click', () => document.getElementById('kbFileInput').click());
  async function uploadKbFiles(files) {
    for (const f of files) {
      if (f.size > 20 * 1024 * 1024) { toast('「' + f.name + '」超过 20MB，已跳过'); continue; }
      try {
        const ext = (f.name.split('.').pop() || '').toLowerCase();
        let content;
        if (['pdf', 'docx'].includes(ext)) {
          const base64 = await new Promise((resolve, reject) => {
            const r = new FileReader();
            r.onload = () => resolve(String(r.result).split(',')[1] || String(r.result));
            r.onerror = () => reject(new Error('读取文件失败'));
            r.readAsDataURL(f);
          });
          const m = await Backend.invoke('file-extract', { name: f.name, data: base64 });
          if (!m.ok) { toast('「' + f.name + '」解析失败：' + (m.error || '未知')); continue; }
          content = m.text;
        } else {
          content = await f.text();
        }
        await Backend.invoke('kb-upload', { groupId: String(activeGroupId), name: f.name, content });
        toast('已上传 ' + f.name);
      } catch (err) { toast('上传失败：' + err.message); }
    }
    refreshKb();
  }
  document.getElementById('kbFileInput').addEventListener('change', e => { uploadKbFiles([...e.target.files]); e.target.value = ''; });
  const kbDrop = document.getElementById('kbDropzone');
  kbDrop.addEventListener('dragover', e => { e.preventDefault(); kbDrop.classList.add('over'); });
  kbDrop.addEventListener('dragleave', () => kbDrop.classList.remove('over'));
  kbDrop.addEventListener('drop', e => { e.preventDefault(); kbDrop.classList.remove('over'); if (e.dataTransfer.files.length) uploadKbFiles([...e.dataTransfer.files]); });
  kbDrop.addEventListener('click', () => document.getElementById('kbFileInput').click());
  // 知识库试搜预览
  async function doKbSearch() {
    const q = document.getElementById('kbSearchInput').value.trim();
    if (!q) { toast('请输入检索关键词'); return; }
    const box = document.getElementById('kbSearchResults');
    box.innerHTML = '<div class="market-hint">检索中…</div>';
    try {
      const m = await Backend.invoke('kb-search', { groupId: String(activeGroupId), query: q, topK: 5 });
      let items = [];
      try { items = typeof m.items === 'string' ? JSON.parse(m.items) : (m.items || []); } catch (e) {}
      renderKbSearchResults(items);
    } catch (e) { box.innerHTML = '<div class="market-hint">检索失败：' + esc(e.message) + '</div>'; }
  }
  function renderKbSearchResults(items) {
    const box = document.getElementById('kbSearchResults');
    if (!items.length) { box.innerHTML = '<div class="market-hint">没有命中相关片段</div>'; return; }
    box.innerHTML = '';
    items.forEach(r => {
      const el = document.createElement('div');
      el.className = 'kb-item glass';
      el.innerHTML = '<div class="info"><div class="nm">📄 ' + esc(r.doc || '') + ' <span style="color:var(--text-dim);font-weight:400">（相关度 ' + (r.score || 0) + '）</span></div><div class="md">' + esc(r.snippet || '') + '</div></div><button class="bg-btn" data-send="1">发送到会话</button>';
      el.querySelector('[data-send]').addEventListener('click', () => sendToChat({ doc: r.doc, snippet: r.snippet }));
      box.appendChild(el);
    });
  }
  document.getElementById('kbSearchBtn').addEventListener('click', doKbSearch);
  document.getElementById('kbSearchInput').addEventListener('keydown', e => { if (e.key === 'Enter') doKbSearch(); });