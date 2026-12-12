# 朱雀 Hub 配置广场 · 曲线库

竹林鸟朱雀 Hub「配置广场」的公共数据仓库：零服务器，仓库即数据库。

## 结构

- `index.json` — 全部配置的索引（软件拉取入口，走 GitHub 加速镜像）
- `presets/<id>.json` — 单条均衡器配置（`format=zhub-eq`，10 段增益 ±20）
- `.github/workflows/publish.yml` — 自动收录：收到 `[preset]` 开头的 Issue → 校验 → 写入 → 重建索引 → 评论并关闭

## 提交方式

在朱雀 Hub「配置广场 → 上传我的配置」填表后点「生成并提交」，浏览器会打开预填好的 Issue，用自己的 GitHub 账号点 Submit 即可，约 1 分钟自动上架。

## 管理

仓库 owner 可直接删除 `presets/` 下文件下架违规配置（删除后需同步重建 index.json，或提 Issue 触发 Action 重建）。