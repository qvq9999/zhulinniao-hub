/**
 * GET /api/release
 * 读取最新 Release，规范化后返回给前端。
 *
 * 数据源（三路并行，谁先成功用谁）：
 *   1. GitHub releases.atom —— 无认证、不限流，边缘访问约 1~2 秒；更新日志为 HTML（notesHtml）
 *   2. GitHub API（匿名 60 次/小时/IP，Cloudflare 出口 IP 常被共享打满，配 GITHUB_TOKEN 后更稳）
 *   3. Gitee API —— 兜底（配 GITEE_TOKEN）；边缘访问 Gitee 偶发 10 秒以上，只作保底
 * 下载直链固定指向国内的 Gitee；安装包大小用 GitHub 的 HEAD 取（约 0.7 秒）。
 *
 * 缓存：边缘缓存长期保存（不按 max-age 过期），改由 x-cached-at 判断新鲜度：
 *   - 60 秒内：直接返回缓存。
 *   - 超过 60 秒：同步拉一次最新的再返回（不返回旧值）；拉取失败时才退回旧缓存兜底。
 *   - 缓存为空（冷启动）：同步拉一次，正常 2 秒内返回。
 *
 * 环境变量：
 *   GITEE_TOKEN   Gitee 私人令牌（只读即可）
 *   GITHUB_TOKEN  可选；GitHub 只读令牌，配额更高
 *   PURGE_KEY     可选；配置后 WebHook 可用 /api/release?force=1&key=xxx 立即刷新
 */

const REPO = 'qvq9999/zhulinniao-hub';
const ASSET_NAME = 'ZhubHub-Setup.exe';
const FRESH_MS = 60 * 1000; // 缓存新鲜期：60 秒（与前端轮询间隔一致）
const GH_TIMEOUT_MS = 5000; // GitHub API / HEAD 超时
const ATOM_TIMEOUT_MS = 8000; // GitHub atom 超时
const GITEE_TIMEOUT_MS = 20000; // Gitee 兜底超时

const GITEE_API = `https://gitee.com/api/v5/repos/${REPO}/releases/latest`;
const GITHUB_API = `https://api.github.com/repos/${REPO}/releases/latest`;
const GITHUB_ATOM = `https://github.com/${REPO}/releases.atom`;

function responseHeaders() {
  return {
    'content-type': 'application/json; charset=utf-8',
    'access-control-allow-origin': '*',
    // 浏览器与 CDN 都不缓存这一层，一切以函数内部的 caches.default 为准
    'cache-control': 'no-store',
  };
}

function errorResponse(message) {
  return new Response(
    JSON.stringify({
      ok: false,
      error: message,
      releasePage: `https://gitee.com/${REPO}/releases`,
      fetchedAt: new Date().toISOString(),
    }),
    { status: 502, headers: responseHeaders() },
  );
}

function pickInstaller(assets = []) {
  return (
    assets.find((a) => /setup.*\.exe$/i.test(a.name || '')) ||
    assets.find((a) => /\.exe$/i.test(a.name || '')) ||
    null
  );
}

async function headSize(url) {
  try {
    const res = await fetch(url, {
      method: 'HEAD',
      redirect: 'follow',
      cf: { cacheTtl: 3600 },
      signal: AbortSignal.timeout(GH_TIMEOUT_MS),
    });
    const len = res.headers.get('content-length');
    return len ? Number(len) : null;
  } catch {
    return null;
  }
}

function giteeDownloadUrl(tag, name) {
  return `https://gitee.com/${REPO}/releases/download/${encodeURIComponent(tag)}/${encodeURIComponent(name)}`;
}

function githubDownloadUrl(tag, name) {
  return `https://github.com/${REPO}/releases/download/${encodeURIComponent(tag)}/${encodeURIComponent(name)}`;
}

function buildPayload({
  tag,
  title,
  publishedAt,
  notes,
  notesHtml,
  assetName,
  size,
  downloadUrl,
  mirrorUrl,
}) {
  return {
    ok: true,
    version: String(tag).replace(/^v/i, ''),
    tag,
    title: title || tag,
    publishedAt: publishedAt || null,
    notes: notes || '',
    notesHtml: notesHtml || null,
    releasePage: `https://gitee.com/${REPO}/releases/tag/${encodeURIComponent(tag)}`,
    download: assetName
      ? {
          name: assetName,
          url: downloadUrl,
          size: Number.isFinite(Number(size)) && Number(size) > 0 ? Number(size) : null,
          mirrorUrl: mirrorUrl || null,
        }
      : null,
    mirror: `https://github.com/${REPO}/releases/latest`,
    fetchedAt: new Date().toISOString(),
  };
}

function xmlDecode(s) {
  return String(s)
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&quot;/g, '"')
    .replace(/&#39;|&#x27;/g, "'")
    .replace(/&amp;/g, '&');
}

