/**
 * GET /api/download
 * 稳定短链：永远 302 到「当前最新版」安装包。
 * 好处是二维码 / 文档 / 别处引用过的链接不用随版本改。
 */
const REPO_PAGE = 'https://gitee.com/qvq9999/zhulinniao-hub/releases';

export async function onRequestGet({ request }) {
  const origin = new URL(request.url).origin;
  try {
    // /api/release 自身用边缘缓存 + 后台刷新，这里不再叠一层子请求缓存，避免拿到旧版本
    const res = await fetch(`${origin}/api/release`, {
      headers: { accept: 'application/json', 'cache-control': 'no-cache' },
    });
    const data = await res.json();
    const target = data && data.ok && data.download && data.download.url;
    return Response.redirect(target || REPO_PAGE, 302);
  } catch {
    return Response.redirect(REPO_PAGE, 302);
  }
}