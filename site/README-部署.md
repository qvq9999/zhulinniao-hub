# 竹林鸟朱雀 Hub 官网 · Cloudflare Workers 部署说明

单页下载站，部署在 Cloudflare Workers（静态资源绑定 + Worker 接口）。**页面不写死版本号**，版本、更新日志、安装包地址全部在运行时从 Gitee / GitHub 读取，所以发新版后不需要重新部署网站。

- 线上域名：`https://zqhub.eu.cc/`
- Worker 默认地址：`https://zhubhub-site.18937159565.workers.dev/`
- 自定义域名走 Workers Route：`zqhub.eu.cc/*`（zone `zqhub.eu.cc`），沿用该域名在 Cloudflare 上已有的代理 DNS 记录。

## 目录结构

```
site/
├─ index.html                # 单页（无构建步骤，纯静态）
├─ favicon.ico / favicon.png # 应用真实图标（取自 app/assets/zhub.ico、zhub-256.png）
├─ worker.js                 # Worker 入口：/api/* 交给接口函数，其余走 env.ASSETS
├─ assets/
│  ├─ style.css
│  ├─ app.js                 # 拉 /api/release 并渲染 + 首屏频谱/视差动效
│  ├─ fonts/nssc.woff2       # Noto Sans SC 子集（页面用字，约 117 KB）
│  └─ shots/*.png            # 界面截图（v2.0.11）
├─ functions/
│  └─ api/
│     ├─ release.js          # GET /api/release  读最新 Release
│     └─ download.js         # GET /api/download 302 到最新安装包
├─ _headers                  # 静态资源与安全响应头（Workers 静态资源同样生效）
├─ .assetsignore             # 不把源码/配置当静态资源上传
└─ wrangler.toml             # Worker 名称、入口、路由、[assets] 绑定
```

## 自动更新是怎么成立的

一共三层，任何一层单独失效都不会让页面显示旧版本：

1. **前端不写死版本**：`app.js` 打开页面就请求 `/api/release`，拿到什么渲染什么；不做本地旧值占位，保证显示的就是最新版本。之后每 60 秒轮询一次，标签页切回前台也立即查。
2. **`/api/release` 多源 + 缓存**：并行请求 GitHub `releases.atom`（无认证、约 1–2 秒）、GitHub API、Gitee API，谁先成功用谁（更新日志用 atom 的 HTML，安装包大小用 GitHub HEAD 取，下载直链仍指向 Gitee）。结果存在边缘缓存里：60 秒内直接返回；超过 60 秒就同步拉最新的再返回（不返回旧值，上游全挂时才用旧缓存兜底）。所以发版后最多约 1 分钟页面自动变新，无需任何手动操作。
3. **可选秒级刷新**：Gitee 仓库加一个 WebHook 打 `/api/release?force=1&key=...`，发版立刻刷新缓存（见下文）。

## 一次性配置（已完成，留档备查）

1. 装 wrangler 并登录：`npm i -g wrangler` / `wrangler login`。
2. 配置 Secret：
   ```powershell
   cd "D:\AAAiii\竹林鸟朱雀 Hub\site"
   "你的GITEE令牌"    | wrangler secret put GITEE_TOKEN
   "你的PURGE_KEY"    | wrangler secret put PURGE_KEY
   # 可选：GitHub 只读令牌，GitHub API 配额更高
   "你的GITHUB令牌"   | wrangler secret put GITHUB_TOKEN
   ```
   改完 Secret 不需要重新部署，下一次请求即生效。
3. 部署 / 更新：
   ```powershell
   cd "D:\AAAiii\竹林鸟朱雀 Hub\site"
   wrangler deploy
   ```
   会同时上传静态资源、发布 Worker、同步 `wrangler.toml` 里的路由。
4. 绑定自定义域名：在 `wrangler.toml` 的 `routes` 里写
   `{ pattern = "zqhub.eu.cc/*", zone_name = "zqhub.eu.cc" }`。
   > 注意：该域名下若已被 Pages 自定义域名等占用了 DNS 记录，Workers「自定义域名（custom_domain）」会报 `already has externally managed DNS records`；使用上面的 Route 绑定即可，沿用已有代理 DNS 记录，不需要改 DNS。

## 发版后立即生效（可选）

Gitee 仓库 → 管理 → WebHooks → 添加：

- URL：`https://zqhub.eu.cc/api/release?force=1&key=你设的PURGE_KEY`
- 勾选 **Tag push**（或 Release 相关事件）

## 本地调试

```powershell
cd "D:\AAAiii\竹林鸟朱雀 Hub\site"
"GITEE_TOKEN=你的令牌" | Out-File -Encoding utf8 .dev.vars
wrangler dev
```

打开提示的本地地址即可，本地会真实请求上游接口。`.dev.vars` 不要提交到任何仓库。

## 常见坑

- **接口 502**：多半是上游限流（没配 `GITEE_TOKEN`）或令牌权限不足。页面会自动退化成「前往 Gitee 下载」，不会白屏。
- **安装包大小显示为空**：Gitee Release 的 `size` 字段常为空，后端会用 HEAD 请求补 `Content-Length`；个别版本仍拿不到就只显示版本号，不影响下载。
- **国内打开偶发连接重置**：属于本地网络到 Cloudflare 边缘的链路问题，可用国外节点或稍后重试验证；Workers 本身已正常响应。
- **换仓库 / 换安装包名**：改 `functions/api/release.js` 顶部的 `REPO` 和 `pickInstaller()` 里的正则即可。

## 注意

按当前项目约定，网站部署上线后自动同步提交推送到 GitHub；软件安装包版本仍须本地验证并明确要求后才上传发布。