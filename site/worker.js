/**
 * Cloudflare Worker 入口
 * - /api/release  → functions/api/release.js（实时读最新 Release）
 * - /api/download → functions/api/download.js（302 到当前最新安装包）
 * - 其余请求由静态资源绑定 env.ASSETS 处理（run_worker_first 只拦 /api/*）
 */
import { onRequestGet as releaseGet } from './functions/api/release.js';
import { onRequestGet as downloadGet } from './functions/api/download.js';

const API = {
  '/api/release': releaseGet,
  '/api/download': downloadGet,
};

export default {
  async fetch(request, env, ctx) {
    const url = new URL(request.url);
    const pathname = url.pathname.replace(/\/+$/, '') || '/';
    const handler = API[pathname];

    if (handler) {
      if (request.method !== 'GET' && request.method !== 'HEAD') {
        return new Response(JSON.stringify({ ok: false, error: 'method not allowed' }), {
          status: 405,
          headers: { 'content-type': 'application/json; charset=utf-8', allow: 'GET, HEAD', 'cache-control': 'no-store' },
        });
      }
      return handler({
        request,
        env,
        params: {},
        data: {},
        waitUntil: (promise) => ctx.waitUntil(promise),
      });
    }

    return env.ASSETS.fetch(request);
  },
};