/* ---------- 源 1：GitHub releases.atom（快，无认证） ---------- */
async function fromGitHubAtom() {
  const res = await fetch(GITHUB_ATOM, {
    headers: { accept: 'application/atom+xml', 'user-agent': 'zhubhub-site/1.0' },
    signal: AbortSignal.timeout(ATOM_TIMEOUT_MS),
  });
  if (!res.ok) throw new Error(`github atom ${res.status}`);
  const xml = await res.text();
  const entry = xml.match(/<entry>([\s\S]*?)<\/entry>/i);
  if (!entry) throw new Error('github atom: no entry');
  const e = entry[1];
  const title = e.match(/<title>([\s\S]*?)<\/title>/i);
  const updated = e.match(/<updated>([\s\S]*?)<\/updated>/i);
  const content = e.match(/<content[^>]*>([\s\S]*?)<\/content>/i);

  const tag = title ? xmlDecode(title[1]).trim() : '';
  if (!tag) throw new Error('github atom: empty title');
  const html = content ? xmlDecode(content[1]).trim() : '';
  const size = await headSize(githubDownloadUrl(tag, ASSET_NAME));

  return buildPayload({
    tag,
    title: tag,
    publishedAt: updated ? updated[1].trim() : null,
    notes: '',
    notesHtml: html,
    assetName: ASSET_NAME,
    size,
    downloadUrl: giteeDownloadUrl(tag, ASSET_NAME),
    mirrorUrl: githubDownloadUrl(tag, ASSET_NAME),
  });
}

/* ---------- 源 2：GitHub API（配令牌后稳定） ---------- */
async function fromGitHubApi(token) {
  const headers = {
    accept: 'application/vnd.github+json',
    'user-agent': 'zhubhub-site/1.0',
    'x-github-api-version': '2022-11-28',
  };
  if (token) headers.authorization = `Bearer ${token}`;

  const res = await fetch(GITHUB_API, { headers, signal: AbortSignal.timeout(GH_TIMEOUT_MS) });
  if (!res.ok) throw new Error(`github api ${res.status}`);
  const rel = await res.json();
  const tag = rel.tag_name || rel.name || '';
  if (!tag) throw new Error('github api: empty tag');
  const asset = pickInstaller(rel.assets);

  return buildPayload({
    tag,
    title: rel.name || tag,
    publishedAt: rel.published_at || rel.created_at,
    notes: rel.body,
    assetName: asset && asset.name,
    size: asset && asset.size,
    downloadUrl: asset ? giteeDownloadUrl(tag, asset.name) : null,
    mirrorUrl: asset ? asset.browser_download_url : null,
  });
}

/* ---------- 源 3：Gitee API（兜底） ---------- */
async function fromGitee(token) {
  const url = GITEE_API + (token ? `?access_token=${encodeURIComponent(token)}` : '');
  const res = await fetch(url, {
    headers: { accept: 'application/json', 'user-agent': 'zhubhub-site/1.0' },
    signal: AbortSignal.timeout(GITEE_TIMEOUT_MS),
  });
  if (!res.ok) throw new Error(`gitee api ${res.status}`);
  const rel = await res.json();
  const tag = rel.tag_name || rel.name || '';
  if (!tag) throw new Error('gitee api: empty tag');
  const asset = pickInstaller(rel.assets);
  const size = asset ? (asset.size || (await headSize(asset.browser_download_url))) : null;

  return buildPayload({
    tag,
    title: rel.name || tag,
    publishedAt: rel.created_at,
    notes: rel.body,
    assetName: asset && asset.name,
    size,
    downloadUrl: asset && asset.browser_download_url,
  });
}

async function fetchLatest(env) {
  const attempts = [
    fromGitHubAtom(),
    fromGitHubApi(env.GITHUB_TOKEN),
    fromGitee(env.GITEE_TOKEN),
  ];
  try {
    return await Promise.any(attempts);
  } catch {
    throw new Error('all sources failed');
  }
}

function cachedResponse(payload) {
  return new Response(JSON.stringify(payload), {
    headers: {
      'content-type': 'application/json; charset=utf-8',
      'access-control-allow-origin': '*',
      'cache-control': 'public, max-age=31536000',
      'x-cached-at': String(Date.now()),
    },
  });
}

export async function onRequestGet({ request, env, waitUntil }) {
  const url = new URL(request.url);
  const force =
    url.searchParams.get('force') === '1' &&
    env.PURGE_KEY &&
    url.searchParams.get('key') === env.PURGE_KEY;

  const cache = caches.default;
  const cacheKey = new Request(`${url.origin}/api/release`, { method: 'GET' });

  if (!force) {
    const hit = await cache.match(cacheKey);
    if (hit) {
      const cachedAt = Number(hit.headers.get('x-cached-at') || 0);
      if (cachedAt && Date.now() - cachedAt <= FRESH_MS) {
        // 还在新鲜期内：直接返回
        return new Response(await hit.text(), { status: 200, headers: responseHeaders() });
      }
      // 已过期：不返回旧值，走下面同步拉最新
    }
  }

  // 冷启动、缓存过期，或 WebHook 强制刷新：同步拉一次最新的
  try {
    const payload = await fetchLatest(env);
    waitUntil(cache.put(cacheKey, cachedResponse(payload)));
    return new Response(JSON.stringify(payload), { status: 200, headers: responseHeaders() });
  } catch (err) {
    // 上游全挂时才退回旧缓存兜底（没得选），否则报错
    const hit = await cache.match(cacheKey);
    if (hit) return new Response(await hit.text(), { status: 200, headers: responseHeaders() });
    return errorResponse(String((err && err.message) || err));
  }
}
