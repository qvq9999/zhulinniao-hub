/* 版本、更新说明、安装包地址全部来自 /api/release（Pages Function 实时读 Gitee）。
   页面本身不写死版本号，发新版后会自己跟上。 */
(() => {
  const REPO_PAGE = 'https://gitee.com/qvq9999/zhulinniao-hub/releases';
  const FALLBACK = 'https://gitee.com/qvq9999/zhulinniao-hub/releases/latest';

  const $ = (id) => document.getElementById(id);
  const chip = $('versionChip');
  const btn = $('downloadBtn');
  const label = $('downloadLabel');
  const meta = $('downloadMeta');
  const read = $('releaseMeta');
  const notesVersion = $('notesVersion');
  const notesDate = $('notesDate');
  const notesBody = $('notesBody');
  const releaseLink = $('releaseLink');

  const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));

  const inline = (s) =>
    esc(s)
      .replace(/`([^`]+)`/g, '<code>$1</code>')
      .replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>')
      .replace(/\[([^\]]+)\]\((https?:\/\/[^)\s]+)\)/g, '<a href="$2" target="_blank" rel="noopener">$1</a>');

  // 轻量 Markdown：## → h2，### → h3，- → 列表，其余 → 段落
  function md(src) {
    const lines = String(src || '')
      .replace(/\r\n/g, '\n')
      .replace(/^\s*#{1,3}[^\n]*?v?\d+(?:\.\d+)+[ \t]*(?=\n|$)/i, '')
      .split('\n');
    const out = [];
    let inList = false;
    const closeList = () => { if (inList) { out.push('</ul>'); inList = false; } };

    for (const raw of lines) {
      const line = raw.trim();
      if (!line) { closeList(); continue; }

      const h3 = line.match(/^###\s+(.*)$/);
      const h2 = line.match(/^##\s+(.*)$/);
      const li = line.match(/^[-*]\s+(.*)$/);

      if (h3) { closeList(); out.push(`<h3>${inline(h3[1])}</h3>`); }
      else if (h2) { closeList(); out.push(`<h2>${inline(h2[1])}</h2>`); }
      else if (li) {
        if (!inList) { out.push('<ul>'); inList = true; }
        out.push(`<li>${inline(li[1])}</li>`);
      } else {
        closeList();
        out.push(`<p>${inline(line.replace(/^>\s?/, ''))}</p>`);
      }
    }
    closeList();
    return out.join('');
  }

  function fmtSize(bytes) {
    if (!bytes || !Number.isFinite(bytes)) return '';
    const mb = bytes / 1048576;
    return mb >= 1 ? `${mb.toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
  }

  function fmtDate(iso) {
    if (!iso) return '';
    const d = new Date(String(iso).replace(' ', 'T'));
    if (Number.isNaN(d.getTime())) return '';
    const p = (n) => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
  }

  // GitHub releases.atom 给的是渲染好的 HTML；只做最基础的清理
  function cleanNotesHtml(html) {
    return String(html || '')
      .trim()
      .replace(/^\s*<h([1-3])[^>]*>[^<]*?v?[\d.]+[ \t]*<\/h\1>/i, '')
      .replace(/<script[\s\S]*?<\/script>/gi, '')
      .replace(/<style[\s\S]*?<\/style>/gi, '')
      .replace(/\son[a-z]+\s*=\s*("[^"]*"|'[^']*'|[^\s>]+)/gi, '')
      .replace(/(href\s*=\s*["'])\s*javascript:/gi, '$1#')
      .trim();
  }

  function render(data) {
    if (!data || !data.ok || !data.version) throw new Error('bad payload');

    const v = String(data.version);
    const size = fmtSize(data.download?.size);
    const date = fmtDate(data.publishedAt);

    chip.textContent = `v${v}`;
    label.textContent = '下载安装包';
    meta.textContent = [v ? `V${v}` : '', size, 'EXE'].filter(Boolean).join(' · ');
    btn.href = '/api/download';
    btn.removeAttribute('target');

    read.textContent = [date ? `${date} 发布` : '', '版本信息实时同步自 Gitee'].filter(Boolean).join(' · ');

    notesVersion.textContent = `v${v}`;
    notesDate.textContent = date || '';

    // 优先用 GitHub atom 的 HTML（notesHtml），否则用 Markdown 解析（notes）
    const notesHtml = data.notesHtml ? cleanNotesHtml(data.notesHtml) : '';
    if (notesHtml) {
      notesBody.innerHTML = notesHtml;
    } else {
      // 发布说明开头往往重复一遍版本号，页面左栏已经有大号版本，去掉这行
      const notes = String(data.notes || '').replace(/^\s*#{1,3}\s*v?[\d.]+\s*\n/i, '');
      notesBody.innerHTML = md(notes) || '<p>该版本没有写更新说明。</p>';
    }
    releaseLink.href = data.releasePage || REPO_PAGE;
    setupMore();
  }

  function renderError() {
    chip.textContent = '版本未知';
    label.textContent = '前往 Gitee 下载';
    meta.textContent = 'GITEE RELEASE';
    btn.href = FALLBACK;
    btn.target = '_blank';
    btn.rel = 'noopener';

    read.textContent = '版本接口暂时不可用，可直接去 Gitee 发布页取最新安装包。';
    notesBody.innerHTML = '<p>读不到 Gitee 的版本信息，可能是限流或网络问题。发布页上的版本始终是最新的。</p>';
    releaseLink.href = REPO_PAGE;
  }

  let lastData = null;

  // 只有版本相关内容变了才重新渲染，避免轮询把「展开全部」重置、打断阅读
  function sameRelease(a, b) {
    if (!a || !b) return false;
    return (
      a.version === b.version &&
      (a.notes || '') === (b.notes || '') &&
      (a.notesHtml || '') === (b.notesHtml || '') &&
      a.publishedAt === b.publishedAt &&
      (a.download?.size ?? null) === (b.download?.size ?? null) &&
      (a.download?.name ?? '') === (b.download?.name ?? '')
    );
  }

  async function load() {
    try {
      const res = await fetch(`/api/release?t=${Date.now()}`, {
        cache: 'no-store',
        headers: { accept: 'application/json' },
      });
      if (!res.ok) throw new Error(String(res.status));
      const data = await res.json();
      if (!data || !data.ok || !data.version) throw new Error('bad payload');
      if (lastData && sameRelease(lastData, data)) return;
      lastData = data;
      render(data);
    } catch {
      // 已经有数据（来自 localStorage 或更早的一次请求）时保持现状，不清屏
      if (!lastData) renderError();
    }
  }

  // 更新说明超出一屏时才出现「展开全部」
  function setupMore() {
    const more = $('logMore');
    if (!more) return;
    more.hidden = true;
    more.textContent = '展开全部';
    notesBody.classList.remove('is-open');
    const check = () => {
      more.hidden = notesBody.scrollHeight <= notesBody.clientHeight + 8;
    };
    // 内容、字体、布局可能晚一帧才稳定，多量几次
    requestAnimationFrame(() => requestAnimationFrame(check));
    setTimeout(check, 150);
    setTimeout(check, 600);
  }

  const more = $('logMore');
  if (more) {
    more.addEventListener('click', () => {
      const open = notesBody.classList.toggle('is-open');
      more.textContent = open ? '收起' : '展开全部';
    });
  }

  // 不做本地缓存占位：每次都直接取接口返回的最新版本（接口自身有 60 秒边缘缓存）
  load();

  // 每 60 秒查一次；标签页在后台时不查，切回来立即查
  setInterval(() => { if (!document.hidden) load(); }, 60 * 1000);
  document.addEventListener('visibilitychange', () => { if (!document.hidden) load(); });

  const y = $('year');
  if (y) y.textContent = new Date().getFullYear();
})();

/* 首屏动效：频谱柱 + 截图随鼠标轻微视差倾斜（尊重系统「减少动态」设置） */
(() => {
  const bars = document.getElementById('bars');
  if (bars) {
    const H = [38, 62, 50, 78, 44, 70, 88, 54, 66, 40, 74, 58, 82, 48, 64, 92, 56, 72, 46, 68, 84, 52, 60, 76, 42, 86, 50, 62, 94, 58, 70, 48, 66, 80, 54, 72, 60, 46, 74, 88];
    H.forEach((h, i) => {
      const s = document.createElement('span');
      s.style.height = h + '%';
      s.style.setProperty('--d', (1.1 + ((i * 37) % 90) / 100) + 's');
      s.style.setProperty('--dl', (-((i * 53) % 120) / 100) + 's');
      bars.appendChild(s);
    });
  }
  const stage = document.getElementById('stage');
  const screen = document.getElementById('screen');
  const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  if (stage && screen && !reduce) {
    stage.addEventListener('pointermove', (e) => {
      const r = stage.getBoundingClientRect();
      const x = (e.clientX - r.left) / r.width - 0.5;
      const y2 = (e.clientY - r.top) / r.height - 0.5;
      screen.style.transform = `perspective(1500px) rotateY(${-15 + x * 6}deg) rotateX(${4 - y2 * 5}deg) rotateZ(1.1deg)`;
    });
    stage.addEventListener('pointerleave', () => {
      screen.style.transform = 'perspective(1500px) rotateY(-15deg) rotateX(4deg) rotateZ(1.1deg)';
    });
  }
})();

/* v2 预览：五页界面无限横向跑马灯（点击放大预览，放大时暂停） */
(() => {
  const root = document.getElementById('showcase');
  if (!root) return;
  const track = document.getElementById('carTrack');
  if (!track) return;
  const originals = Array.from(track.querySelectorAll('.car-card'));
  if (!originals.length) return;
  const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const isStatic = new URLSearchParams(location.search).has('static');
  let modalOpen = false;
  let idx = 0;

  // 复制一组卡片，配合 -50% 位移实现无缝循环
  originals.forEach((c) => {
    const clone = c.cloneNode(true);
    clone.classList.add('is-clone');
    clone.setAttribute('aria-hidden', 'true');
    clone.removeAttribute('tabindex');
    clone.removeAttribute('role');
    clone.removeAttribute('aria-label');
    track.appendChild(clone);
  });
  if (isStatic) root.classList.add('is-static');

  // 放大预览弹层
  const lightbox = document.getElementById('lightbox');
  const lbImg = document.getElementById('lbImg');
  const lbIdx = document.getElementById('lbIdx');
  const lbTitle = document.getElementById('lbTitle');
  const lbDesc = document.getElementById('lbDesc');
  const lbClose = document.getElementById('lbClose');

  // 预加载全部截图，切换时不闪白
  originals.forEach((c) => {
    const im = c.querySelector('img');
    if (im) { const pre = new Image(); pre.src = im.getAttribute('src'); }
  });

  function syncLightbox() {
    const c = originals[idx];
    if (!c) return;
    const im = c.querySelector('img');
    const title = c.querySelector('.car-txt b');
    const desc = c.querySelector('.car-txt span');
    if (im && lbImg) { lbImg.src = im.getAttribute('src'); lbImg.alt = im.alt || ''; }
    if (lbIdx) lbIdx.textContent = `${String(idx + 1).padStart(2, '0')} / ${String(originals.length).padStart(2, '0')}`;
    if (lbTitle && title) lbTitle.textContent = title.textContent;
    if (lbDesc && desc) lbDesc.textContent = desc.textContent;
  }
  function setIdx(i) {
    idx = (i + originals.length) % originals.length;
    syncLightbox();
  }
  function openLightbox(i) {
    if (!lightbox || modalOpen) return;
    modalOpen = true;
    root.classList.add('is-paused');
    setIdx(i);
    lightbox.hidden = false;
    document.body.classList.add('lb-open');
    if (lbClose) lbClose.focus();
  }
  function closeLightbox() {
    if (!lightbox || !modalOpen) return;
    modalOpen = false;
    lightbox.hidden = true;
    document.body.classList.remove('lb-open');
    root.classList.remove('is-paused');
  }

  track.addEventListener('click', (e) => {
    const card = e.target.closest('.car-card');
    if (!card) return;
    openLightbox(Number(card.dataset.idx) || 0);
  });
  originals.forEach((c, k) => {
    c.addEventListener('keydown', (e) => {
      if (e.key === 'Enter' || e.key === ' ') {
        e.preventDefault();
        openLightbox(k);
      }
    });
  });
  if (lightbox) {
    lightbox.addEventListener('click', (e) => {
      if (e.target.closest('[data-close]')) closeLightbox();
    });
    if (lbClose) lbClose.addEventListener('click', closeLightbox);
    document.addEventListener('keydown', (e) => {
      if (!modalOpen) return;
      if (e.key === 'Escape') { e.preventDefault(); closeLightbox(); }
      else if (e.key === 'ArrowLeft') { e.preventDefault(); setIdx(idx - 1); }
      else if (e.key === 'ArrowRight') { e.preventDefault(); setIdx(idx + 1); }
    });
  }
})();