# 竹林鸟朱雀 Hub 官网 · Cloudflare Pages 部署说明

单页下载站。**页面不写死版本号**，版本、更新日志、安装包地址全部在运行时从 Gitee 读取，所以发新版后不需要重新部署网站。

## 目录结构

```
site/
├─ index.html                # 单页（无构建步骤，纯静态）
├─ assets/
│  ├─ style.css
│  ├─ app.js                 # 拉 /api/release 并渲染
│  └─ shots/*.png            # 界面截图
├─ functions/
│  └─ api/
│     ├─ release.js          # GET /api/release  读最新 Release
│     └─ download.js         # GET /api/download 302 到最新安装包
├─ _headers                  # 静态资源与安全响应头
└─ wrangler.toml
```

## 自动更新是怎么成立的

一共三层，任何一层单独失效都不会让页面显示旧版本：

1. **前端不写死版本**：`app.js` 打开页面就请求 `/api/release`，拿到什么渲染什么；不做本地旧值占位，保证显示的就是最新版本。之后每 60 秒轮询一次，标签页切回前台也立即查。
2. **`/api/release` 多源 + 缓存**：并行请求 GitHub `releases.atom`（无认证、约 1–2 秒）、GitHub API、Gitee API，谁先成功用谁（两侧发布内容一致；更新日志用 atom 的 HTML，安装包大小用 GitHub HEAD 取，下载直链仍指向 Gitee）。结果存在边缘缓存里：60 秒内直接返回；超过 60 秒就同步拉最新的再返回（不返回旧值，上游全挂时才用旧缓存兜底）。所以发版后最多约 1 分钟页面自动变新，无需任何手动操作。
3. **可选秒级刷新**：Gitee 仓库加一个 WebHook 打 `/api/release?force=1&key=...`，发版立刻刷新缓存（见下文）。

顺带两个好处：

- Gitee API 不支持 CORS，浏览器直连必失败，Function 顺带把跨域问题解决了。
- 下载按钮指向 `/api/download`（稳定短链，永远 302 到当前最新 exe），二维码、文档、别处引用过的链接都不用随版本改。

## 一次性配置

### 1. 建 Gitee 私人令牌

Gitee → 设置 → 私人令牌 → 生成新令牌，只勾 **projects**（只读用途足够）。
匿名调 Gitee API 限流很紧（每小时几十次/IP），Cloudflare 出口 IP 是共享的，**一定要配令牌**。

### 2. 装 wrangler 并登录

```powershell
npm i -g wrangler
wrangler login
```

### 3. 建项目并首次部署

```powershell
cd "D:\AAAiii\竹林鸟朱雀 Hub\site"
wrangler pages project create zhubhub-site --production-branch main
wrangler pages deploy . --project-name zhubhub-site
```

`functions/` 在部署目录根部，wrangler 会自动识别为 Pages Functions，不会当静态文件传上去。

### 4. 配环境变量（Secret）

```powershell
wrangler pages secret put GITEE_TOKEN --project-name zhubhub-site
# 可选：GitHub 只读令牌，GitHub API 配额更高（不配也能用 releases.atom 这条快源）
wrangler pages secret put GITHUB_TOKEN --project-name zhubhub-site
# 可选：WebHook 立即刷新缓存用
wrangler pages secret put PURGE_KEY --project-name zhubhub-site
```

也可以走控制台：Pages 项目 → Settings → Variables and Secrets → 添加 `GITEE_TOKEN`（类型选 Secret）。
**改完 Secret 要再 `wrangler pages deploy . --project-name zhubhub-site` 一次**，新变量才对当前部署生效。

### 5. 绑自定义域名

Pages 项目 → Custom domains → 添加域名，按提示在 Cloudflare DNS 加 CNAME。
默认的 `*.pages.dev` 在国内访问经常不稳，**绑自己的域名 + 开 Cloudflare 代理**是必须的一步。

## 发版后立即生效（可选）

Gitee 仓库 → 管理 → WebHooks → 添加：

- URL：`https://你的域名/api/release?force=1&key=你设的PURGE_KEY`
- 勾选 **Tag push**（或 Release 相关事件）
- 先在 Pages 里加一个 Secret：`PURGE_KEY`，值随便一串随机字符

这样打 tag 的一瞬间缓存就被清掉，页面刷新即是新版本；不配也只是慢约 1 分钟，不影响正确性。

## 本地调试

```powershell
cd "D:\AAAiii\竹林鸟朱雀 Hub\site"
"GITEE_TOKEN=你的令牌" | Out-File -Encoding utf8 .dev.vars
wrangler pages dev .
```

打开 `http://127.0.0.1:8787`，Function 会真实请求 Gitee，行为和线上一致。
`.dev.vars` 不要提交到任何仓库。

## 常见坑

- **接口 502**：多半是 Gitee 限流（没配 `GITEE_TOKEN`）或令牌权限不足。页面此时会自动退化成「前往 Gitee 下载」，不会白屏。
- **安装包大小显示为空**：Gitee Release 的 `size` 字段常为空，Function 会用 HEAD 请求补 `Content-Length`；个别版本仍拿不到就只显示版本号，不影响下载。
- **下载直链被拦**：Gitee 对公共仓库附件直链是放行的，但有频控；页脚与「在 Gitee 查看」都留了发布页入口，作为兜底。
- **换仓库 / 换安装包名**：改 `functions/api/release.js` 顶部的 `REPO` 和 `pickInstaller()` 里的正则即可。

## 注意

按当前项目约定，**网站代码与安装包都不随手上传公开仓库**；本目录只作为本地部署源，验证通过、你明确要求后再推到 GitHub / Gitee。
