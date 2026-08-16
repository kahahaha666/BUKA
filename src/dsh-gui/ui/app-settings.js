  // ---- models (llm.providers / llm.models) ----
  const PROVIDER_COLORS = ['#2b57ff','#10a37f','#d97757','#4285f4','#ff7000','#8b5cf6','#0fb6c9','#e34fa8'];
  // 供应商品牌归一化：把 token-plan / -cn / -sgp 等区域变体折叠成一个大品牌名。
  function brandName(provider, displayName) {
    const map = {
      'deepseek-official': 'DeepSeek',
      'openai': 'OpenAI', 'anthropic': 'Anthropic',
      'google': 'Google', 'google-vertex': 'Google',
      'mistral': 'Mistral', 'groq': 'Groq', 'cerebras': 'Cerebras',
      'together': 'Together AI', 'xai': 'xAI (Grok)', 'nvidia': 'NVIDIA',
      'amazon-bedrock': 'Amazon Bedrock', 'azure-openai-responses': 'Azure OpenAI',
      'fireworks': 'Fireworks AI', 'github-copilot': 'GitHub Copilot',
      'openrouter': 'OpenRouter', 'huggingface': 'HuggingFace',
      'cloudflare-ai-gateway': 'Cloudflare', 'cloudflare-workers-ai': 'Cloudflare',
      'vercel-ai-gateway': 'Vercel AI', 'opencode': 'Opencode', 'opencode-go': 'Opencode',
      'kimi-coding': '月之暗面 Kimi', 'moonshotai': '月之暗面 Kimi', 'moonshotai-cn': '月之暗面 Kimi',
      'minimax': 'MiniMax', 'minimax-cn': 'MiniMax',
      'qwen-token-plan': '通义千问 Qwen', 'qwen-token-plan-cn': '通义千问 Qwen', 'qwen-token-plan-sgp': '通义千问 Qwen',
      'zai': '智谱 Z·AI', 'zai-coding-cn': '智谱 Z·AI',
      'ant-ling': '蚂蚁灵语',
      'xiaomi': '小米 MiMo', 'xiaomi-token-plan': '小米 MiMo', 'xiaomi-token-plan-ams': '小米 MiMo', 'xiaomi-token-plan-cn': '小米 MiMo', 'xiaomi-token-plan-sgp': '小米 MiMo',
    };
    return map[provider] || displayName || provider;
  }
  async function renderModels() {
    const box = document.getElementById('providers');
    try {
      const [prov, mods] = await Promise.all([rpc('llm.providers', {}), rpc('llm.models', {})]);
      const modelsByProvider = {};
      ((mods && mods.groups) || []).forEach(g => { modelsByProvider[g.id] = g.models || []; });
      box.innerHTML = '';
      const seenBrands = new Set();
      ((prov && prov.providers) || []).forEach(p => {
        const brand = brandName(p.provider, p.displayName);
        if (seenBrands.has(brand)) return;   // 同一品牌只显示一条（折叠区域变体）
        seenBrands.add(brand);
        const models = modelsByProvider[p.provider] || [];
        const connected = models.length > 0;
        const modelName = connected ? (models[0].name || models[0].id) : '需配置';
        const logo = brand.slice(0, 2).toUpperCase();
        const c = PROVIDER_COLORS[hash(p.provider) % PROVIDER_COLORS.length];
        const row = document.createElement('div'); row.className = 'provider glass';
        row.innerHTML = '<div class="logo" style="background:' + c + '">' + esc(logo) + '</div>' +
          '<div class="info"><div class="nm">' + esc(brand) + '</div><div class="md">' + esc(modelName) + '</div></div>' +
          '<span class="status ' + (connected ? 'on' : 'off') + '">' + (connected ? '已连接' : '未连接') + '</span>' +
          '<button class="bg-btn pm-config" data-id="' + esc(p.provider) + '" data-name="' + esc(brand) + '">' + (connected ? '改配置' : '配置') + '</button>';
        box.appendChild(row);
      });
      box.querySelectorAll('.pm-config').forEach(btn => btn.addEventListener('click', () => openProviderModal(btn.dataset.id, btn.dataset.name)));
    } catch (e) {
      box.innerHTML = '<div style="color:var(--text-dim);font-size:12.5px;padding:10px">模型列表不可用</div>';
    }
  }

  // ---- provider config modal ----
  let discoveredModels = [];
  function renderPvModels() {
    const box = document.getElementById('pvModelList');
    if (!box) return;
    if (!discoveredModels.length) { box.innerHTML = ''; return; }
    const checked = new Set(document.getElementById('pvModels').value.split(',').map(s => s.trim()).filter(Boolean));
    let html = '<div class="pv-hint">发现的模型（勾选后保存生效）</div>';
    discoveredModels.forEach(id => {
      html += '<label class="pv-model-item"><input type="checkbox" value="' + esc(id) + '"' + (checked.has(id) ? ' checked' : '') + '><span>' + esc(id) + '</span></label>';
    });
    box.innerHTML = html;
    box.querySelectorAll('input[type=checkbox]').forEach(cb => cb.addEventListener('change', () => {
      const ids = [...box.querySelectorAll('input:checked')].map(i => i.value);
      document.getElementById('pvModels').value = ids.join(', ');
    }));
  }
  function openProviderModal(providerId, name) {
    document.getElementById('pvProviderId').value = providerId || '';
    document.getElementById('pvName').value = name || '';
    document.getElementById('pvApi').value = 'openai-completions';
    document.getElementById('pvBaseURL').value = '';
    document.getElementById('pvKey').value = '';
    document.getElementById('pvModels').value = '';
    discoveredModels = [];
    document.getElementById('pvModelList').innerHTML = '';
    document.getElementById('providerModal').classList.add('show');
  }
  document.getElementById('addProvider').addEventListener('click', () => openProviderModal('', ''));
  document.getElementById('providerClose').addEventListener('click', () => document.getElementById('providerModal').classList.remove('show'));
  function gatherProvider() {
    const providerId = document.getElementById('pvProviderId').value.trim() || ('custom-' + Date.now().toString(36));
    const displayName = document.getElementById('pvName').value.trim() || providerId;
    const api = document.getElementById('pvApi').value;
    const baseURL = document.getElementById('pvBaseURL').value.trim();
    const apiKey = document.getElementById('pvKey').value.trim();
    const modelsStr = document.getElementById('pvModels').value.trim();
    const models = modelsStr ? modelsStr.split(',').map(s => s.trim()).filter(Boolean).map(id => ({ id, name: id })) : [];
    return { providerId, displayName, api, baseURL, apiKey, models };
  }
  async function saveProvider() {
    const p = gatherProvider();
    const m = await Backend.invoke('provider-save', p);
    if (!m.ok) throw new Error(m.error || '保存失败');
    return p;
  }
  async function discoverModels() {
    const m = await Backend.invoke('provider-discover', {});
    let res = m.result;
    if (typeof res === 'string') { try { res = JSON.parse(res); } catch (e) { res = null; } }
    if (m.ok === false) throw new Error(m.error || '发现失败');
    if (!res || res.ok !== true) {
      const msg = res && res.error ? (res.error.message || JSON.stringify(res.error)) : '链接失败';
      throw new Error(msg);
    }
    return res.value;
  }
  function extractModels(value) {
    const out = [];
    const pick = arr => arr.forEach(mm => { if (mm && typeof mm.id === 'string') out.push(mm.id); });
    if (value && Array.isArray(value.models)) pick(value.models);
    if (value && Array.isArray(value.groups)) value.groups.forEach(g => { if (g && Array.isArray(g.models)) pick(g.models); });
    if (value && value.providers) for (const k in value.providers) { const p = value.providers[k]; if (p && Array.isArray(p.models)) pick(p.models); }
    return out;
  }
  document.getElementById('providerSave').addEventListener('click', async () => {
    const btn = document.getElementById('providerSave');
    btn.disabled = true; btn.textContent = '保存中…';
    try {
      await saveProvider();
      toast('供应商已配置');
      document.getElementById('providerModal').classList.remove('show');
      renderModels();
    } catch (e) { toast('配置失败：' + e.message); }
    btn.disabled = false; btn.textContent = '保存';
  });
  document.getElementById('providerTest').addEventListener('click', async () => {
    const btn = document.getElementById('providerTest');
    btn.disabled = true; btn.textContent = '测试中…';
    try {
      await saveProvider();
      await discoverModels();
      toast('链接成功，模型可发现');
    } catch (e) { toast('链接失败：' + e.message); }
    btn.disabled = false; btn.textContent = '测试链接';
  });
  document.getElementById('providerDiscover').addEventListener('click', async () => {
    const btn = document.getElementById('providerDiscover');
    btn.disabled = true; btn.textContent = '获取中…';
    try {
      await saveProvider();
      const value = await discoverModels();
      const models = extractModels(value);
      if (models.length) {
        discoveredModels = models;
        document.getElementById('pvModels').value = models.join(', ');
        renderPvModels();
        toast('已发现 ' + models.length + ' 个模型，勾选后点「保存」生效');
      } else {
        discoveredModels = [];
        renderPvModels();
        toast('未发现模型，请确认 baseURL 和 API Key');
      }
    } catch (e) { toast('获取失败：' + e.message); }
    btn.disabled = false; btn.textContent = '自动获取模型';
  });
  document.getElementById('mcpAdd').addEventListener('click', () => { const list = document.getElementById('mcpList'); const row = document.createElement('div'); row.className = 'mcp-row glass'; row.innerHTML = '<div class="nm">新 MCP 服务器</div><div class="ep">未配置</div>'; list.appendChild(row); toast('MCP 服务器配置（后端接入中）'); });

  // ---- toggles: web / deep thinking + about & update ----
  let deepThinking = false;
  let webEnabled = true;
  let ocrEngine = 'windows';

  // ---- GitHub 加速（所有 GitHub 文件下载走加速源，可多选 fallback）----
  const GH_MIRROR_PRESETS = [
    { value: 'https://ghfast.top', label: 'ghfast.top' },
    { value: 'https://gh-proxy.com', label: 'gh-proxy.com' },
    { value: 'https://ghproxy.net', label: 'ghproxy.net' },
    { value: 'https://mirror.ghproxy.com', label: 'mirror.ghproxy.com' },
  ];
  let ghMirrorEnabled = false;   // 开关，默认关
  let ghMirrors = [];            // 启用的加速前缀数组
  function activeGhMirrors() { return ghMirrorEnabled ? ghMirrors.slice() : []; }
  function persistGh() {
    try {
      localStorage.setItem('dsh-gh-mirror-enabled', ghMirrorEnabled ? '1' : '0');
      localStorage.setItem('dsh-gh-mirrors', JSON.stringify(ghMirrors));
    } catch (e) {}
  }
  function ghMirrorName(v) { return (v || '').replace(/^https?:\/\//i, '').replace(/\/+$/, ''); }
  function renderGhMirrors() {
    const box = document.getElementById('ghMirrorList');
    if (!box) return;
    const presets = GH_MIRROR_PRESETS.map(p => p.value);
    const custom = ghMirrors.filter(v => !presets.includes(v));
    box.innerHTML = '';
    presets.concat(custom).forEach(v => {
      const label = document.createElement('label');
      label.className = 'gh-mirror-item';
      const cb = document.createElement('input');
      cb.type = 'checkbox'; cb.value = v; cb.checked = ghMirrors.includes(v);
      cb.addEventListener('change', () => {
        if (cb.checked) { if (!ghMirrors.includes(v)) ghMirrors.push(v); }
        else ghMirrors = ghMirrors.filter(x => x !== v);
        persistGh();
      });
      label.appendChild(cb);
      const span = document.createElement('span');
      span.textContent = ghMirrorName(v);
      label.appendChild(span);
      if (!presets.includes(v)) {
        const del = document.createElement('button');
        del.className = 'gh-del'; del.textContent = '×'; del.title = '删除该加速源';
        del.addEventListener('click', e => { e.preventDefault(); ghMirrors = ghMirrors.filter(x => x !== v); persistGh(); renderGhMirrors(); });
        label.appendChild(del);
      }
      box.appendChild(label);
    });
  }
  document.getElementById('ghToggle').addEventListener('change', e => {
    ghMirrorEnabled = e.target.checked;
    setOptToggle(e.target, ghMirrorEnabled);
    persistGh();
    toast(ghMirrorEnabled ? '已开启 GitHub 加速（所有 GitHub 下载走加速源）' : '已关闭 GitHub 加速（下载走直连）');
  });
  document.getElementById('ghAddMirror').addEventListener('click', () => {
    const input = document.getElementById('ghCustomMirror');
    let v = (input.value || '').trim();
    if (!v) { toast('请输入加速前缀'); return; }
    if (!/^https?:\/\//i.test(v)) v = 'https://' + v;
    v = v.replace(/\/+$/, '');
    if (ghMirrors.includes(v)) { toast('该加速源已存在'); return; }
    ghMirrors.push(v);
    input.value = '';
    persistGh();
    renderGhMirrors();
    toast('已添加：' + ghMirrorName(v));
  });
  document.getElementById('ghTestMirror').addEventListener('click', async () => {
    const presets = GH_MIRROR_PRESETS.map(p => p.value);
    const targets = presets.concat(ghMirrors.filter(v => !presets.includes(v)));
    if (!targets.length) { toast('没有可测试的加速源'); return; }
    const btn = document.getElementById('ghTestMirror'), res = document.getElementById('ghTestResult');
    btn.disabled = true; res.textContent = '测速中…';
    try {
      const m = await Backend.invoke('github-test', { mirrors: targets });
      let items = [];
      try { items = typeof m.items === 'string' ? JSON.parse(m.items) : (m.items || []); } catch (e) {}
      if (items.length) {
        res.innerHTML = items.map(it => {
          const name = ghMirrorName(it.prefix);
          const color = !it.ok ? '#ff9aa8' : (it.ms < 1500 ? '#8fe7c5' : '#ffb45c');
          return '<span style="color:' + color + '">' + esc(name) + '：' + (it.ok ? it.ms + 'ms' : '失败') + '</span>';
        }).join('　');
      } else res.textContent = '无结果';
    } catch (e) { res.textContent = '测速失败：' + e.message; }
    btn.disabled = false;
  });

  function downloadFile(name, text) {
    const blob = new Blob([text], { type: 'text/markdown;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url; a.download = name;
    document.body.appendChild(a); a.click(); document.body.removeChild(a);
    setTimeout(() => URL.revokeObjectURL(url), 2000);
  }

  // ---- 数据备份 / 恢复 ----
  function collectLocalStorage() {
    const data = {};
    for (let i = 0; i < localStorage.length; i++) {
      const k = localStorage.key(i);
      if (k && k.startsWith('dsh-')) { try { data[k] = localStorage.getItem(k); } catch (e) {} }
    }
    return data;
  }
  function restoreLocalStorage(data) {
    Object.keys(data || {}).forEach(k => {
      if (k.startsWith('dsh-')) { try { localStorage.setItem(k, data[k]); } catch (e) {} }
    });
  }
  document.getElementById('backupExport').addEventListener('click', async () => {
    const st = document.getElementById('backupStatus');
    st.textContent = '导出中…';
    try {
      const m = await Backend.invoke('backup-export', {});
      const payload = {
        app: 'dsh-gui', version: 1, exportedAt: new Date().toISOString(),
        localStorage: collectLocalStorage(), knowledge: m.knowledge || {},
      };
      const blob = new Blob([JSON.stringify(payload, null, 2)], { type: 'application/json' });
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url; a.download = 'dsh-gui-backup-' + new Date().toISOString().slice(0, 10) + '.json';
      document.body.appendChild(a); a.click(); document.body.removeChild(a);
      setTimeout(() => URL.revokeObjectURL(url), 2000);
      st.textContent = '已导出';
      toast('数据已导出');
    } catch (e) { st.textContent = '导出失败：' + e.message; toast('导出失败：' + e.message); }
  });
  document.getElementById('backupImport').addEventListener('click', () => document.getElementById('backupFile').click());
  document.getElementById('backupFile').addEventListener('change', async e => {
    const f = e.target.files[0];
    e.target.value = '';
    if (!f) return;
    const st = document.getElementById('backupStatus');
    try {
      const data = JSON.parse(await f.text());
      if (!data || data.app !== 'dsh-gui') { toast('不是有效的 BUKA 备份文件'); return; }
      st.textContent = '导入中…';
      if (data.localStorage) restoreLocalStorage(data.localStorage);
      if (data.knowledge) {
        const m = await Backend.invoke('backup-import', { knowledge: data.knowledge });
        if (!m.ok) toast('知识库导入失败：' + (m.error || '未知'));
      }
      st.textContent = '已导入，建议重启软件';
      toast('导入完成，建议重启软件生效');
    } catch (err) { st.textContent = '导入失败：' + err.message; toast('导入失败：' + err.message); }
  });

  function setOptToggle(el, on) { el.checked = on; if (el.closest('.opt-toggle')) el.closest('.opt-toggle').classList.toggle('on', on); }
  async function applyDeepThinking() {
    const conv = activeConv();
    if (!conv || !conv.sessionId) { toast('请先开始一个会话'); return; }
    try {
      const sm = await rpc('session.models', { sessionId: conv.sessionId });
      const cur = sm && sm.current;
      if (!cur) { toast('无法获取当前模型'); return; }
      await rpc('session.selectModel', { sessionId: conv.sessionId, provider: cur.provider, model: cur.model, reasoningEffort: deepThinking ? 'max' : 'high' });
      toast(deepThinking ? '已开启深度思考' : '已关闭深度思考');
    } catch (e) { toast('切换深度思考失败：' + e.message); }
  }
  document.getElementById('thinkToggle').addEventListener('change', e => {
    deepThinking = e.target.checked;
    setOptToggle(e.target, deepThinking);
    try { localStorage.setItem('dsh-deep', deepThinking ? '1' : '0'); } catch (err) {}
    applyDeepThinking();
  });
  document.getElementById('webToggle').addEventListener('change', e => {
    webEnabled = e.target.checked;
    setOptToggle(e.target, webEnabled);
    try { localStorage.setItem('dsh-web', webEnabled ? '1' : '0'); } catch (err) {}
    toast(webEnabled ? '已开启联网' : '已关闭联网');
  });
  document.getElementById('ocrEngine').addEventListener('change', e => {
    ocrEngine = e.target.value;
    try { localStorage.setItem('dsh-ocr', ocrEngine); } catch (err) {}
    toast(ocrEngine === 'off' ? '已关闭 OCR' : (ocrEngine === 'ollama' ? 'OCR 引擎：内置 Ollama 视觉（需先下载 vision 模型）' : 'OCR 引擎：Windows 自带'));
  });
  function refreshVersion() {
    Backend.invoke('get-version').then(m => {
      const app = document.getElementById('appVer'), hv = document.getElementById('harnessVer');
      if (app) app.textContent = 'v' + (m.app || '1.0.0');
      if (hv) hv.textContent = m.harness || '未知';
    }).catch(() => {});
  }
  document.getElementById('updateHarness').addEventListener('click', () => {
    const st = document.getElementById('updateStatus');
    const btn = document.getElementById('updateHarness');
    btn.disabled = true; btn.textContent = '更新中…'; st.textContent = '正在运行 npm install（可能需 1–3 分钟）';
    Backend.invoke('update-harness').then(m => {
      btn.disabled = false; btn.textContent = '更新 BUKA';
      st.textContent = m.ok ? '更新完成（重启程序后生效）' : '更新失败：' + String(m.output || '').split('\n').filter(Boolean).pop().slice(0, 120);
      toast(m.ok ? 'BUKA 更新完成' : 'BUKA 更新失败');
      refreshVersion();
    }).catch(e => {
      btn.disabled = false; btn.textContent = '更新 BUKA';
      st.textContent = '❌ ' + e.message;
      toast('更新失败：' + e.message);
    });
  });

  // ---- model selector + permission ----
  let permRevision = 0;
  async function refreshModelSelect() {
    const sel = document.getElementById('modelSelect');
    const conv = activeConv();
    if (!conv || !conv.sessionId) { sel.innerHTML = '<option>（未连接）</option>'; return; }
    try {
      const sm = await rpc('session.models', { sessionId: conv.sessionId });
      const cur = sm && sm.current;
      sel.innerHTML = '';
      ((sm && sm.groups) || []).forEach(g => {
        const og = document.createElement('optgroup'); og.label = g.name || g.id;
        ((g.models) || []).forEach(m => {
          const o = document.createElement('option'); o.value = g.id + '\u0000' + m.id; o.textContent = m.name || m.id;
          if (cur && cur.provider === g.id && cur.model === m.id) o.selected = true;
          og.appendChild(o);
        });
        sel.appendChild(og);
      });
      if (!sel.options.length) sel.innerHTML = '<option>（无模型）</option>';
    } catch (e) {}
  }
  document.getElementById('modelSelect').addEventListener('change', async () => {
    const conv = activeConv();
    if (!conv || !conv.sessionId) { toast('请先开始一个会话'); return; }
    const parts = document.getElementById('modelSelect').value.split('\u0000');
    const provider = parts[0], model = parts[1];
    if (!provider || !model) return;
    try {
      await rpc('session.selectModel', { sessionId: conv.sessionId, provider, model });
      toast('已切换模型');
    } catch (e) { toast('切换模型失败：' + e.message); }
  });
  async function refreshPermission() {
    try {
      const d = await rpc('settings.describe', {});
      const perm = (d.namespaces || []).find(n => n.ns === 'permission');
      if (perm && perm.value && perm.value.defaultPreset) {
        document.getElementById('permSelect').value = perm.value.defaultPreset;
        permRevision = perm.revision || 0;
      }
    } catch (e) {}
  }
  document.getElementById('permSelect').addEventListener('change', async e => {
    try {
      const res = await rpc('settings.update', { ns:'permission', patch:{ defaultPreset: e.target.value }, expectedRevision: permRevision });
      if (res && res.revision !== undefined) permRevision = res.revision;
      toast('权限已更新：' + e.target.selectedOptions[0].textContent);
    } catch (e) { toast('更新权限失败：' + e.message); }
  });

  // ---- bundled Ollama (uses shared download module) ----
  function fmtBytes(n) {
    n = n || 0;
    if (n >= 1024 * 1024 * 1024) return (n / 1024 / 1024 / 1024).toFixed(1) + ' GB';
    if (n >= 1024 * 1024) return (n / 1024 / 1024).toFixed(1) + ' MB';
    if (n >= 1024) return (n / 1024).toFixed(0) + ' KB';
    return n + ' B';
  }
  function fmtSpeed(bps) { return fmtBytes(bps) + '/s'; }
  function displayProgress(msg) {
    try {
      const o = JSON.parse(msg);
      if (o.state === 'extract') return '解压中…';
      if (o.state) {
        if (o.state === 'done') return '下载完成';
        if (o.state === 'paused') return '已暂停 · ' + (o.total ? Math.round(o.done / o.total * 100) : 0) + '%';
        if (o.state === 'error') return '下载失败（切换镜像重试）';
        return '下载中 ' + o.percent + '% · ' + fmtSpeed(o.speed) + ' · ' + fmtBytes(o.done) + '/' + fmtBytes(o.total);
      }
      if (o.status) {
        if (o.total && typeof o.completed === 'number') return o.status + ' ' + Math.round(o.completed / o.total * 100) + '%';
        return o.status;
      }
      return msg;
    } catch (e) { return msg; }
  }
  const downloads = new Map();
  function dlStatusText(s) { return { pending:'等待中', downloading:'下载中', paused:'已暂停', extracting:'解压中', done:'完成', error:'失败', cancelled:'已取消' }[s] || s; }
  function handleDlUpdate(task) {
    if (!task || !task.id) return;
    downloads.set(task.id, task);
    renderDownloads();
    if (task.status === 'done' && task.name === 'Ollama 便携版') refreshOllama();
  }
  function refreshDownloads() {
    Backend.invoke('dl-list').then(r => {
      downloads.clear();
      ((r && r.tasks) || []).forEach(t => downloads.set(t.id, t));
      renderDownloads();
    }).catch(() => {});
  }
  function renderDownloads() {
    const box = document.getElementById('dlTasks');
    const all = [...downloads.values()];
    const summary = document.getElementById('dlSummary');
    if (summary) summary.textContent = all.length + ' 个任务';
    box.innerHTML = '';
    if (!all.length) { box.innerHTML = '<div style="color:var(--text-dim);font-size:12.5px;padding:12px">暂无下载任务</div>'; return; }
    all.forEach(t => {
      const running = t.status === 'downloading' || t.status === 'paused';
      const pct = t.percent || 0;
      const meta = running
        ? (fmtSpeed(t.speed || 0) + ' · ' + fmtBytes(t.done) + '/' + fmtBytes(t.total) + (t.mirror ? ' · ' + t.mirror : ''))
        : (t.error || '');
      const el = document.createElement('div'); el.className = 'dl-task';
      el.innerHTML =
        '<div class="dl-task-row">' +
          '<span class="dl-task-name">' + esc(t.name) + '</span>' +
          '<span class="dl-task-status">' + dlStatusText(t.status) + (running ? ' ' + pct + '%' : '') + '</span>' +
          '<span class="dl-task-btns">' +
            (running ? '<button class="bg-btn" data-a="pause" data-id="' + t.id + '">' + (t.status === 'paused' ? '继续' : '暂停') + '</button>' : '') +
            '<button class="bg-btn" data-a="cancel" data-id="' + t.id + '">取消</button>' +
          '</span>' +
        '</div>' +
        '<div class="dl-bar"><div class="dl-fill' + (t.status === 'done' ? ' done' : (t.status === 'error' || t.status === 'cancelled' ? ' err' : '')) + '" style="width:' + pct + '%"></div></div>' +
        '<div class="dl-meta">' + esc(meta) + '</div>';
      el.querySelectorAll('[data-a]').forEach(b => b.addEventListener('click', () => {
        const a = b.dataset.a, id = b.dataset.id;
        if (a === 'pause') Backend.send(t.status === 'paused' ? 'dl-resume' : 'dl-pause', { taskId: id });
        else if (a === 'cancel') Backend.send('dl-cancel', { taskId: id });
      }));
      box.appendChild(el);
    });
  }
  document.getElementById('dlOpen').addEventListener('click', () => { document.getElementById('dlModal').classList.add('show'); refreshDownloads(); });
  document.getElementById('dlClose').addEventListener('click', () => document.getElementById('dlModal').classList.remove('show'));
  async function refreshOllama() {
    try {
      const r = await Backend.invoke('ollama-status');
      const st = document.getElementById('ollamaStatus');
      const mo = document.getElementById('ollamaModels');
      if (r.installed) st.textContent = r.running ? '已启动（端口 11435）' : '已安装，未启动';
      else st.textContent = '未安装';
      let models = [];
      try { const d = JSON.parse(r.models || '[]'); models = d.models || []; } catch (e) {}
      mo.textContent = models.length ? models.map(m => m.name).join('、') : '（无）';
    } catch (e) {}
  }
  document.getElementById('dlThreads').addEventListener('change', e => {
    try { localStorage.setItem('dsh-threads', e.target.value); } catch (err) {}
  });
  document.getElementById('ollamaInstall').addEventListener('click', () => {
    const threads = parseInt(document.getElementById('dlThreads').value, 10) || 4;
    document.getElementById('ollamaProg').textContent = '正在加入下载队列…';
    Backend.invoke('ollama-install', { threads, mirrors: activeGhMirrors() }).then(r => {
      if (r.ok) {
        document.getElementById('ollamaProg').textContent = '已加入下载队列';
        toast('已加入下载队列');
        document.getElementById('dlModal').classList.add('show');
        refreshDownloads();
      } else {
        document.getElementById('ollamaProg').textContent = '安装失败：' + r.msg;
        toast('安装失败：' + r.msg);
      }
    }).catch(e => { document.getElementById('ollamaProg').textContent = '安装失败：' + e.message; });
  });
  document.getElementById('ollamaStart').addEventListener('click', () => {
    document.getElementById('ollamaProg').textContent = '启动中…';
    Backend.invoke('ollama-start').then(r => {
      document.getElementById('ollamaProg').textContent = r.msg || '';
      toast(r.ok ? 'Ollama 已启动' : '启动失败：' + r.msg);
      refreshOllama();
    }).catch(e => { document.getElementById('ollamaProg').textContent = '启动失败：' + e.message; });
  });
  document.getElementById('ollamaPull').addEventListener('click', () => {
    const name = document.getElementById('ollamaPullName').value.trim();
    if (!name) { toast('请输入模型名'); return; }
    const btn = document.getElementById('ollamaPull'), prog = document.getElementById('ollamaProg');
    btn.disabled = true; prog.textContent = '开始下载 ' + name + '…';
    Backend.invokeProgress('ollama-pull', { name }, m => { prog.textContent = displayProgress(m); }).then(r => {
      btn.disabled = false;
      prog.textContent = r.ok ? '下载完成' : '下载失败：' + r.msg;
      toast(r.ok ? '模型下载完成' : '下载失败：' + r.msg);
      refreshOllama();
    }).catch(e => { btn.disabled = false; prog.textContent = '下载失败：' + e.message; });
  });
  document.getElementById('msDownload').addEventListener('click', () => {
    const modelId = document.getElementById('msModelId').value.trim();
    const fileName = document.getElementById('msFileName').value.trim();
    const name = document.getElementById('msName').value.trim();
    if (!modelId || !fileName) { toast('请填写魔搭模型路径和 GGUF 文件名'); return; }
    const threads = parseInt(document.getElementById('dlThreads').value, 10) || 4;
    const prog = document.getElementById('msProg');
    prog.textContent = '正在加入下载队列…';
    Backend.invoke('ms-download', { modelId, fileName, name, threads }).then(r => {
      if (r.ok) {
        prog.textContent = '已加入下载队列（下载完成后自动 ollama create 导入）';
        toast('已加入下载队列');
        document.getElementById('dlModal').classList.add('show');
        refreshDownloads();
      } else {
        prog.textContent = '失败：' + (r.msg || '未知错误');
        toast('失败：' + (r.msg || '未知错误'));
      }
    }).catch(e => { prog.textContent = '失败：' + e.message; });
  });

  // init
  try {
    const saved = localStorage.getItem('dsh-convs');
    if (saved) { const p = JSON.parse(saved); if (Array.isArray(p) && p.length) {
      convs = p.map(m => ({ id:m.id, sessionId:m.sessionId || null, title:m.title || '新会话', msgs:[], closed:!!m.closed, createdAt:m.createdAt || Date.now(), loaded:false, mode:m.mode || null, groupId: m.groupId || groups[0].id }));
      const act = localStorage.getItem('dsh-active'); if (act) activeId = Number(act);
      if (!convs.some(c => c.id === activeId)) activeId = convs[0].id;
      seq = Math.max(...convs.map(c => c.id)) + 1;
    } }
  } catch(e){}
  try { const m = localStorage.getItem('dsh-mode'); if (m && MODES.some(x => x.id === m)) curMode = m; } catch(e){}
  try { deepThinking = localStorage.getItem('dsh-deep') === '1'; webEnabled = localStorage.getItem('dsh-web') !== '0'; ocrEngine = localStorage.getItem('dsh-ocr') || 'windows'; } catch(e){}
  setOptToggle(document.getElementById('thinkToggle'), deepThinking);
  setOptToggle(document.getElementById('webToggle'), webEnabled);
  document.getElementById('ocrEngine').value = ocrEngine;
  try { const t = localStorage.getItem('dsh-threads'); if (t) document.getElementById('dlThreads').value = t; } catch(e){}
  try {
    ghMirrorEnabled = localStorage.getItem('dsh-gh-mirror-enabled') === '1';
    const g = localStorage.getItem('dsh-gh-mirrors');
    if (g) { const arr = JSON.parse(g); if (Array.isArray(arr)) ghMirrors = arr.filter(v => typeof v === 'string' && v); }
  } catch (e) {}
  setOptToggle(document.getElementById('ghToggle'), ghMirrorEnabled);
  renderGhMirrors();
  try { document.getElementById('searchCx').value = localStorage.getItem('dsh-search-cx') || ''; } catch (e) {}
  updateSearchEngineUi();
  renderModeSelect(); renderWorkmodes(); renderSkills(); renderGroupTabs(); renderTabs(); renderMsgs(); renderHistory(''); applyCtxBar();
  document.querySelectorAll('.set-tab').forEach(t => t.addEventListener('click', () => {
    document.querySelectorAll('.set-tab').forEach(x => x.classList.toggle('active', x === t));
    document.querySelectorAll('.set-panel').forEach(p => p.classList.toggle('active', p.dataset.panel === t.dataset.tab));
    if (t.dataset.tab === 'knowledge') refreshKb();
  }));
  // 应用内快捷键：Ctrl+N 新会话 / Ctrl+W 关标签 / Ctrl+, 设置 / Ctrl+1..4 切换视图
  document.addEventListener('keydown', e => {
    if (!(e.ctrlKey || e.metaKey)) return;
    const k = (e.key || '').toLowerCase();
    if (k === 'n') { e.preventDefault(); newConv(); }
    else if (k === 'w') { e.preventDefault(); closeConv(activeId); }
    else if (k === ',') { e.preventDefault(); switchView('settings'); }
    else if (k === '1') { e.preventDefault(); switchView('chat'); }
    else if (k === '2') { e.preventDefault(); switchView('history'); }
    else if (k === '3') { e.preventDefault(); switchView('skills'); }
    else if (k === '4') { e.preventDefault(); switchView('mcp'); }
    else if (k === '5') { e.preventDefault(); switchView('settings'); const t = document.querySelector('.set-tab[data-tab="knowledge"]'); if (t) t.click(); }
  });
  try { const saved = localStorage.getItem('dsh-bg'); if (saved) setCustomBg(saved); } catch(e){}

  Backend.setStatusHandler(m => {
    if (m.connected) {
      setConn('on', '● 已连接', 'BUKA @ 127.0.0.1:' + m.port);
      toast('已连接 BUKA');
      bootstrap();
    } else {
      setConn('off', '● 未连接', m.error || '后端未连接');
    }
  });
  async function bootstrap() {
    try { const ws = await rpc('workspace.list', {}); if (ws && ws.items && ws.items.length) { workspace = ws.items[0]; const wd = document.getElementById('workdir'); if (wd && workspace.path) wd.textContent = workspace.path; } } catch (e) {}
    try {
      const p = await rpc('agentPreset.list', {});
      if (p && p.presets && p.presets.length) {
        MODES = [{ id:'chat', name:'聊天模式', ds:'纯对话，不调用工具。' }].concat(p.presets.map(x => ({ id:x.id, name:x.name, ds:x.description || '' })));
        const def = p.presets.find(x => x.isDefault);
        if (!MODES.some(x => x.id === curMode)) curMode = def ? def.id : 'cordis';
        renderModeSelect(); renderWorkmodes(); renderMsgs();
      }
    } catch (e) {}
    ensureMux();
    refreshHistory();
    renderModels();
    refreshVersion();
    refreshPermission();
    refreshOllama();
    refreshModelSelect();
    const ac = activeConv();
    if (ac && ac.sessionId && !ac.loaded) loadHistory(ac);
  }
  if (Backend.connected) { setConn('on', '● 已连接'); bootstrap(); }
  else if (!Backend.isWebView) { setConn('off', '● 未连接', '请在桌面程序中运行'); }